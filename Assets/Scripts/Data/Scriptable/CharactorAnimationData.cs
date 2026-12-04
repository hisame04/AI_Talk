using System;
using System.Collections.Generic;
using UnityEngine;

public enum FaceExpression
{
    Expression1, Expression2, Expression3, Expression4,
    Expression5, Expression6, Expression7, Expression8
}

public enum CharacterEmote
{
    Emote1, Emote2, Emote3, Emote4, Emote5,
    Emote6, Emote7, Emote8, Emote9, Emote10
}

public enum AnimationOrder
{
    Together,
    FaceThenBody,
    BodyThenFace
}

[CreateAssetMenu(fileName = "CharactorAnimationData", menuName = "Scriptable Objects/CharactorAnimationData")]
public sealed class CharactorAnimationData : ScriptableObject
{
    [Header("Animator Controller Slots")]
    [SerializeField] private AnimationClip bodySlot;
    [SerializeField] private string bodyStatePath;
    [SerializeField] private AnimationClip bodyIdleSlot;
    [SerializeField] private string bodyIdleStatePath;
    [SerializeField] private AnimationClip talkSlot;
    [SerializeField] private string talkStatePath;
    [SerializeField] private int bodyLayerIndex;
    [SerializeField] private AnimationClip faceSlot;
    [SerializeField] private string faceStatePath;
    [SerializeField] private int faceLayerIndex = 1;

    [Header("Idle Motion")]
    [SerializeField] private AnimationClip idleAnimation;
    [Min(0f)] [SerializeField] private float idleVariationInterval = 15f;
    [SerializeField] private List<AnimationClip> idleVariations = new List<AnimationClip>();

    [Header("Conversation Motion")]
    [SerializeField] private AnimationClip conversationIdleAnimation;
    [SerializeField] private List<AnimationClip> conversationMotions = new List<AnimationClip>();
    [SerializeField] private List<GestureAnimation> gestureAnimations = new List<GestureAnimation>
    {
        new GestureAnimation("Greeting"),
        new GestureAnimation("Agree"),
        new GestureAnimation("Disagree")
    };

    [Header("Animation Clips")]
    [SerializeField] private List<AnimationClip> expressions = new List<AnimationClip>
        { null, null, null, null, null, null, null, null };
    [SerializeField] private List<AnimationClip> emotes = new List<AnimationClip>
        { null, null, null, null, null, null, null, null, null, null };
    [SerializeField] private List<EmotionAnimation> emotionAnimations = new List<EmotionAnimation>
    {
        new EmotionAnimation("Joy", FaceExpression.Expression1),
        new EmotionAnimation("Sad", FaceExpression.Expression2),
        new EmotionAnimation("Surprise", FaceExpression.Expression3),
        new EmotionAnimation("Angry", FaceExpression.Expression4),
        new EmotionAnimation("Normal", FaceExpression.Expression5)
    };

    public AnimationClip BodySlot => bodySlot;
    public string BodyStatePath => bodyStatePath;
    public AnimationClip BodyIdleSlot => bodyIdleSlot;
    public string BodyIdleStatePath => bodyIdleStatePath;
    public AnimationClip TalkSlot => talkSlot;
    public string TalkStatePath => talkStatePath;
    public int BodyLayerIndex => bodyLayerIndex;
    public AnimationClip FaceSlot => faceSlot;
    public string FaceStatePath => faceStatePath;
    public int FaceLayerIndex => faceLayerIndex;
    public AnimationClip IdleAnimation => idleAnimation;
    public float IdleVariationInterval => idleVariationInterval;
    public int IdleVariationCount => idleVariations?.Count ?? 0;
    public AnimationClip GetIdleVariation(int index) => GetClip(idleVariations, index);
    public AnimationClip ConversationIdleAnimation => conversationIdleAnimation != null
        ? conversationIdleAnimation : idleAnimation;
    public int ConversationMotionCount => conversationMotions?.Count ?? 0;
    public AnimationClip GetConversationMotion(int index) => GetClip(conversationMotions, index);
    public AnimationClip GetGesture(string tag)
    {
        if (string.IsNullOrEmpty(tag) || gestureAnimations == null) return null;
        GestureAnimation mapping = gestureAnimations.Find(item => item != null &&
            item.clip != null && string.Equals(item.tag, tag, StringComparison.OrdinalIgnoreCase));
        return mapping?.clip;
    }

    public List<string> GetGestureTags()
    {
        var tags = new List<string>();
        if (gestureAnimations == null) return tags;
        foreach (GestureAnimation mapping in gestureAnimations)
        {
            if (mapping == null || mapping.clip == null || !IsValidGestureTag(mapping.tag) ||
                tags.Exists(tag => string.Equals(tag, mapping.tag, StringComparison.OrdinalIgnoreCase)))
                continue;
            tags.Add(mapping.tag);
        }
        return tags;
    }

    private static bool IsValidGestureTag(string tag)
    {
        if (string.IsNullOrEmpty(tag)) return false;
        for (int i = 0; i < tag.Length; i++)
        {
            char c = tag[i];
            bool letter = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
            bool suffixCharacter = (c >= '0' && c <= '9') || c == '_';
            if (!letter && (i == 0 || !suffixCharacter)) return false;
        }
        return true;
    }

    public AnimationClip GetExpression(int index) => GetClip(expressions, index);
    public AnimationClip GetEmote(int index) => GetClip(emotes, index);

    public bool TryGetEmotion(string tag, out int expressionIndex, out int emoteIndex,
        out AnimationOrder order)
    {
        expressionIndex = -1;
        emoteIndex = -1;
        order = AnimationOrder.Together;
        if (emotionAnimations == null) return false;

        EmotionAnimation mapping = emotionAnimations.Find(item =>
            item != null && string.Equals(item.tag, tag, StringComparison.OrdinalIgnoreCase));
        if (mapping == null) return false;

        expressionIndex = mapping.playExpression ? (int)mapping.expression : -1;
        emoteIndex = mapping.playEmote ? (int)mapping.emote : -1;
        order = mapping.order;
        return true;
    }

    private static AnimationClip GetClip(List<AnimationClip> clips, int index)
        => clips != null && index >= 0 && index < clips.Count ? clips[index] : null;

    [Serializable]
    private sealed class EmotionAnimation
    {
        public string tag;
        public bool playExpression = true;
        public FaceExpression expression;
        public bool playEmote;
        public CharacterEmote emote;
        public AnimationOrder order;

        public EmotionAnimation(string tag, FaceExpression expression)
        {
            this.tag = tag;
            this.expression = expression;
        }
    }

    [Serializable]
    private sealed class GestureAnimation
    {
        public string tag;
        public AnimationClip clip;

        public GestureAnimation(string tag) => this.tag = tag;
    }
}
