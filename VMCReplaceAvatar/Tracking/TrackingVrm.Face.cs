using System;
using System.Collections.Generic;
using System.Linq;
using UniVRM10;
using UnityEngine;
using Object = UnityEngine.Object;
using VMCReplaceAvatar.Configuration;

namespace VMCReplaceAvatar.Tracking
{
    internal static partial class TrackingVrm
    {
        private static readonly string[] PerfectSyncNames =
        {
            "browDownLeft", "browDownRight", "browInnerUp", "browOuterUpLeft", "browOuterUpRight",
            "cheekPuff", "cheekSquintLeft", "cheekSquintRight",
            "eyeBlinkLeft", "eyeBlinkRight", "eyeLookDownLeft", "eyeLookDownRight",
            "eyeLookInLeft", "eyeLookInRight", "eyeLookOutLeft", "eyeLookOutRight",
            "eyeLookUpLeft", "eyeLookUpRight", "eyeSquintLeft", "eyeSquintRight", "eyeWideLeft", "eyeWideRight",
            "jawForward", "jawLeft", "jawOpen", "jawRight", "mouthClose",
            "mouthDimpleLeft", "mouthDimpleRight", "mouthFrownLeft", "mouthFrownRight", "mouthFunnel",
            "mouthLeft", "mouthLowerDownLeft", "mouthLowerDownRight", "mouthPressLeft", "mouthPressRight",
            "mouthPucker", "mouthRight", "mouthRollLower", "mouthRollUpper", "mouthShrugLower", "mouthShrugUpper",
            "mouthSmileLeft", "mouthSmileRight", "mouthStretchLeft", "mouthStretchRight",
            "mouthUpperUpLeft", "mouthUpperUpRight", "noseSneerLeft", "noseSneerRight", "tongueOut"
        };

        private static string MatchExpression(string name)
        {
            // Accept prefixes (e.g. Face.eyeBlinkLeft, 01_...) and side abbreviations.
            string key = new string(name.Where(char.IsLetterOrDigit).ToArray());
            foreach (var shape in PerfectSyncNames)
            {
                if (key.EndsWith(shape, StringComparison.OrdinalIgnoreCase)) return shape;
                if (shape.EndsWith("Left", StringComparison.Ordinal) &&
                    key.EndsWith(shape.Substring(0, shape.Length - 4) + "L", StringComparison.OrdinalIgnoreCase)) return shape;
                if (shape.EndsWith("Right", StringComparison.Ordinal) &&
                    key.EndsWith(shape.Substring(0, shape.Length - 5) + "R", StringComparison.OrdinalIgnoreCase)) return shape;
            }
            return null;
        }

        // Aliases are ordered by preference. Bind only one equivalent shape per mesh.
        private static readonly Dictionary<string, string[]> PresetAliases = new Dictionary<string, string[]>
        {
            ["aa"] = new[] { "aa", "vrc.v_aa", "viseme_aa", "Fcl_MTH_A", "mouth_a", "あ", "A" },
            ["ih"] = new[] { "ih", "vrc.v_ih", "viseme_ih", "Fcl_MTH_I", "mouth_i", "い", "I" },
            ["ou"] = new[] { "ou", "vrc.v_ou", "viseme_ou", "Fcl_MTH_U", "mouth_u", "う", "U" },
            ["ee"] = new[] { "ee", "vrc.v_e", "vrc.v_ee", "viseme_e", "Fcl_MTH_E", "mouth_e", "え", "E" },
            ["oh"] = new[] { "oh", "vrc.v_oh", "viseme_oh", "Fcl_MTH_O", "mouth_o", "お", "O" },
            ["blink"] = new[] { "blink", "vrc.Blink", "Fcl_EYE_Close", "eye_close", "まばたき", "瞬き" },
            ["blinkLeft"] = new[] { "blinkLeft", "blink_L", "eyeBlinkLeft", "Fcl_EYE_Close_L", "eye_close_L", "wink_L", "ウィンク左", "ウィンク" },
            ["blinkRight"] = new[] { "blinkRight", "blink_R", "eyeBlinkRight", "Fcl_EYE_Close_R", "eye_close_R", "wink_R", "ウィンク右" },
            ["lookUp"] = new[] { "lookUp", "eye_look_up", "vrc.Looking_Up" },
            ["lookDown"] = new[] { "lookDown", "eye_look_down", "vrc.Looking_Down" },
            ["lookLeft"] = new[] { "lookLeft", "eye_look_left", "vrc.Looking_Left" },
            ["lookRight"] = new[] { "lookRight", "eye_look_right", "vrc.Looking_Right" },
            ["happy"] = new[] { "happy", "joy", "Fcl_ALL_Joy", "笑い", "eye_happy", "mouth_smile" },
            ["angry"] = new[] { "angry", "Fcl_ALL_Angry", "怒り", "eye_angry" },
            ["sad"] = new[] { "sad", "sorrow", "Fcl_ALL_Sorrow", "悲しい", "困る", "eye_sad" },
            ["relaxed"] = new[] { "relaxed", "fun", "Fcl_ALL_Fun", "なごみ" },
            ["surprised"] = new[] { "surprised", "surprise", "Fcl_ALL_Surprised", "びっくり", "eye_surprise" },
            ["neutral"] = new[] { "neutral", "Fcl_ALL_Neutral", "通常" }
        };

