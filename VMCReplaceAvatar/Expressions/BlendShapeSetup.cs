using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using VMCReplaceAvatar.Configuration;
using VMCReplaceAvatar.Tracking;

namespace VMCReplaceAvatar.Expressions
{
    internal static class BlendShapePreset
    {
        private const string Format = "VMCReplaceAvatar.BlendShapeProxy";

        internal static string Encode(string avatar, List<AvatarExpressionBinding> expressions)
        {
            return JsonConvert.SerializeObject(new { format = Format, version = 1, avatar, expressions }, Formatting.Indented);
        }

        internal static List<AvatarExpressionBinding> Decode(string json, Func<string, string, string, bool> available)
        {
            var data = JObject.Parse(json);
            if ((string)data["format"] != Format || data["version"]?.Type != JTokenType.Integer ||
                (int)data["version"] != 1 || !(data["expressions"] is JArray rows))
                throw new InvalidDataException("Unsupported BlendShapeProxy JSON.");

            var result = new List<AvatarExpressionBinding>(rows.Count);
            foreach (var row in rows)
            {
                if (!(row is JObject item) || item["expression"]?.Type != JTokenType.String ||
                    item["mesh"]?.Type != JTokenType.String || item["shape"]?.Type != JTokenType.String ||
                    (item["weight"]?.Type != JTokenType.Float && item["weight"]?.Type != JTokenType.Integer))
                    throw new InvalidDataException($"Invalid binding at row {result.Count + 1}.");

                var binding = new AvatarExpressionBinding
                {
                    expression = (string)item["expression"], mesh = (string)item["mesh"],
                    shape = (string)item["shape"], weight = (float)item["weight"]
                };
                if (!(binding.weight >= 0f && binding.weight <= 1f))
                    throw new InvalidDataException($"Invalid weight at row {result.Count + 1}.");
                if (!available(binding.expression, binding.mesh, binding.shape))
                    throw new InvalidDataException($"No match: {binding.expression} / {binding.mesh} / {binding.shape}");
                result.Add(binding);
            }
            return result;
        }
    }

    internal sealed class BlendShapeSetup
    {
        private sealed class Target
        {
            public SkinnedMeshRenderer Renderer;
            public int Index;
            public float Neutral, Before;
            public string Mesh, Shape;
        }

        private readonly List<Target> _targets = new List<Target>();
        private List<Target> _filtered;
        private const int PageSize = 32;
        private int _page;
        private readonly List<AvatarExpressionBinding> _automatic = new List<AvatarExpressionBinding>();
        private readonly Dictionary<(string, string), Target> _lookup = new Dictionary<(string, string), Target>();
        private readonly string[][] _groups = { TrackingVrm.Presets.ToArray(), TrackingVrm.PerfectSync.ToArray() };
        private readonly string[] _tabs = { "VRM 1.0", "Perfect Sync" };
        private readonly string _name;
        private readonly List<AvatarExpressionBinding> _draft;
        private string _selected = "aa", _search = "";
        private int _group;
        private Vector2 _expressionScroll, _targetScroll, _bindingScroll;
        private bool _preview = true;
        public string Error;
        public bool CloseRequested;
        public bool SaveRequested;
        public List<AvatarExpressionBinding> Snapshot() => _draft.Select(b => b.Copy()).ToList();

        public BlendShapeSetup(GameObject avatar, string name, List<AvatarExpressionBinding> saved)
        {
            _name = name;
            _avatar = avatar;
            var animator = avatar.GetComponent<Animator>();
            if (animator != null && animator.isHuman)
            {
                _head = animator.GetBoneTransform(HumanBodyBones.Head);
                _neck = animator.GetBoneTransform(HumanBodyBones.Neck);
                _leftEye = animator.GetBoneTransform(HumanBodyBones.LeftEye);
                _rightEye = animator.GetBoneTransform(HumanBodyBones.RightEye);
            }
            foreach (var renderer in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = renderer.sharedMesh;
                if (mesh == null || mesh.blendShapeCount == 0) continue;
                var initial = renderer.GetComponent<InitialShapes>()?.initialBlendShapes;
                var names = new string[mesh.blendShapeCount];
                for (int i = 0; i < names.Length; i++)
                {
                    names[i] = mesh.GetBlendShapeName(i);
                    var t = new Target { Renderer = renderer, Index = i, Mesh = renderer.name, Shape = names[i],
                        Neutral = initial != null && i < initial.Count ? initial[i].initialWeight : renderer.GetBlendShapeWeight(i) };
                    _targets.Add(t);
                    if (!_lookup.ContainsKey((t.Mesh, t.Shape))) _lookup.Add((t.Mesh, t.Shape), t);
                }
                _automatic.AddRange(TrackingVrm.AutoBindings(renderer.name, names));
            }
            _draft = (saved ?? _automatic).Select(b => b.Copy()).ToList();
            _filtered = _targets;
            if (_targets.Count == 0) Error = "No BlendShapes found.";
        }

