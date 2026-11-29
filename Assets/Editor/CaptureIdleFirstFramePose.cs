using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public static class CaptureIdleFirstFramePose
{
    [MenuItem("Tools/Character Animation/Capture Idle First Frame Pose")]
    public static void Capture()
    {
        const string idlePath = "Assets/Animation/Idle.anim";
        const string bindingTemplatePath = "Assets/Animation/軽い挨拶_vmd.anim";
        AnimationClip idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(idlePath);
        AnimationClip bindingTemplate = AssetDatabase.LoadAssetAtPath<AnimationClip>(bindingTemplatePath);
        CharacterAnimationPlayer player = UnityEngine.Object.FindFirstObjectByType<CharacterAnimationPlayer>();
        GameObject prefab = player != null
            ? PrefabUtility.GetCorrespondingObjectFromSource(player.gameObject) : null;
        if (idle == null || bindingTemplate == null || prefab == null)
        {
            Debug.LogError("Idle, binding template, or the character prefab could not be found. No curves were changed.");
            return;
        }

        GameObject clone = UnityEngine.Object.Instantiate(prefab);
        clone.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            Animator animator = clone.GetComponent<Animator>();
            if (animator != null) animator.enabled = false;
            idle.SampleAnimation(clone, 0f);

            var animatedGroups = new HashSet<string>();
            foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(idle))
            {
                string group = TransformGroup(binding.propertyName);
                if (binding.type == typeof(Transform) && group != null)
                    animatedGroups.Add(binding.path + "|" + group);
            }

            var bindings = new List<EditorCurveBinding>();
            var curves = new List<AnimationCurve>();
            var missingPaths = new HashSet<string>();
            float endTime = Mathf.Max(idle.length, 1f / idle.frameRate);
            foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(bindingTemplate))
            {
                string group = TransformGroup(binding.propertyName);
                if (binding.type != typeof(Transform) || group == null ||
                    animatedGroups.Contains(binding.path + "|" + group)) continue;

                Transform bone = string.IsNullOrEmpty(binding.path)
                    ? clone.transform : clone.transform.Find(binding.path);
                if (bone == null)
                {
                    missingPaths.Add(binding.path);
                    continue;
                }

                if (!TryReadLocalTransform(bone, binding.propertyName, out float value)) continue;
                bindings.Add(binding);
                curves.Add(AnimationCurve.Constant(0f, endTime, value));
            }

            if (missingPaths.Count > 0)
            {
                Debug.LogError($"Character prefab is missing {missingPaths.Count} animation paths. No curves were changed. Example: {First(missingPaths)}");
                return;
            }
            if (bindings.Count == 0)
            {
                Debug.Log("Idle already has all body Transform groups from the binding template.");
                return;
            }

            Undo.RegisterCompleteObjectUndo(idle, "Capture Idle first frame pose");
            AnimationUtility.SetEditorCurves(idle, bindings.ToArray(), curves.ToArray());
            EditorUtility.SetDirty(idle);
            AssetDatabase.SaveAssets();
            Debug.Log($"Idle first-frame model pose captured: {bindings.Count} constant curves added. Existing Idle curves were kept.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(clone);
        }
    }

    private static string First(HashSet<string> values)
    {
        foreach (string value in values) return value;
        return string.Empty;
    }

    private static string TransformGroup(string property)
    {
        if (property.IndexOf("Position", StringComparison.OrdinalIgnoreCase) >= 0) return "Position";
        if (property.IndexOf("Rotation", StringComparison.OrdinalIgnoreCase) >= 0 ||
            property.IndexOf("EulerAngles", StringComparison.OrdinalIgnoreCase) >= 0) return "Rotation";
        if (property.IndexOf("Scale", StringComparison.OrdinalIgnoreCase) >= 0) return "Scale";
        return null;
    }

    private static bool TryReadLocalTransform(Transform bone, string property, out float value)
    {
        value = 0f;
        int dot = property.LastIndexOf('.');
        if (dot < 0 || dot == property.Length - 1) return false;
        char axis = property[dot + 1];
        if (property.StartsWith("m_LocalPosition.", StringComparison.Ordinal))
        {
            Vector3 p = bone.localPosition;
            value = axis == 'x' ? p.x : axis == 'y' ? p.y : p.z;
            return true;
        }
        if (property.StartsWith("m_LocalRotation.", StringComparison.Ordinal))
        {
            Quaternion q = bone.localRotation;
            value = axis == 'x' ? q.x : axis == 'y' ? q.y : axis == 'z' ? q.z : q.w;
            return true;
        }
        if (property.StartsWith("m_LocalScale.", StringComparison.Ordinal))
        {
            Vector3 s = bone.localScale;
            value = axis == 'x' ? s.x : axis == 'y' ? s.y : s.z;
            return true;
        }
        return false;
    }
}