        private static string NormalizeShape(string name) =>
            new string(name.Where(char.IsLetterOrDigit).ToArray());

        private static Dictionary<string, int[]> MatchPresets(string[] names, Dictionary<string, int> perfectSync)
        {
            var indices = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < names.Length; i++)
            {
                string key = NormalizeShape(names[i]);
                if (!indices.ContainsKey(key)) indices.Add(key, i);
            }
            var result = new Dictionary<string, int[]>();
            foreach (var pair in PresetAliases)
            {
                foreach (var alias in pair.Value)
                {
                    if (!indices.TryGetValue(NormalizeShape(alias), out var index)) continue;
                    result.Add(pair.Key, new[] { index });
                    break;
                }
            }
            void UsePair(string preset, string left, string right)
            {
                if (!result.ContainsKey(preset) && perfectSync.TryGetValue(left, out var l) &&
                    perfectSync.TryGetValue(right, out var r)) result[preset] = new[] { l, r };
            }
            if (!result.ContainsKey("blinkLeft") && perfectSync.TryGetValue("eyeBlinkLeft", out var leftBlink))
                result["blinkLeft"] = new[] { leftBlink };
            if (!result.ContainsKey("blinkRight") && perfectSync.TryGetValue("eyeBlinkRight", out var rightBlink))
                result["blinkRight"] = new[] { rightBlink };
            if (!result.ContainsKey("blink") && result.ContainsKey("blinkLeft") && result.ContainsKey("blinkRight"))
                result["blink"] = new[] { result["blinkLeft"][0], result["blinkRight"][0] };
            UsePair("lookUp", "eyeLookUpLeft", "eyeLookUpRight");
            UsePair("lookDown", "eyeLookDownLeft", "eyeLookDownRight");
            UsePair("lookLeft", "eyeLookOutLeft", "eyeLookInRight");
            UsePair("lookRight", "eyeLookInLeft", "eyeLookOutRight");
            UsePair("happy", "mouthSmileLeft", "mouthSmileRight");
            UsePair("sad", "mouthFrownLeft", "mouthFrownRight");
            UsePair("angry", "browDownLeft", "browDownRight");
            UsePair("surprised", "eyeWideLeft", "eyeWideRight");
            return result;
        }

        internal static IEnumerable<string> Presets => PresetAliases.Keys;
        internal static IEnumerable<string> PerfectSync => PerfectSyncNames;

        internal static List<AvatarExpressionBinding> AutoBindings(string mesh, string[] names)
        {
            var matches = new Dictionary<string, int>();
            for (int i = 0; i < names.Length; i++)
            {
                var key = MatchExpression(names[i]);
                if (key != null && (!matches.ContainsKey(key) ||
                    names[i].Equals(key, StringComparison.OrdinalIgnoreCase))) matches[key] = i;
            }
            var result = new List<AvatarExpressionBinding>();
            foreach (var match in matches)
                result.Add(new AvatarExpressionBinding { expression = match.Key, mesh = mesh, shape = names[match.Value] });
            foreach (var preset in MatchPresets(names, matches))
                foreach (var index in preset.Value)
                    result.Add(new AvatarExpressionBinding { expression = preset.Key, mesh = mesh, shape = names[index] });
            return result;
        }