        private readonly GameObject _avatar;
        private readonly Transform _head, _leftEye, _rightEye, _neck;
        private readonly List<BlendShapeSync> _paused = new List<BlendShapeSync>();
        private Camera _camera;
        private float _zoom = 1f;
        private RenderTexture _texture;
        private bool _active;
        private Target _solo;
        private float _soloWeight = 1f;
        private readonly List<Target> _applied = new List<Target>();

        public void Resume()
        {
            if (_active || _avatar == null) return;
            _active = true;
            foreach (var sync in _avatar.GetComponentsInChildren<BlendShapeSync>(true))
            {
                if (!sync.enabled) continue;
                sync.enabled = false;
                _paused.Add(sync);
            }
            foreach (var t in _targets)
            {
                if (t.Renderer == null) continue;
                t.Before = t.Renderer.GetBlendShapeWeight(t.Index);
                t.Renderer.SetBlendShapeWeight(t.Index, t.Neutral);
            }
            if (_head == null) { Error = "Head bone not found."; return; }
            var go = new GameObject("BlendShape face preview") { hideFlags = HideFlags.HideAndDontSave };
            _camera = go.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color32(23, 30, 43, 255);
            _camera.cullingMask = 1 << _head.gameObject.layer;
            _camera.fieldOfView = 27f;
            _camera.nearClipPlane = 0.01f;
            _camera.useOcclusionCulling = false;
            _texture = new RenderTexture(512, 512, 24) { hideFlags = HideFlags.HideAndDontSave };
            _camera.targetTexture = _texture;
            _camera.aspect = 1f;
            UpdateCamera();
            _camera.enabled = true;
        }

        private void UpdateCamera()
        {
            if (_camera == null || _head == null) return;
            var up = _avatar.transform.up;
            var forward = _avatar.transform.forward;
            float scale = _neck != null ? Vector3.Distance(_head.position, _neck.position) : 0f;
            float span = scale > 0.001f ? scale * 3.8f : 0.42f * Mathf.Abs(_avatar.transform.lossyScale.y);
            var center = _head.position + up * (span * 0.19f);
            if (_leftEye != null && _rightEye != null)
            {
                var across = _rightEye.position - _leftEye.position;
                if (across.sqrMagnitude > 0.000001f)
                {
                    span = across.magnitude * 6.2f;
                    center = (_leftEye.position + _rightEye.position) * 0.5f;
                    var normal = Vector3.Cross(across, up).normalized;
                    if (normal.sqrMagnitude > 0.5f)
                        forward = Vector3.Dot(normal, forward) < 0 ? -normal : normal;
                }
            }
            float distance = Mathf.Max(0.05f, span * 0.5f / _zoom / Mathf.Tan(_camera.fieldOfView * Mathf.Deg2Rad * 0.5f));
            _camera.transform.SetPositionAndRotation(center + forward * distance, Quaternion.LookRotation(-forward, up));
        }

        public void Suspend()
        {
            if (!_active) return;
            _active = false;
            _applied.Clear();
            foreach (var t in _targets)
                if (t.Renderer != null) t.Renderer.SetBlendShapeWeight(t.Index, t.Before);
            foreach (var sync in _paused)
                if (sync != null) sync.enabled = true;
            _paused.Clear();
            if (_camera != null)
            {
                _camera.enabled = false;
                _camera.targetTexture = null;
                UnityEngine.Object.Destroy(_camera.gameObject);
                _camera = null;
            }
            if (_texture != null)
            {
                _texture.Release();
                UnityEngine.Object.Destroy(_texture);
                _texture = null;
            }
        }

        private void StopPreview()
        {
            _solo = null;
            foreach (var t in _applied)
                if (t.Renderer != null) t.Renderer.SetBlendShapeWeight(t.Index, t.Neutral);
            _applied.Clear();
        }

        private void Apply(Target t, float weight)
        {
            if (t == null || t.Renderer == null) return;
            if (!_applied.Contains(t)) _applied.Add(t);
            t.Renderer.SetBlendShapeWeight(t.Index, weight * 100f);
        }

        public void Preview()
        {
            if (!_active) return;
            UpdateCamera();
            if (_solo != null) { Apply(_solo, _soloWeight); return; }
            if (!_preview) return;
            foreach (var binding in _draft)
            {
                if (binding.expression != _selected) continue;
                if (_lookup.TryGetValue((binding.mesh, binding.shape), out var target))
                    Apply(target, binding.weight);
            }
        }

        internal static Rect FaceBounds
        {
            get
            {
                float available = Mathf.Max(0, Bounds.x - 16);
                float side = Mathf.Max(0f, Mathf.Min(available, Screen.height - 56));
                return new Rect(8 + (available - side) / 2, (Screen.height - side - 40) / 2, side, side + 40);
            }
        }


