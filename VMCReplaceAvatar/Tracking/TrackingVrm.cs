using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UniGLTF;
using UniVRM10;
using UnityEngine;
using Object = UnityEngine.Object;
using VMCReplaceAvatar.Configuration;

namespace VMCReplaceAvatar.Tracking
{
    internal static partial class TrackingVrm
    {
        internal static string DirectoryPath => Path.Combine(
            Path.GetDirectoryName(typeof(TrackingVrm).Assembly.Location), "GeneratedVRM");

        internal static string FindCached(string fileName)
        {
            // Only accept our content-addressed files inside GeneratedVRM.
            if (fileName == null || fileName.Length != 68 ||
                !fileName.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase) ||
                !fileName.Take(64).All(Uri.IsHexDigit)) return null;

            var path = Path.Combine(DirectoryPath, fileName);
            if (!File.Exists(path)) return null;
            using (var file = File.OpenRead(path))
            using (var hash = System.Security.Cryptography.SHA256.Create())
            {
                var key = BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "");
                return fileName.StartsWith(key, StringComparison.OrdinalIgnoreCase) ? path : null;
            }
        }

        // Copy only the paths to mapped bones. Keep intermediate transforms, including
        // the Armature, so local rotations can be used by the existing constraints.
        private static Transform CopyBone(Transform bone, Dictionary<Transform, Transform> copies)
        {
            if (bone == null) throw new InvalidDataException("Bone outside the avatar hierarchy.");
            if (copies.TryGetValue(bone, out var copy)) return copy;
            var parent = CopyBone(bone.parent, copies);
            copy = new GameObject(bone.name).transform;
            copy.SetParent(parent, false);
            copy.localPosition = bone.localPosition;
            copy.localRotation = bone.localRotation;
            copy.localScale = bone.localScale;
            copies.Add(bone, copy);
            return copy;
        }

        internal static string Export(GameObject avatar, string avatarPath, Logger log, List<AvatarExpressionBinding> setup)
        {
            var animator = avatar.GetComponent<Animator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isValid || !animator.isHuman)
                throw new InvalidDataException("A valid Humanoid Animator is required on the avatar root.");

            var root = new GameObject("TrackingRig");
            var temporary = new List<Object>();
            try
            {
                var copies = new Dictionary<Transform, Transform> { [avatar.transform] = root.transform };
                var bones = new List<(HumanBodyBones, Transform)>();
                for (int i = 0; i < (int)HumanBodyBones.LastBone; ++i)
                {
                    var id = (HumanBodyBones)i;
                    var bone = animator.GetBoneTransform(id);
                    if (bone != null) bones.Add((id, CopyBone(bone, copies)));
                }
                var humanoid = root.AddComponent<UniHumanoid.Humanoid>();
                humanoid.AssignBones(bones);
                if (humanoid.Hips == null) throw new InvalidDataException("Humanoid Hips is missing.");

                var shader = Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
                if (shader == null) throw new InvalidOperationException("No shader for tracking VRM.");
                var material = new Material(shader) { name = "TrackingMaterial" };
                temporary.Add(material);
                var shapeNames = new Dictionary<string, string[]>();
                var expressions = AddFaces(avatar, root, copies, material, temporary, log, shapeNames, setup);
                if (shapeNames.Count == 0)
                {
                    // A rig without a face still needs a GLB binary buffer.
                    var marker = new GameObject("TrackingMarker");
                    marker.transform.SetParent(humanoid.Hips, false);
                    marker.AddComponent<MeshFilter>().sharedMesh = CreateTriangle(marker.name, temporary);
                    marker.AddComponent<MeshRenderer>().sharedMaterial = material;
                }

                var meta = new VRM10ObjectMeta
                {
                    Name = Path.GetFileNameWithoutExtension(avatarPath) + " (Tracking)",
                    Version = "1.0",
                    Authors = new List<string> { "VMCReplaceAvatar (generated tracking rig)" }
                };
                var bytes = Vrm10Exporter.Export(new GltfExportSettings { ExportOnlyBlendShapePosition = true }, root, vrmMeta: meta);
                Validate(bytes, bones.Count, expressions, shapeNames);

                // VMC can reopen the selected VRM on startup. Keep its path valid
                // across sessions, and reuse identical generated files.
                Directory.CreateDirectory(DirectoryPath);
                string key;
                using (var hash = System.Security.Cryptography.SHA256.Create())
                    key = BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
                string path = Path.Combine(DirectoryPath, key + ".vrm");
                if (FindCached(key + ".vrm") == null)
                {
                    var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllBytes(temp, bytes);
                        if (File.Exists(path))
                            File.Replace(temp, path, temp + ".bak");
                        else
                            File.Move(temp, path);
                    }
                    finally
                    {
                        if (File.Exists(temp)) File.Delete(temp);
                    }
                }
                return path;
            }
            finally
            {
                root.SetActive(false);
                Object.Destroy(root);
                foreach (var item in temporary) Object.Destroy(item);
            }
        }

        private static Mesh CreateTriangle(string name, List<Object> temporary)
        {
            // UniVRM skips meshes without vertices or triangle indices.
            var mesh = new Mesh { name = name };
            temporary.Add(mesh);
            mesh.vertices = new[] { Vector3.zero, Vector3.right * 0.001f, Vector3.up * 0.001f };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.RecalculateNormals();
            return mesh;
        }

        private static void Validate(byte[] bytes, int boneCount, Dictionary<string, List<MorphTargetBinding>> expressions,
            Dictionary<string, string[]> shapeNames)
        {
            if (bytes == null || bytes.Length < 20 || BitConverter.ToUInt32(bytes, 0) != 0x46546C67 ||
                BitConverter.ToInt32(bytes, 8) != bytes.Length)
                throw new InvalidDataException("Invalid exported GLB.");
            var json = JObject.Parse(Encoding.UTF8.GetString(bytes, 20, BitConverter.ToInt32(bytes, 12)));
            var vrm = json["extensions"]?["VRMC_vrm"];
            var bones = vrm?["humanoid"]?["humanBones"] as JObject;
            if ((string)vrm?["specVersion"] != "1.0" || bones == null || bones.Count != boneCount)
                throw new InvalidDataException($"VRM 1.0 export lost Humanoid bones ({bones?.Count}/{boneCount}).");
            foreach (var pair in shapeNames)
            {
                var node = json["nodes"].FirstOrDefault(n => n["mesh"] != null && (string)n["name"] == pair.Key);
                if (node == null) throw new InvalidDataException($"Missing sync mesh: {pair.Key}");
                var mesh = json["meshes"][(int)node["mesh"]];
                var primitive = mesh["primitives"][0];
                var names = mesh["extras"]?["targetNames"] as JArray;
                if ((int)json["accessors"][(int)primitive["attributes"]["POSITION"]]["count"] != 3 ||
                    (primitive["targets"] as JArray)?.Count != pair.Value.Length ||
                    names == null || !names.Values<string>().SequenceEqual(pair.Value))
                    throw new InvalidDataException($"Invalid sync mesh or BlendShape order: {pair.Key}");
            }
            foreach (var pair in expressions)
            {
                string group = PresetAliases.ContainsKey(pair.Key) ? "preset" : "custom";
                var binds = vrm["expressions"]?[group]?[pair.Key]?["morphTargetBinds"] as JArray;
                if (binds == null || binds.Count != pair.Value.Count)
                    throw new InvalidDataException($"Missing VRM {group} binding: {pair.Key}");
                foreach (var bind in binds)
                {
                    int node = (int)bind["node"];
                    int index = (int)bind["index"];
                    int mesh = (int)json["nodes"][node]["mesh"];
                    var targets = json["meshes"][mesh]["primitives"][0]["targets"] as JArray;
                    if (index < 0 || targets == null || index >= targets.Count ||
                        !pair.Value.Any(b => b.Index == index && b.RelativePath == (string)json["nodes"][node]["name"] &&
                            Math.Abs(b.Weight - (float)bind["weight"]) < 0.00001f))
                        throw new InvalidDataException($"Invalid VRM {group} binding: {pair.Key}");
                }
            }
        }
    }
}
