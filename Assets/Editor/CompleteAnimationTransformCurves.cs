using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public sealed class CompleteAnimationTransformCurves : EditorWindow
{
    private AnimationClip sourceClip;
    private AnimationClip targetClip;
    private GameObject characterPrefab;
    private Analysis analysis;
    private Vector2 previewScroll;
    private string resultMessage;

    private sealed class Analysis
    {
        public readonly List<EditorCurveBinding> Bindings = new List<EditorCurveBinding>();
        public readonly List<AnimationCurve> Curves = new List<AnimationCurve>();
        public readonly SortedSet<string> AddedGroups = new SortedSet<string>(StringComparer.Ordinal);
        public readonly SortedSet<string> MissingPaths = new SortedSet<string>(StringComparer.Ordinal);
        public readonly SortedSet<string> RotationConflicts = new SortedSet<string>(StringComparer.Ordinal);
        public int IgnoredNonTransform;
        public int UnsupportedTransform;

        public bool HasErrors => MissingPaths.Count > 0 || RotationConflicts.Count > 0 || UnsupportedTransform > 0;
    }

    [MenuItem("Tools/Character Animation/Complete Transform Curves")]
    private static void Open()
    {
        var window = GetWindow<CompleteAnimationTransformCurves>("Transform Curve Completion");
        CharacterAnimationPlayer player = UnityEngine.Object.FindFirstObjectByType<CharacterAnimationPlayer>();
        if (window.characterPrefab == null && player != null)
            window.characterPrefab = PrefabUtility.GetCorrespondingObjectFromSource(player.gameObject);
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox(
            "コピー元にあるTransform曲線のうち、追加先にないものを補います。値は追加先の先頭フレームの姿勢から取得し、クリップの終端まで一定にします。既存のキーは変更しません。",
            MessageType.Info);

        EditorGUI.BeginChangeCheck();
        sourceClip = (AnimationClip)EditorGUILayout.ObjectField("コピー元クリップ", sourceClip, typeof(AnimationClip), false);
        targetClip = (AnimationClip)EditorGUILayout.ObjectField("追加先クリップ", targetClip, typeof(AnimationClip), false);
        characterPrefab = (GameObject)EditorGUILayout.ObjectField("キャラクターPrefab", characterPrefab, typeof(GameObject), false);
        if (EditorGUI.EndChangeCheck())
        {
            analysis = null;
            resultMessage = null;
        }

        if (!string.IsNullOrEmpty(resultMessage))
            EditorGUILayout.HelpBox(resultMessage, MessageType.Info);

        bool valid = ValidateSelection(out string error);
        if (!valid) EditorGUILayout.HelpBox(error, MessageType.Warning);

        using (new EditorGUI.DisabledScope(!valid))
        {
            if (GUILayout.Button("追加予定を確認"))
            {
                analysis = Analyze();
                previewScroll = Vector2.zero;
            }
        }

        if (analysis == null) return;
        EditorGUILayout.LabelField($"追加予定: {analysis.Bindings.Count} 曲線 / {analysis.AddedGroups.Count} Transform項目");
        if (analysis.IgnoredNonTransform > 0)
            EditorGUILayout.HelpBox($"Transform以外の {analysis.IgnoredNonTransform} 曲線は対象外です。", MessageType.Info);
        if (analysis.MissingPaths.Count > 0)
            EditorGUILayout.HelpBox($"Prefabに存在しないパス: {analysis.MissingPaths.Count} 件。例: {First(analysis.MissingPaths)}", MessageType.Error);
        if (analysis.RotationConflicts.Count > 0)
            EditorGUILayout.HelpBox($"回転の記録方式が異なるTransform: {analysis.RotationConflicts.Count} 件。例: {First(analysis.RotationConflicts)}", MessageType.Error);
        if (analysis.UnsupportedTransform > 0)
            EditorGUILayout.HelpBox($"読み取れないTransform曲線: {analysis.UnsupportedTransform} 件。追加は中止します。", MessageType.Error);

        previewScroll = EditorGUILayout.BeginScrollView(previewScroll, GUILayout.MinHeight(100));
        int shown = 0;
        foreach (string group in analysis.AddedGroups)
        {
            if (shown++ == 100) break;
            EditorGUILayout.LabelField(group);
        }
        EditorGUILayout.EndScrollView();
        if (analysis.AddedGroups.Count > 100)
            EditorGUILayout.LabelField($"ほか {analysis.AddedGroups.Count - 100} 項目");

        using (new EditorGUI.DisabledScope(!valid || analysis.HasErrors || analysis.Bindings.Count == 0))
        {
            if (GUILayout.Button("不足するTransform曲線を追加"))
                Apply();
        }
    }

    private bool ValidateSelection(out string error)
    {
        if (sourceClip == null || targetClip == null || characterPrefab == null)
        {
            error = "コピー元・追加先・キャラクターPrefabを指定してください。";
            return false;
        }
        if (sourceClip == targetClip)
        {
            error = "コピー元と追加先には別のクリップを指定してください。";
            return false;
        }
        if (!PrefabUtility.IsPartOfPrefabAsset(characterPrefab))
        {
            error = "キャラクターPrefabにはProject内のPrefabアセットを指定してください。";
            return false;
        }
        string targetPath = AssetDatabase.GetAssetPath(targetClip);
        if (string.IsNullOrEmpty(targetPath) || !targetPath.EndsWith(".anim", StringComparison.OrdinalIgnoreCase))
        {
            error = "追加先には編集可能な .anim ファイルを指定してください。";
            return false;
        }
        error = null;
        return true;
    }

    private Analysis Analyze()
    {
        var result = new Analysis();
        GameObject clone = Instantiate(characterPrefab);
        clone.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            foreach (Animator animator in clone.GetComponentsInChildren<Animator>(true))
                animator.enabled = false;
            targetClip.SampleAnimation(clone, 0f);

            var existing = new HashSet<string>(StringComparer.Ordinal);
            var targetRotations = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(targetClip))
            {
                if (binding.type != typeof(Transform)) continue;
                existing.Add(BindingKey(binding));
                if (TryTransformGroup(binding.propertyName, out string group, out string rotationFormat) &&
                    group == "Rotation")
                {
                    if (targetRotations.TryGetValue(binding.path, out string previousFormat) &&
                        previousFormat != rotationFormat)
                        targetRotations[binding.path] = "Mixed";
                    else
                        targetRotations[binding.path] = rotationFormat;
                }
            }

            float endTime = Mathf.Max(targetClip.length,
                targetClip.frameRate > 0f ? 1f / targetClip.frameRate : 1f / 60f);
            foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(sourceClip))
            {
                if (binding.type != typeof(Transform))
                {
                    result.IgnoredNonTransform++;
                    continue;
                }
                if (!TryTransformGroup(binding.propertyName, out string group, out string rotationFormat))
                {
                    result.UnsupportedTransform++;
                    continue;
                }
                if (existing.Contains(BindingKey(binding))) continue;
                if (group == "Rotation" && targetRotations.TryGetValue(binding.path, out string targetFormat) &&
                    targetFormat != rotationFormat)
                {
                    result.RotationConflicts.Add(binding.path);
                    continue;
                }

                Transform bone = string.IsNullOrEmpty(binding.path)
                    ? clone.transform : clone.transform.Find(binding.path);
                if (bone == null)
                {
                    result.MissingPaths.Add(binding.path);
                    continue;
                }
                if (!TryReadLocalTransform(bone, binding.propertyName, out float value))
                {
                    result.UnsupportedTransform++;
                    continue;
                }
                result.Bindings.Add(binding);
                result.Curves.Add(AnimationCurve.Constant(0f, endTime, value));
                result.AddedGroups.Add((string.IsNullOrEmpty(binding.path) ? "(Root)" : binding.path) + " / " + group);
            }
        }
        finally
        {
            DestroyImmediate(clone);
        }
        return result;
    }

    private void Apply()
    {
        // Recheck the assets in case another editor action modified them after the preview.
        if (!ValidateSelection(out _) || analysis == null) return;
        analysis = Analyze();
        if (analysis.HasErrors || analysis.Bindings.Count == 0) return;

        int count = analysis.Bindings.Count;
        Undo.RegisterCompleteObjectUndo(targetClip, "Complete Transform curves");
        AnimationUtility.SetEditorCurves(targetClip, analysis.Bindings.ToArray(), analysis.Curves.ToArray());
        EditorUtility.SetDirty(targetClip);
        AssetDatabase.SaveAssets();
        analysis = null;
        resultMessage = $"{targetClip.name} に {count} 曲線を追加しました。既存のキーは変更していません。";
        Debug.Log(resultMessage, targetClip);
    }

    private static string BindingKey(EditorCurveBinding binding)
        => binding.path + "|" + binding.propertyName;

    private static string First(SortedSet<string> values)
    {
        foreach (string value in values) return value;
        return string.Empty;
    }

    private static bool TryTransformGroup(string property, out string group, out string rotationFormat)
    {
        group = null;
        rotationFormat = null;
        if (property.StartsWith("m_LocalPosition.", StringComparison.Ordinal)) group = "Position";
        else if (property.StartsWith("m_LocalScale.", StringComparison.Ordinal)) group = "Scale";
        else if (property.StartsWith("m_LocalRotation.", StringComparison.Ordinal))
        {
            group = "Rotation";
            rotationFormat = "m_LocalRotation";
        }
        else if (property.StartsWith("localEulerAngles.", StringComparison.Ordinal))
        {
            group = "Rotation";
            rotationFormat = "localEulerAngles";
        }
        else if (property.StartsWith("localEulerAnglesRaw.", StringComparison.Ordinal))
        {
            group = "Rotation";
            rotationFormat = "localEulerAnglesRaw";
        }
        else if (property.StartsWith("localEulerAnglesBaked.", StringComparison.Ordinal))
        {
            group = "Rotation";
            rotationFormat = "localEulerAnglesBaked";
        }
        else if (property.StartsWith("m_LocalEulerAngles.", StringComparison.Ordinal))
        {
            group = "Rotation";
            rotationFormat = "m_LocalEulerAngles";
        }
        return group != null;
    }

    private static bool TryReadLocalTransform(Transform bone, string property, out float value)
    {
        value = 0f;
        if (!TryTransformGroup(property, out string group, out string rotationFormat)) return false;
        int dot = property.LastIndexOf('.');
        char axis = property[dot + 1];
        if (group == "Position") return TryReadVector(bone.localPosition, axis, out value);
        if (group == "Scale") return TryReadVector(bone.localScale, axis, out value);
        if (rotationFormat != "m_LocalRotation") return TryReadVector(bone.localEulerAngles, axis, out value);
        Quaternion rotation = bone.localRotation;
        switch (axis)
        {
            case 'x': value = rotation.x; return true;
            case 'y': value = rotation.y; return true;
            case 'z': value = rotation.z; return true;
            case 'w': value = rotation.w; return true;
            default: return false;
        }
    }

    private static bool TryReadVector(Vector3 vector, char axis, out float value)
    {
        value = 0f;
        switch (axis)
        {
            case 'x': value = vector.x; return true;
            case 'y': value = vector.y; return true;
            case 'z': value = vector.z; return true;
            default: return false;
        }
    }
}