        private void Select(string expression)
        {
            StopPreview();
            _selected = expression;
            _bindingScroll = Vector2.zero;
        }

        internal static Rect Bounds
        {
            get
            {
                float width = Mathf.Min(Mathf.Clamp(Screen.width * 0.48f, 520f, 680f), Screen.width * 0.68f);
                return new Rect(Screen.width - width - 8, 8, width, Mathf.Min(580, Screen.height - 16));
            }
        }

        private string _presetStatus;

        private void TransferPreset(bool save)
        {
            try
            {
                // VMC's convenience dialogs hardcode PNG as their default extension.
                var dialog = new WindowsDialogs.OpenFileName
                {
                    structSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(WindowsDialogs.OpenFileName)),
                    title = save ? "Save BlendShapeProxy JSON" : "Load BlendShapeProxy JSON",
                    filter = "BlendShapeProxy JSON (*.json)\0*.json\0\0",
                    filterIndex = 1,
                    defExt = "json",
                    file = new string('\0', 1024),
                    maxFile = 1024,
                    // Explorer, no directory change, existing path, overwrite prompt / existing file.
                    flags = 0x80000 | 0x8 | 0x800 | (save ? 0x2 : 0x1000)
                };
                if (!(save ? WindowsDialogs.GetSaveFileName(dialog) : WindowsDialogs.GetOpenFileName(dialog))) return;
                string path = dialog.file.TrimEnd('\0');
                if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Select a .json file.");

                if (save)
                {
                    File.WriteAllText(path, BlendShapePreset.Encode(_name, _draft));
                    _presetStatus = $"Saved {_draft.Count} bindings to {Path.GetFileName(path)}";
                }
                else
                {
                    var groups = new HashSet<string>(_groups.SelectMany(g => g));
                    var loaded = BlendShapePreset.Decode(File.ReadAllText(path),
                        (expression, mesh, shape) => groups.Contains(expression) && _lookup.ContainsKey((mesh, shape)));
                    StopPreview();
                    _draft.Clear();
                    _draft.AddRange(loaded);
                    _bindingScroll = Vector2.zero;
                    _presetStatus = $"Loaded {loaded.Count} bindings. Use Save VRM to apply.";
                }
            }
            catch (Exception ex)
            {
                _presetStatus = (save ? "Save failed: " : "Load failed: ") + ex.Message;
            }
        }