        internal static bool IsFaceMesh(SkinnedMeshRenderer source, Transform head, string[] names)
        {
            string label = source.name + " " + source.sharedMesh.name;
            bool face = label.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0 ||
                label.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0 ||
                label.Contains("顔") || (source.name.Equals("Body", StringComparison.OrdinalIgnoreCase) &&
                head != null && source.bones.Contains(head));
            for (int i = 0; i < names.Length; i++)
            {
                var name = names[i];
                if (name.StartsWith("vrc.v_", StringComparison.OrdinalIgnoreCase) ||
                    name.IndexOf("blink", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("viseme", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.Contains("まばたき") || name.Contains("笑い")) face = true;
            }
            return face;
        }

        private static Dictionary<string, List<MorphTargetBinding>> AddFaces(GameObject avatar, GameObject root,
            Dictionary<Transform, Transform> copies, Material material, List<Object> temporary, Logger log,
            Dictionary<string, string[]> shapeNames, List<AvatarExpressionBinding> setup)
        {
            var expressions = new Dictionary<string, List<MorphTargetBinding>>();
            var head = avatar.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head);
            if (head == null) throw new InvalidOperationException("Humanoid Head is missing.");
            foreach (var source in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = source.sharedMesh;
                if (mesh == null || mesh.blendShapeCount == 0) continue;
                var names = new string[mesh.blendShapeCount];
                for (int i = 0; i < names.Length; i++) names[i] = mesh.GetBlendShapeName(i);
                var selected = setup == null ? AutoBindings(source.name, names) :
                    setup.Where(b => b.mesh == source.name).ToList();
                if (selected.Count == 0 && !IsFaceMesh(source, head, names)) continue;

                var node = new GameObject(source.name).transform;
                node.SetParent(root.transform, false);
                var renderer = node.gameObject.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = CreateSyncMesh(renderer, copies[head], names, temporary);
                renderer.sharedMaterial = material;
                shapeNames[node.name] = names;

                string path = node.name;
                foreach (var binding in selected)
                {
                    int index = Array.IndexOf(names, binding.shape);
                    if (index < 0) continue;
                    if (!expressions.TryGetValue(binding.expression, out var bindings))
                        expressions.Add(binding.expression, bindings = new List<MorphTargetBinding>());
                    bindings.Add(new MorphTargetBinding(path, index, Mathf.Clamp01(binding.weight)));
                }
                log.Log($"Sync mesh: {path}, {mesh.vertexCount} -> 3 vertices, {names.Length} BlendShapes, {selected.Count} bindings.");
            }

            if (expressions.Count > 0)
            {
                // VRM 1.0 uses custom Expressions in place of the VRM 0.x proxy.
                var vrm = ScriptableObject.CreateInstance<VRM10Object>();
                temporary.Add(vrm);
                var instance = root.AddComponent<Vrm10Instance>();
                instance.enabled = false;
                instance.Vrm = vrm;
                foreach (var pair in expressions)
                {
                    var clip = ScriptableObject.CreateInstance<VRM10Expression>();
                    temporary.Add(clip);
                    clip.name = pair.Key;
                    clip.MorphTargetBindings = pair.Value.ToArray();
                    if (PresetAliases.ContainsKey(pair.Key))
                        vrm.Expression.AddClip((ExpressionPreset)Enum.Parse(typeof(ExpressionPreset), pair.Key), clip);
                    else
                        vrm.Expression.CustomClips.Add(clip);
                }
            }
            int presetCount = expressions.Keys.Count(PresetAliases.ContainsKey);
            log.Log($"Tracking VRM: {presetCount} presets, {expressions.Count - presetCount}/52 Perfect Sync expressions.");
            return expressions;
        }

        // Only weights cross from VMC to the visible avatar. A tiny nonzero delta
        // keeps each target in the exported mesh without copying any face geometry.
        private static Mesh CreateSyncMesh(SkinnedMeshRenderer renderer, Transform head, string[] names, List<Object> temporary)
        {
            var result = CreateTriangle(renderer.name, temporary);
            var delta = new[] { Vector3.forward * 0.00001f, Vector3.zero, Vector3.zero };
            foreach (var name in names)
                result.AddBlendShapeFrame(name, 100f, delta, null, null);
            result.bindposes = new[] { head.worldToLocalMatrix * renderer.transform.localToWorldMatrix };
            result.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1f }, 3).ToArray();
            renderer.bones = new[] { head };
            renderer.rootBone = head;
            return result;
        }
    }
}
