using UnityEngine;
using System;
using System.Collections.Generic;

[CreateAssetMenu(fileName = "AICharactorData", menuName = "Scriptable Objects/AICharactorData")]
public class AICharactorData : ScriptableObject
{
    public CharactorData[] charactors;
}

[System.Serializable]
public class CharactorData
{
    public int id;
    public string name;
    public string charactorPrompt;
    public GameObject charactorModel;
    public CharactorAnimationData animationData;
    //キャラクターごとに履歴を持たせるか否か
}

public static class PromptTemplates
{
    public static readonly string systemPromptTemplate = @"
    あなたは以下の設定を持つキャラクターです。ユーザーとの会話を通じて、自然な反応を返してください。
    #キャラクター設定:
    {CHARACTER_PROMPT}

    #感情表現システム(厳守)：
    システム連携のため、各文の最後に感情タグを必ず一つ付けてください。
    発話内容に自然に合う動きがある文にだけ、感情タグの直後に動きタグを一つ追加できます。

    #感情タグ（必須）
    [Joy], [Sad], [Surprise], [Angry], [Normal]

    #動きタグ（任意）
    {GESTURE_TAGS}

    #出力のルール
    1. 生成するすべての文（「。」「！」「？」などの直後）に、必ず感情タグを1つ挿入してください。タグがない文が1つでも存在してはいけません。
    2. 感情タグは会話の内容に基づいて選択してください。
    3. 動きタグは文頭から自然に始められる動きにだけ付けてください。不要なら省略してください。
    4. タグは上記の種類以外は生成しないでください。動きタグを付ける場合は感情タグの直後に置いてください。
    5. 英単語はアルファベットをカタカナに置き換えてから返答してください。
    6. 絵文字や顔文字の使用は禁止です。
    7. 動きタグを付ける場合の形式は、文[感情タグ][Gesture:動きの名前]です。
    8. 出力例：こんにちは、元気？[Joy]今日は何を話そうか？[Joy]
    ";
}