        public void Draw(bool busy)
        {
            if (_texture != null)
            {
                var face = FaceBounds;
                if (Event.current.type == EventType.Repaint)
                    GUI.DrawTexture(new Rect(face.x, face.y, face.width, face.width), _texture, ScaleMode.StretchToFill, false);
                GUILayout.BeginArea(new Rect(face.x, face.yMax - 40, face.width, 40), GUI.skin.box);
                using (new GUILayout.HorizontalScope())
                {
                    GUILayout.Label("Zoom", GUILayout.Width(42));
                    _zoom = GUILayout.HorizontalSlider(_zoom, 0.5f, 2f);
                    if (GUILayout.Button("1x", GUILayout.Width(34), GUILayout.Height(20))) _zoom = 1f;
                }
                GUILayout.EndArea();
            }
            var bounds = Bounds;
            float width = bounds.width;
            float height = bounds.height;
            GUILayout.BeginArea(bounds, GUI.skin.box);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && !busy;
            using (new GUILayout.HorizontalScope())
            {
                GUILayout.Label("BlendShapeProxy Setup   /   " + _name, GUILayout.Height(24));
                if (GUILayout.Button("Cancel", GUILayout.Width(76))) CloseRequested = true;
            }
            int group = GUILayout.Toolbar(_group, _tabs);
            if (group != _group)
            {
                _group = group;
                _expressionScroll = Vector2.zero;
                Select(_groups[group][0]);
            }
            using (new GUILayout.HorizontalScope())
            {
                _expressionScroll = GUILayout.BeginScrollView(_expressionScroll, GUILayout.Width(width * 0.31f));
                foreach (string key in _groups[_group])
                {
                    int count = _draft.Count(b => b.expression == key);
                    if (GUILayout.Toggle(key == _selected, key + (count > 0 ? $"  ({count})" : ""), GUI.skin.button)
                        && key != _selected) Select(key);
                }
                GUILayout.EndScrollView();
                using (new GUILayout.VerticalScope())
                {
                    using (new GUILayout.HorizontalScope())
                    {
                        GUILayout.Label(_selected);
                        if (GUILayout.Button("Auto", GUILayout.Width(55)))
                        {
                            StopPreview();
                            _draft.RemoveAll(b => b.expression == _selected);
                            _draft.AddRange(_automatic.Where(b => b.expression == _selected).Select(b => b.Copy()));
                        }
                        if (GUILayout.Button("Clear", GUILayout.Width(55)))
                        {
                            StopPreview();
                            _draft.RemoveAll(b => b.expression == _selected);
                        }
                        bool preview = GUILayout.Toggle(_preview && _solo == null, "Preview", GUILayout.Width(80));
                        if (preview != (_preview && _solo == null))
                        {
                            StopPreview();
                            _preview = preview;
                        }
                    }
                    _bindingScroll = GUILayout.BeginScrollView(_bindingScroll, GUI.skin.box, GUILayout.Height(height * 0.23f));
                    AvatarExpressionBinding remove = null;
                    foreach (var b in _draft.Where(b => b.expression == _selected))
                    {
                        GUILayout.Label(b.mesh + " / " + b.shape);
                        using (new GUILayout.HorizontalScope())
                        {
                            b.weight = GUILayout.HorizontalSlider(b.weight, 0f, 1f);
                            GUILayout.Label($"{b.weight:P0}", GUILayout.Width(55));
                            if (GUILayout.Button("Remove", GUILayout.Width(68))) remove = b;
                        }
                    }
                    if (remove != null) { StopPreview(); _draft.Remove(remove); }
                    if (!_draft.Any(b => b.expression == _selected)) GUILayout.Label("Select a BlendShape below.");
                    GUILayout.EndScrollView();
                    using (new GUILayout.HorizontalScope())
                    {
                        GUILayout.Label("Search", GUILayout.Width(52));
                        string search = GUILayout.TextField(_search);
                        if (GUILayout.Button("x", GUILayout.Width(26))) search = "";
                        if (_search != search)
                        {
                            _search = search;
                            _page = 0;
                            _targetScroll = Vector2.zero;
                            _filtered = _targets.Where(t => t.Mesh.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                t.Shape.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                        }
                    }
                    // Bound IMGUI work even when an avatar has hundreds of keys.
                    int pages = Math.Max(1, (_filtered.Count + PageSize - 1) / PageSize);
                    using (new GUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("<", GUILayout.Width(36)) && _page > 0) { _page--; _targetScroll = Vector2.zero; }
                        GUILayout.Label($"{_filtered.Count} keys    /    Page {_page + 1} of {pages}");
                        if (GUILayout.Button(">", GUILayout.Width(36)) && _page + 1 < pages) { _page++; _targetScroll = Vector2.zero; }
                    }
                    if (_solo != null)
                    {
                        using (new GUILayout.HorizontalScope())
                        {
                            if (GUILayout.Button("End solo", GUILayout.Width(78))) StopPreview();
                            _soloWeight = GUILayout.HorizontalSlider(_soloWeight, 0f, 1f);
                            GUILayout.Label($"{_soloWeight:P0}", GUILayout.Width(54));
                        }
                    }
                    _targetScroll = GUILayout.BeginScrollView(_targetScroll);
                    for (int i = _page * PageSize; i < Math.Min((_page + 1) * PageSize, _filtered.Count); i++)
                    {
                        var t = _filtered[i];
                        bool assigned = _draft.Any(b => b.expression == _selected && b.mesh == t.Mesh && b.shape == t.Shape);
                        using (new GUILayout.HorizontalScope())
                        {
                            if (GUILayout.Toggle(_solo == t, "Solo", GUI.skin.button, GUILayout.Width(48)) != (_solo == t))
                            {
                                bool start = _solo != t;
                                StopPreview();
                                if (start) { _solo = t; _soloWeight = 1f; }
                            }
                            if (GUILayout.Button((assigned ? "[x]  " : "+  ") + t.Mesh + " / " + t.Shape) && !assigned)
                            {
                                StopPreview();
                                _draft.Add(new AvatarExpressionBinding { expression = _selected, mesh = t.Mesh, shape = t.Shape });
                            }
                        }
                    }
                    GUILayout.EndScrollView();
                }
            }
            GUILayout.Label(Error ?? _presetStatus ?? "JSON saves bindings only. Save VRM applies them.");
            using (new GUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Auto All", GUILayout.Width(72), GUILayout.Height(30)))
                {
                    StopPreview();
                    _draft.Clear();
                    _draft.AddRange(_automatic.Select(b => b.Copy()));
                }
                GUI.enabled = enabled && !busy && _targets.Count > 0;
                if (GUILayout.Button("Load JSON", GUILayout.Height(30))) TransferPreset(false);
                if (GUILayout.Button("Save JSON", GUILayout.Height(30))) TransferPreset(true);
                if (GUILayout.Button(busy ? "Loading..." : "Save VRM", GUILayout.Width(142), GUILayout.Height(30)))
                {
                    StopPreview();
                    SaveRequested = true;
                }
            }
            GUI.enabled = enabled;
            GUILayout.EndArea();
        }
    }
}
