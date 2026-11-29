using System.Collections.Generic;
using UnityEngine;

/// <summary>Plays face and body clips through the character's Animator Controller.</summary>
public sealed class CharacterAnimationPlayer : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private CharactorAnimationData animationData;
    [Min(0f)] [SerializeField] private float bodyBlendDuration = 0.2f;

#if UNITY_EDITOR
    [Header("Play Mode Test")]
    [SerializeField] private string testEmotionTag = "Joy";
    [SerializeField] private string testGestureTag = "Greeting";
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
    private int nextIdleVariationIndex;
    private bool speechActive;
    private bool speechBodyIsGesture;
    private float speechBodyEndTime;
    private AnimationClip speechFaceClip;
    private AnimationClip speechBodyClip;
    private int nextConversationMotionIndex;
    private AnimationClip activeBodyClip;
    private bool activeBodyIsIdle;
    private bool hasActiveBodyState;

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
        nextConversationMotionIndex = 0;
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
        if (!playing && !speechActive) StartNext();
        return true;
    }

    public void StopAndClear()
    {
        queue.Clear();
        StopCurrent(true);
    }

    /// <summary>Starts a spoken sentence. The face stays active while the body gesture plays once.</summary>
    public bool BeginSpeech(string emotionTag, string gestureTag = null)
    {
        if (!isActiveAndEnabled || animator == null || animationData == null || !EnsureController())
            return false;

        AnimationClip previousFace = speechActive ? speechFaceClip : null;
        if (!animationData.TryGetEmotion(emotionTag, out int faceIndex, out _, out _))
            animationData.TryGetEmotion("Normal", out faceIndex, out _, out _);
        AnimationClip face = animationData.GetExpression(faceIndex);
        AnimationClip baseBody = GetPlayableConversationIdle();
        bool preserveGesture = speechActive && speechBodyIsGesture &&
            string.IsNullOrEmpty(gestureTag);
        AnimationClip gesture = animationData.GetGesture(gestureTag);
        if (gesture == null && !preserveGesture) gesture = GetNextConversationMotion();
        if (gesture == baseBody) gesture = null;
        bool keepBody = preserveGesture || (speechActive && !speechBodyIsGesture &&
            gesture == null && speechBodyClip == baseBody);

        queue.Clear();
        playing = false;
        idleActive = false;
        playingIdleVariation = false;
        speechActive = true;
        speechFaceClip = face;
        speechBodyIsGesture = preserveGesture || gesture != null;

        AnimationClip body = preserveGesture ? speechBodyClip : gesture ?? baseBody;
        speechBodyClip = body;
        AnimationClip bodyOverride = speechBodyIsGesture ? body : ActiveGestureClip();
        if (!keepBody || face != previousFace) ApplyOverrides(bodyOverride, face, baseBody);
        if (!keepBody)
        {
            if (speechBodyIsGesture && body != null && HasBodySlot())
                PlayBodyState(body, false);
            else
                PlayBodyState(baseBody, true);
        }

        if (face != previousFace && face != null && HasFaceSlot())
            animator.Play(animationData.FaceStatePath, animationData.FaceLayerIndex, 0f);
        else if (face == null && previousFace != null)
            PlayFaceIdle();

        if (!keepBody)
        {
            speechBodyEndTime = speechBodyIsGesture
                ? Time.time + Mathf.Max(body.length - bodyBlendDuration, 0.01f) : 0f;
        }
        return true;
    }

    public void EndSpeech()
    {
        if (!speechActive) return;
        StopCurrent(queue.Count == 0);
        StartNext();
    }

