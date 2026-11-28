using System.Collections.Generic;
using UnityEngine;

/// <summary>Plays face and body clips through the character's Animator Controller.</summary>
public sealed class CharacterAnimationPlayer : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private CharactorAnimationData animationData;

#if UNITY_EDITOR
    [Header("Play Mode Test")]
    [SerializeField] private string testEmotionTag = "Joy";
    [SerializeField] private FaceExpression testExpression = FaceExpression.Expression1;
    [SerializeField] private CharacterEmote testEmote = CharacterEmote.Emote1;
#endif

    private readonly Queue<Request> queue = new Queue<Request>();
    private RuntimeAnimatorController originalController;
    private AnimatorOverrideController overrideController;
    private Request current;
    private int stage;
    private float stageEndTime;
    private bool playing;
    private bool idleActive;
    private bool playingIdleVariation;
    private float nextIdleVariationTime;
    private float idleVariationEndTime;
    private float idleLoopEndTime;
    private int nextIdleVariationIndex;

    private struct Request
    {
        public AnimationClip Face;
        public AnimationClip Body;
        public AnimationOrder Order;
        public float MinimumDuration;
    }

    private void Start() => EnterIdle();

    public void SetAnimatorIfMissing(Animator target)
    {
        if (animator == null) animator = target;
    }

    public void SetAnimationData(CharactorAnimationData data)
    {
        queue.Clear();
        StopCurrent(false);
        ReleaseController();
        animationData = data;
        nextIdleVariationIndex = 0;
        EnterIdle();
    }

    public bool PlayEmotionTagImmediate(string tag, float minimumDuration = 0f)
    {
        if (animationData == null ||
            !animationData.TryGetEmotion(tag, out int face, out int body, out AnimationOrder order))
            return false;
        return PlayImmediate(face, body, order, minimumDuration);
    }

    public bool PlayImmediate(FaceExpression? face = null, CharacterEmote? body = null,
        AnimationOrder order = AnimationOrder.Together, float minimumDuration = 0f)
        => PlayImmediate(face.HasValue ? (int)face.Value : -1,
            body.HasValue ? (int)body.Value : -1, order, minimumDuration);

    public bool Enqueue(FaceExpression? face = null, CharacterEmote? body = null,
        AnimationOrder order = AnimationOrder.Together)
        => Enqueue(face.HasValue ? (int)face.Value : -1,
            body.HasValue ? (int)body.Value : -1, order);

    // Index overloads allow the data lists to grow beyond the named enum values.
    public bool PlayImmediate(int faceIndex, int bodyIndex, AnimationOrder order = AnimationOrder.Together,
        float minimumDuration = 0f)
    {
        if (!TryCreateRequest(faceIndex, bodyIndex, order, out var request)) return false;
        request.MinimumDuration = Mathf.Max(0f, minimumDuration);
        queue.Clear();
        StopCurrent(false);
        StartRequest(request);
        return true;
    }

    public bool Enqueue(int faceIndex, int bodyIndex, AnimationOrder order = AnimationOrder.Together)
    {
        if (!TryCreateRequest(faceIndex, bodyIndex, order, out var request)) return false;
        queue.Enqueue(request);
        if (!playing) StartNext();
        return true;
    }

    public void StopAndClear()
    {
        queue.Clear();
        StopCurrent(true);
    }

#if UNITY_EDITOR
    [ContextMenu("Test/Play Emotion Tag")]
    private void TestEmotionTag()
    {
        if (!CanTest()) return;
        if (!PlayEmotionTagImmediate(testEmotionTag, 2f))
            Debug.LogWarning($"Cannot play emotion tag '{testEmotionTag}'. Check Animator, animation data, and clip assignments.", this);
    }

    [ContextMenu("Test/Play Expression")]
    private void TestExpression()
    {
        if (!CanTest()) return;
        if (!PlayImmediate(testExpression, null, minimumDuration: 2f))
            Debug.LogWarning($"Cannot play {testExpression}. Check Animator, animation data, and clip assignment.", this);
    }

    [ContextMenu("Test/Play Emote")]
    private void TestEmote()
    {
        if (!CanTest()) return;
        if (!PlayImmediate(null, testEmote, minimumDuration: 2f))
            Debug.LogWarning($"Cannot play {testEmote}. Check Animator, animation data, and clip assignment.", this);
    }

    private bool CanTest()
    {
        if (Application.isPlaying) return true;
        Debug.LogWarning("Animation tests are available in Play Mode only.", this);
        return false;
    }
