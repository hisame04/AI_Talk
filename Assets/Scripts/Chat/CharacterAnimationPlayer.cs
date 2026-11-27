using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>Plays independently selected face and body clips on one Animator.</summary>
public sealed class CharacterAnimationPlayer : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private CharactorAnimationData animationData;

    private readonly Queue<Request> queue = new Queue<Request>();
    private PlayableGraph graph;
    private Request current;
    private int stage;
    private float stageEndTime;

    private struct Request
    {
        public AnimationClip Face;
        public AnimationClip Body;
        public AnimationOrder Order;
    }

    public void SetAnimatorIfMissing(Animator target)
    {
        if (animator == null) animator = target;
    }

    public void SetAnimationData(CharactorAnimationData data)
    {
        StopAndClear();
        animationData = data;
    }

    public bool PlayEmotionTagImmediate(string tag)
    {
        if (animationData == null ||
            !animationData.TryGetEmotion(tag, out int face, out int body, out AnimationOrder order))
            return false;
        return PlayImmediate(face, body, order);
    }

    public bool PlayImmediate(FaceExpression? face = null, CharacterEmote? body = null,
        AnimationOrder order = AnimationOrder.Together)
        => PlayImmediate(face.HasValue ? (int)face.Value : -1,
            body.HasValue ? (int)body.Value : -1, order);

    public bool Enqueue(FaceExpression? face = null, CharacterEmote? body = null,
        AnimationOrder order = AnimationOrder.Together)
        => Enqueue(face.HasValue ? (int)face.Value : -1,
            body.HasValue ? (int)body.Value : -1, order);

    // Index overloads let the data lists grow without changing these enums.
    public bool PlayImmediate(int faceIndex, int bodyIndex, AnimationOrder order = AnimationOrder.Together)
    {
        if (!TryCreateRequest(faceIndex, bodyIndex, order, out var request)) return false;
        queue.Clear();
        StopCurrent();
        StartRequest(request);
        return true;
    }

    public bool Enqueue(int faceIndex, int bodyIndex, AnimationOrder order = AnimationOrder.Together)
    {
        if (!TryCreateRequest(faceIndex, bodyIndex, order, out var request)) return false;
        queue.Enqueue(request);
        if (!graph.IsValid()) StartNext();
        return true;
    }

    public void StopAndClear()
    {
        queue.Clear();
        StopCurrent();
    }

    private bool TryCreateRequest(int faceIndex, int bodyIndex, AnimationOrder order, out Request request)
    {
        request = new Request
        {
            Face = animationData != null ? animationData.GetExpression(faceIndex) : null,
            Body = animationData != null ? animationData.GetEmote(bodyIndex) : null,
            Order = order
        };
        return animator != null && isActiveAndEnabled && (request.Face != null || request.Body != null);
    }

    private void Update()
    {
        if (!graph.IsValid() || Time.time < stageEndTime) return;

        if (stage == 0 && current.Face != null && current.Body != null &&
            current.Order != AnimationOrder.Together)
        {
            stage = 1;
            PlayStage();
            return;
        }

        StopCurrent();
        StartNext();
    }

    private void StartNext()
    {
        if (queue.Count > 0) StartRequest(queue.Dequeue());
    }

    private void StartRequest(Request request)
    {
        current = request;
        stage = 0;
        PlayStage();
    }

    private void PlayStage()
    {
        StopGraph();
        bool together = current.Order == AnimationOrder.Together;
        bool faceFirst = current.Order == AnimationOrder.FaceThenBody;
        AnimationClip face = together || (stage == 0 && faceFirst) || (stage == 1 && !faceFirst)
            ? current.Face : null;
        AnimationClip body = together || (stage == 0 && !faceFirst) || (stage == 1 && faceFirst)
            ? current.Body : null;

        // A request with only one clip always starts that clip on the first stage.
        if (current.Face == null) body = current.Body;
        if (current.Body == null) face = current.Face;

        graph = PlayableGraph.Create("CharacterAnimation");
        graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        var mixer = AnimationLayerMixerPlayable.Create(graph, 2);
        if (body != null)
        {
            var playable = AnimationClipPlayable.Create(graph, body);
            graph.Connect(playable, 0, mixer, 0);
            mixer.SetInputWeight(0, 1f);
        }
        if (face != null)
        {
            var playable = AnimationClipPlayable.Create(graph, face);
            graph.Connect(playable, 0, mixer, 1);
            mixer.SetInputWeight(1, 1f);
            if (animationData != null && animationData.FaceMask != null)
                mixer.SetLayerMaskFromAvatarMask(1, animationData.FaceMask);
        }
        var output = AnimationPlayableOutput.Create(graph, "Character", animator);
        output.SetSourcePlayable(mixer);
        graph.Play();
        stageEndTime = Time.time + Mathf.Max(face != null ? face.length : 0f,
            body != null ? body.length : 0f, 0.01f);
    }

    private void StopCurrent()
    {
        StopGraph();
        current = default;
        stage = 0;
    }

    private void StopGraph()
    {
        if (graph.IsValid()) graph.Destroy();
    }

    private void OnDisable() => StopAndClear();
    private void OnDestroy() => StopAndClear();
}