#if UNITY_EDITOR
    [ContextMenu("Test/Begin Speech")]
    private void TestBeginSpeech()
    {
        if (!CanTest()) return;
        if (!BeginSpeech(testEmotionTag, testGestureTag))
            Debug.LogWarning("Cannot start speech animation. Check Animator and animation data.", this);
    }

    [ContextMenu("Test/End Speech")]
    private void TestEndSpeech()
    {
        if (CanTest()) EndSpeech();
    }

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

    private bool HasBodySlot()
        => HasSlot(animationData.BodySlot) && !string.IsNullOrEmpty(animationData.BodyStatePath);

    private bool HasFaceSlot()
        => HasSlot(animationData.FaceSlot) && !string.IsNullOrEmpty(animationData.FaceStatePath);

    private void Update()
    {
        if (speechActive)
        {
            UpdateSpeech();
            return;
        }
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
        speechActive = false;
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

        AnimationClip idle = GetPlayableIdle();
        ApplyOverrides(body ?? ActiveGestureClip(), face, idle);
        PlayBodyState(body ?? idle, body == null);
        if (face != null)
            animator.Play(animationData.FaceStatePath, animationData.FaceLayerIndex, 0f);
        else
            PlayFaceIdle();

        float minimumDuration = together || current.Face == null || current.Body == null
            ? current.MinimumDuration : 0f;
        stageEndTime = Time.time + Mathf.Max(face != null ? face.length : 0f,
            body != null ? body.length : 0f, minimumDuration, 0.01f);
    }

    private void ApplyOverrides(AnimationClip body, AnimationClip face, AnimationClip idle)
    {
        var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>(overrideController.overridesCount);
        overrideController.GetOverrides(overrides);
        bool changed = false;
        for (int i = 0; i < overrides.Count; i++)
        {
            AnimationClip original = overrides[i].Key;
            AnimationClip replacement = null;
            if (original == animationData.BodySlot)
                replacement = body != null ? body : original;
            else if (original == animationData.BodyIdleSlot)
                replacement = idle != null ? idle : original;
            else if (original == animationData.FaceSlot)
                replacement = face != null ? face : original;
            if (replacement == null || overrides[i].Value == replacement) continue;
            overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(original, replacement);
            changed = true;
        }
        if (changed) overrideController.ApplyOverrides(overrides);
    }

    private AnimationClip GetPlayableIdle()
        => animationData.IdleAnimation != null && HasIdleSlot()
            ? animationData.IdleAnimation : null;

    private AnimationClip GetPlayableConversationIdle()
        => HasIdleSlot() ? animationData.ConversationIdleAnimation : null;

    private AnimationClip GetNextConversationMotion()
    {
        int count = animationData.ConversationMotionCount;
        for (int tried = 0; tried < count; tried++)
        {
            AnimationClip clip = animationData.GetConversationMotion(nextConversationMotionIndex);
            nextConversationMotionIndex = (nextConversationMotionIndex + 1) % count;
            if (clip != null && clip != animationData.ConversationIdleAnimation) return clip;
        }
        return null;
    }

    private void UpdateSpeech()
    {
        if (speechBodyIsGesture && Time.time >= speechBodyEndTime)
        {
            speechBodyIsGesture = false;
            AnimationClip body = GetPlayableConversationIdle();
            speechBodyClip = body;
            ApplyOverrides(ActiveGestureClip(), speechFaceClip, body);
            PlayBodyState(body, true);
        }
    }

    private bool HasIdleSlot()
        => HasSlot(animationData.BodyIdleSlot) &&
           !string.IsNullOrEmpty(animationData.BodyIdleStatePath);

    private AnimationClip ActiveGestureClip()
        => hasActiveBodyState && !activeBodyIsIdle ? activeBodyClip : null;

    private void PlayBodyState(AnimationClip clip, bool idle)
    {
        string path = idle ? animationData.BodyIdleStatePath : animationData.BodyStatePath;
        if (string.IsNullOrEmpty(path)) return;
        if (hasActiveBodyState && activeBodyIsIdle == idle && activeBodyClip == clip) return;

        if (hasActiveBodyState && activeBodyIsIdle != idle && bodyBlendDuration > 0f)
            animator.CrossFadeInFixedTime(path, bodyBlendDuration, animationData.BodyLayerIndex, 0f);
        else
            animator.Play(path, animationData.BodyLayerIndex, 0f);

        activeBodyClip = clip;
        activeBodyIsIdle = idle;
        hasActiveBodyState = true;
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
        speechActive = false;
        speechBodyIsGesture = false;
        speechFaceClip = null;
        speechBodyClip = null;
        if (returnToIdle) EnterIdle();
    }

    private void EnterIdle()
    {
        if (!isActiveAndEnabled || animator == null || animationData == null) return;

        if (!EnsureController()) return;
        AnimationClip idle = GetPlayableIdle();
        ApplyOverrides(ActiveGestureClip(), null, idle);
        PlayBodyState(idle, true);
        PlayFaceIdle();

        idleActive = true;
        playingIdleVariation = false;
        nextIdleVariationTime = Time.time + animationData.IdleVariationInterval;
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

                ApplyOverrides(clip, null, GetPlayableIdle());
                PlayBodyState(clip, false);
                playingIdleVariation = true;
                idleVariationEndTime = Time.time + Mathf.Max(clip.length - bodyBlendDuration, 0.01f);
                return;
            }
            nextIdleVariationTime = Time.time + animationData.IdleVariationInterval;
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
        hasActiveBodyState = false;
        activeBodyClip = null;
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