#endif

    private bool TryCreateRequest(int faceIndex, int bodyIndex, AnimationOrder order, out Request request)
    {
        request = new Request
        {
            Face = animationData != null ? animationData.GetExpression(faceIndex) : null,
            Body = animationData != null ? animationData.GetEmote(bodyIndex) : null,
            Order = order
        };
        if (!isActiveAndEnabled || animator == null || (request.Face == null && request.Body == null))
            return false;
        if (!EnsureController()) return false;

        if (request.Body != null &&
            (!HasSlot(animationData.BodySlot) || string.IsNullOrEmpty(animationData.BodyStatePath)))
        {
            Debug.LogWarning("Body slot or state path is missing from the Animator Controller.", this);
            return false;
        }
        if (request.Face != null &&
            (!HasSlot(animationData.FaceSlot) || string.IsNullOrEmpty(animationData.FaceStatePath)))
        {
            Debug.LogWarning("Face slot or state path is missing from the Animator Controller.", this);
            return false;
        }
        return true;
    }

    private bool EnsureController()
    {
        if (overrideController != null) return true;
        if (animator.runtimeAnimatorController == null)
        {
            Debug.LogWarning("CharacterAnimationPlayer needs an Animator Controller.", this);
            return false;
        }

        originalController = animator.runtimeAnimatorController;
        overrideController = new AnimatorOverrideController(originalController);
        animator.runtimeAnimatorController = overrideController;
        return true;
    }

    private bool HasSlot(AnimationClip slot)
    {
        if (slot == null) return false;
        foreach (var clip in originalController.animationClips)
            if (clip == slot) return true;
        return false;
    }

    private void Update()
    {
        if (!playing)
        {
            UpdateIdle();
            return;
        }
        if (Time.time < stageEndTime) return;
        if (stage == 0 && current.Face != null && current.Body != null &&
            current.Order != AnimationOrder.Together)
        {
            stage = 1;
            PlayStage();
            return;
        }

        StopCurrent(queue.Count == 0);
        StartNext();
    }

    private void StartNext()
    {
        if (queue.Count > 0) StartRequest(queue.Dequeue());
    }

    private void StartRequest(Request request)
    {
        idleActive = false;
        playingIdleVariation = false;
        current = request;
        stage = 0;
        playing = true;
        PlayStage();
    }

    private void PlayStage()
    {
        bool together = current.Order == AnimationOrder.Together;
        bool faceFirst = current.Order == AnimationOrder.FaceThenBody;
        AnimationClip face = together || (stage == 0 && faceFirst) || (stage == 1 && !faceFirst)
            ? current.Face : null;
        AnimationClip body = together || (stage == 0 && !faceFirst) || (stage == 1 && faceFirst)
            ? current.Body : null;
        if (current.Face == null) body = current.Body;
        if (current.Body == null) face = current.Face;

        AnimationClip bodyPlayback = body ?? GetPlayableIdle();
        ApplyOverrides(bodyPlayback, face);
        if (bodyPlayback != null)
            animator.Play(animationData.BodyStatePath, animationData.BodyLayerIndex, 0f);
        else
            PlayControllerIdle();
        if (face != null)
            animator.Play(animationData.FaceStatePath, animationData.FaceLayerIndex, 0f);
        else
            PlayFaceIdle();

        float minimumDuration = together || current.Face == null || current.Body == null
            ? current.MinimumDuration : 0f;
        stageEndTime = Time.time + Mathf.Max(face != null ? face.length : 0f,
            body != null ? body.length : 0f, minimumDuration, 0.01f);
    }

    private void ApplyOverrides(AnimationClip body, AnimationClip face)
    {
        var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>(overrideController.overridesCount);
        overrideController.GetOverrides(overrides);
        for (int i = 0; i < overrides.Count; i++)
        {
            AnimationClip original = overrides[i].Key;
            if (original == animationData.BodySlot)
                overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(original, body != null ? body : original);
            else if (original == animationData.FaceSlot)
                overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(original, face != null ? face : original);
        }
        overrideController.ApplyOverrides(overrides);
    }

    private AnimationClip GetPlayableIdle()
        => animationData.IdleAnimation != null && HasSlot(animationData.BodySlot) &&
           !string.IsNullOrEmpty(animationData.BodyStatePath)
            ? animationData.IdleAnimation : null;

    private void PlayControllerIdle()
    {
        if (!string.IsNullOrEmpty(animationData.BodyIdleStatePath))
            animator.Play(animationData.BodyIdleStatePath, animationData.BodyLayerIndex, 0f);
    }

    private void PlayFaceIdle()
    {
        if (!string.IsNullOrEmpty(animationData.FaceStatePath))
            animator.Play(animationData.FaceStatePath, animationData.FaceLayerIndex, 0f);
    }

    private void StopCurrent(bool returnToIdle)
    {
        playing = false;
        current = default;
        stage = 0;
        idleActive = false;
        playingIdleVariation = false;
        if (returnToIdle) EnterIdle();
    }

    private void EnterIdle()
    {
        if (!isActiveAndEnabled || animator == null || animationData == null) return;

        AnimationClip idle = null;
        if (animationData.IdleAnimation != null && EnsureController())
            idle = GetPlayableIdle();
        if (overrideController != null) ApplyOverrides(idle, null);
        if (idle != null)
            animator.Play(animationData.BodyStatePath, animationData.BodyLayerIndex, 0f);
        else
            PlayControllerIdle();
        PlayFaceIdle();

        idleActive = true;
        playingIdleVariation = false;
        nextIdleVariationTime = Time.time + animationData.IdleVariationInterval;
        idleLoopEndTime = idle != null
            ? Time.time + Mathf.Max(idle.length, 0.01f) : float.PositiveInfinity;
    }

    private void UpdateIdle()
    {
        if (!idleActive || animationData == null) return;
        if (playingIdleVariation)
        {
            if (Time.time >= idleVariationEndTime) EnterIdle();
            return;
        }
        if (animationData.IdleVariationInterval > 0f &&
            animationData.IdleVariationCount > 0 && Time.time >= nextIdleVariationTime)
        {
            int count = animationData.IdleVariationCount;
            for (int tried = 0; tried < count; tried++)
            {
                AnimationClip clip = animationData.GetIdleVariation(nextIdleVariationIndex);
                nextIdleVariationIndex = (nextIdleVariationIndex + 1) % count;
                if (clip == null || clip == animationData.IdleAnimation) continue;
                if (!EnsureController() || !HasSlot(animationData.BodySlot) ||
                    string.IsNullOrEmpty(animationData.BodyStatePath)) break;

                ApplyOverrides(clip, null);
                animator.Play(animationData.BodyStatePath, animationData.BodyLayerIndex, 0f);
                playingIdleVariation = true;
                idleVariationEndTime = Time.time + Mathf.Max(clip.length, 0.01f);
                return;
            }
            nextIdleVariationTime = Time.time + animationData.IdleVariationInterval;
        }

        if (Time.time >= idleLoopEndTime)
        {
            AnimationClip idle = GetPlayableIdle();
            if (idle == null)
                idleLoopEndTime = float.PositiveInfinity;
            else
            {
                animator.Play(animationData.BodyStatePath, animationData.BodyLayerIndex, 0f);
                idleLoopEndTime = Time.time + Mathf.Max(idle.length, 0.01f);
            }
        }
    }

    private void ReleaseController()
    {
        if (overrideController == null) return;
        if (animator != null && animator.runtimeAnimatorController == overrideController)
            animator.runtimeAnimatorController = originalController;
        Destroy(overrideController);
        overrideController = null;
        originalController = null;
    }

    private void OnDisable()
    {
        queue.Clear();
        StopCurrent(false);
        ReleaseController();
    }

    private void OnDestroy()
    {
        queue.Clear();
        StopCurrent(false);
        ReleaseController();
    }
}
