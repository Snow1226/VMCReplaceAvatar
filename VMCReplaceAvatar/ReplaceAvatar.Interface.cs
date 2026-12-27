using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using VMC;
using VMCMod;
using VMCReplaceAvatar.Configuration;
using VMCReplaceAvatar.Expressions;

namespace VMCReplaceAvatar
{
    public partial class ReplaceAvatar
    {
        private Vector2 _scrollPosition = Vector2.zero;
        private Vector2 _skinnedMeshScrollPosition = Vector2.zero;

        private string _address;
        private string _port;
        private string _lightPort;

        private bool _displayUI;

        private bool _debugLoad = false;

        private bool _debugPose = false;

        private bool _replaceAvatarUIEnable = true;
        private bool _lightUIEnable = false;
        private bool _portUIEnable = false;

        private string _fpsText;
        private float _deltaTime = 0.0f;

        [OnSetting]
        public void OnSetting()
        {
            _displayUI = true;
            if (isActiveAndEnabled) _setup?.Resume();
        }

        private GUISkin _panelSkin;
        private GUIStyle _heading, _primary, _value;
        private readonly List<Texture2D> _uiTextures = new List<Texture2D>();
        private Vector2 _panelScroll;

        private Texture2D Solid(byte r, byte g, byte b)
        {
            var texture = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            texture.SetPixel(0, 0, new Color32(r, g, b, 255));
            texture.Apply(false, true);
            _uiTextures.Add(texture);
            return texture;
        }

        private void CreatePanelSkin()
        {
            _panelSkin = Instantiate(GUI.skin);
            _panelSkin.hideFlags = HideFlags.HideAndDontSave;
            var panel = Solid(23, 30, 43);
            var field = Solid(12, 18, 29);
            var button = Solid(48, 62, 83);
            var hover = Solid(65, 84, 110);
            var active = Solid(12, 112, 112);
            var highlight = Solid(18, 133, 129);
            var accent = new Color32(105, 230, 209, 255);

            var box = _panelSkin.box;
            box.border = new RectOffset();
            box.normal.background = panel;
            box.padding = new RectOffset(12, 12, 10, 10);
            var action = _panelSkin.button;
            action.border = new RectOffset();
            action.padding = new RectOffset(6, 6, 5, 5);
            action.normal.background = button;
            action.hover.background = hover;
            action.active.background = action.onNormal.background = active;
            action.onHover.background = action.onActive.background = highlight;
            action.normal.textColor = action.onNormal.textColor = Color.white;
            var input = _panelSkin.textField;
            input.border = new RectOffset();
            input.normal.background = input.hover.background = input.focused.background = field;
            input.padding = new RectOffset(7, 7, 5, 5);
            _panelSkin.label.normal.textColor = new Color32(222, 231, 245, 255);
            _panelSkin.toggle.onNormal.textColor = accent;
            _heading = new GUIStyle(_panelSkin.label) { fontSize = 15 };
            _heading.normal.textColor = accent;
            _primary = new GUIStyle(action);
            _primary.normal.background = active;
            _primary.hover.background = highlight;
            _value = new GUIStyle(_panelSkin.label);
            _value.normal.textColor = accent;
        }

        private ControlWPFWindow _vmcWindow;
        private ControlWPFWindow _blockedWindow;
        private CameraMouseControl _blockedCamera;
        private readonly Rect[] _panelRects = new Rect[4];
        private int _panelCount;
        private Rect _panelViewport, _toolbarRect, _scrollbarRect;
        private Vector2 _guiOrigin;
        private bool _mouseCaptured;
        private Coroutine _mouseGuard;

        private void OnEnable()
        {
            Camera.onPreCull += ApplyCameraLayers;
            Application.logMessageReceived += RecordFrustumError;
            Camera.onPostRender += RestoreDisplayCamera;
            _mouseGuard = StartCoroutine(GuardMouseInput());
            if (_displayUI) _setup?.Resume();
        }

        private void OnDisable()
        {
            _gestures.Release();
            if (_leftMarker != null) Destroy(_leftMarker);
            if (_rightMarker != null) Destroy(_rightMarker);
            _leftMarker = _rightMarker = null;
            ReleaseArms();
            FlushMenuSettings();
            DetachCalibrationCheck();
            Camera.onPreCull -= ApplyCameraLayers;
            Application.logMessageReceived -= RecordFrustumError;
            Camera.onPostRender -= RestoreDisplayCamera;
            RestoreCameraLayers();
            HideMirror();
            CancelAdjustment();
            _setup?.Suspend();
            if (_mouseGuard != null) StopCoroutine(_mouseGuard);
            _mouseGuard = null;
            _mouseCaptured = false;
            RestoreMouseInput();
        }

        private void RestoreMouseInput()
        {
            if (_blockedWindow != null) _blockedWindow.enabled = true;
            if (_blockedCamera != null) _blockedCamera.enabled = true;
            _blockedWindow = null;
            _blockedCamera = null;
        }

        // Run after Update (including VMC's command queue), before its mouse handlers in LateUpdate.
        private System.Collections.IEnumerator GuardMouseInput()
        {
            var endOfFrame = new WaitForEndOfFrame();
            while (true)
            {
                yield return null;
                bool left = Input.GetMouseButton(0);
                bool held = left || Input.GetMouseButton(1) || Input.GetMouseButton(2);
                if (!held) _mouseCaptured = false;
                if (!_mouseCaptured && (!_displayUI || (!held && Input.GetAxis("Mouse ScrollWheel") == 0f)
                    || !PointerOverInterface())) continue;

                _mouseCaptured = held;
                var camera = CameraMouseControl.Current;
                if (camera != null && camera.isActiveAndEnabled)
                {
                    _blockedCamera = camera;
                    camera.enabled = false;
                }
                if (left)
                {
                    if (_vmcWindow == null) _vmcWindow = FindObjectOfType<ControlWPFWindow>();
                    if (_vmcWindow != null && _vmcWindow.isActiveAndEnabled)
                    {
                        _blockedWindow = _vmcWindow;
                        _blockedWindow.enabled = false;
                    }
                }
                yield return endOfFrame;
                RestoreMouseInput();
            }
        }

        private bool PointerOverInterface()
        {
            var mouse = Input.mousePosition;
            var point = new Vector2(mouse.x, Screen.height - mouse.y);
            if (_setup != null) return BlendShapeSetup.Bounds.Contains(point) || BlendShapeSetup.FaceBounds.Contains(point);
            if (_toolbarRect.Contains(point) || (Screen.width > 700 && StatusRect.Contains(point))) return true;
            if (!_panelViewport.Contains(point)) return false;
            if (_scrollbarRect.Contains(point)) return true;
            for (int i = 0; i < _panelCount; i++)
                if (_panelRects[i].Contains(point)) return true;
            return false;
        }

        private static Rect StatusRect => new Rect(8, Screen.height - 48, 158, 36);

        private void RecordPanel()
        {
            if (Event.current.type != EventType.Repaint) return;
            var rect = GUILayoutUtility.GetLastRect();
            rect.position = GUIUtility.GUIToScreenPoint(rect.position) - _guiOrigin;
            _panelRects[_panelCount++] = rect;
        }

        private void OnGUI()
        {
            UpdateWheelVisibility();
            if (!_displayUI) return;
            var previous = GUI.skin;
            bool enabled = GUI.enabled;
            try
            {
                if (!_panelSkin) CreatePanelSkin();
                GUI.skin = _panelSkin;
                DrawInterface();
            }
            finally
            {
                GUI.enabled = enabled;
                GUI.skin = previous;
            }
        }

        private void DrawInterface()
        {
            if (_setup != null)
            {
                _setup.Draw(_generatingVrm);
                if (_setup.CloseRequested || _avatarModel == null)
                {
                    _setup.Suspend();
                    _setup = null;
                }
                else if (_setup.SaveRequested)
                {
                    _setup.SaveRequested = false;
                    ImportTrackingVrm(_loadedAvatarPath, _setup.Snapshot());
                }
                return;
            }

            if (Event.current.type == EventType.Repaint)
            {
                _guiOrigin = GUIUtility.GUIToScreenPoint(Vector2.zero);
                _panelCount = 0;
                _scrollbarRect = default(Rect);
            }
            int count = (_expressionUIEnable ? 1 : 0) + (_portUIEnable ? 1 : 0)
                + (_lightUIEnable ? 1 : 0) + (_replaceAvatarUIEnable ? 1 : 0);
            if (count > 0)
            {
                float width = Mathf.Min(Screen.width - 16, count * 304 + 20);
                bool stack = width < count * 286 + 20;
                _panelViewport = new Rect(Screen.width - width - 8, 8, width, Screen.height - 76);
                GUILayout.BeginArea(_panelViewport);
                _panelScroll = GUILayout.BeginScrollView(_panelScroll);
                using (new GUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    if (stack) GUILayout.BeginVertical();
                    float size = Mathf.Min(294, width - 30);
                    if (_expressionUIEnable)
                    {
                        using (new GUILayout.VerticalScope(GUI.skin.box, GUILayout.Width(size))) DrawExpressionPanel(size);
                        RecordPanel();
                    }
                    if (_portUIEnable)
                    {
                        using (new GUILayout.VerticalScope(GUI.skin.box, GUILayout.Width(size))) DrawNetwork();
                        RecordPanel();
                    }
                    if (_lightUIEnable)
                    {
                        using (new GUILayout.VerticalScope(GUI.skin.box, GUILayout.Width(size))) DrawLights();
                        RecordPanel();
                    }
                    if (_replaceAvatarUIEnable)
                    {
                        using (new GUILayout.VerticalScope(GUI.skin.box, GUILayout.Width(size))) DrawAvatar();
                        RecordPanel();
                    }
                    if (stack) GUILayout.EndVertical();
                }
                if (Event.current.type == EventType.Repaint && GUILayoutUtility.GetLastRect().height > _panelViewport.height)
                {
                    float track = GUI.skin.verticalScrollbar.fixedWidth + GUI.skin.verticalScrollbar.margin.left;
                    _scrollbarRect = new Rect(_panelViewport.xMax - track, _panelViewport.y, track, _panelViewport.height);
                }
                GUILayout.EndScrollView();
                GUILayout.EndArea();
            }

            float bar = Mathf.Min(Screen.width - 16, 510);
            if (Screen.width > 700)
                GUI.Box(StatusRect, _fpsText);
            _toolbarRect = new Rect(Screen.width - bar - 8, Screen.height - 58, bar, 50);
            GUILayout.BeginArea(_toolbarRect, GUI.skin.box);
            using (new GUILayout.HorizontalScope())
            {
                PanelButton("Expression", ref _expressionUIEnable);
                PanelButton("Protocol", ref _portUIEnable);
                PanelButton("Light", ref _lightUIEnable);
                PanelButton("Avatar", ref _replaceAvatarUIEnable);
                if (GUILayout.Button("×", GUILayout.Width(28), GUILayout.Height(28))) _displayUI = false;
            }
            GUILayout.EndArea();
        }

        private void PanelButton(string title, ref bool visible)
        {
            if (GUILayout.Button(title, visible ? _primary : GUI.skin.button, GUILayout.ExpandWidth(true), GUILayout.Height(28)))
                visible = !visible;
        }

        private static bool ApplyPort(string text, out int port)
        {
            bool valid = int.TryParse(text, out port) && port > 0 && port <= 65535;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && valid;
            bool apply = GUILayout.Button("Apply", GUILayout.Width(58));
            GUI.enabled = enabled;
            return apply;
        }

        private void DrawNetwork()
        {
            GUILayout.Label("VMC Protocol", _heading);
            GUILayout.Space(8);
            GUILayout.Label("Floor offset sender");
            using (new GUILayout.HorizontalScope())
            {
                GUILayout.Label("Address");
                GUILayout.Label("Port", GUILayout.Width(126));
            }
            using (new GUILayout.HorizontalScope())
            {
                _address = GUILayout.TextField(_address, GUILayout.MinWidth(50), GUILayout.ExpandWidth(true));
                _port = GUILayout.TextField(_port, GUILayout.Width(62));
                if (ApplyPort(_port, out int port) &&
                    (_address != _config.FloorOffsetSenderAddress || port != _config.FloorOffsetPort))
                {
                    _floorOffset.RemoveTask(_config.FloorOffsetPort);
                    _config.FloorOffsetSenderAddress = _address;
                    _config.FloorOffsetPort = port;
                    _floorOffset.AddSendTask();
                }
            }
            GUILayout.Space(12);
            GUILayout.Label("Light receiver port");
            using (new GUILayout.HorizontalScope())
            {
                _lightPort = GUILayout.TextField(_lightPort);
                if (ApplyPort(_lightPort, out int port) && port != _config.LightReceivePort)
                {
                    _lightManager.OscServerFinalized();
                    _config.LightReceivePort = port;
                    _lightManager.Initialize();
                }
            }
        }

        private float Adjustment(string label, float value, float min, float max, float step)
        {
            GUILayout.Space(8);
            using (new GUILayout.HorizontalScope())
            {
                GUILayout.Label(label);
                GUILayout.FlexibleSpace();
                GUILayout.Label(value.ToString(step < 0.01f ? "0.000" : "0.00"), _value, GUILayout.Width(68));
            }
            value = GUILayout.HorizontalSlider(value, min, max);
            using (new GUILayout.HorizontalScope())
            {
                if (GUILayout.Button(step < 0.01f ? "-0.01" : "-0.1")) value -= step * 10;
                if (GUILayout.Button(step < 0.01f ? "-0.001" : "-0.01")) value -= step;
                if (GUILayout.Button(step < 0.01f ? "+0.001" : "+0.01")) value += step;
                if (GUILayout.Button(step < 0.01f ? "+0.01" : "+0.1")) value += step * 10;
            }
            return Mathf.Clamp(value, min, max);
        }

        private void DrawLights()
        {
            GUILayout.Label("Lighting", _heading);
            bool useVRCLV = GUILayout.Toggle(_config.UseVRCLV, "Use VRCLV");
            if (useVRCLV != _config.UseVRCLV)
            {
                _config.UseVRCLV = useVRCLV;
                SaveConfig();
            }
            if (useVRCLV)
            {
                GUILayout.Label("Directional Light", _heading);
                _config.VRCLVDirectionalMultiplier = Adjustment("Intensity multiplier",
                    _config.VRCLVDirectionalMultiplier, 0f, 20f, 0.01f);
            }
            GUILayout.Label("SaberLight", _heading);
            _config.EnableSaberLight = GUILayout.Toggle(_config.EnableSaberLight, "Enable SaberLight");
            float range = _config.SaberLightRange;
            if (useVRCLV)
                _config.SaberSourceSize = Adjustment("Source size", _config.SaberSourceSize, 0.001f, 2f, 0.001f);
            else
                range = Adjustment("Range", range, 0.01f, 20f, 0.01f);
            float intensity = Adjustment("Intensity", _config.SaberLightIntensity, 0.01f, 20f, 0.01f);
            if (range != _config.SaberLightRange || intensity != _config.SaberLightIntensity)
            {
                _config.SaberLightRange = range;
                _config.SaberLightIntensity = intensity;
                _lightManager.SetLightData();
            }
        }

        private string[] _footwearNames = Array.Empty<string>();
        private float _nextFpsRefresh;

        private void DrawMeshRows(ref Vector2 scroll, float height, List<MeshSetting> settings = null)
        {
            const float rowHeight = 22f;
            int count = settings == null ? _footwearNames.Length : settings.Count;
            var viewport = GUILayoutUtility.GetRect(1f, height, GUILayout.ExpandWidth(true));
            float width = Mathf.Max(1f, viewport.width - 20f);
            var content = new Rect(0, 0, width, count * rowHeight);
            scroll = GUI.BeginScrollView(viewport, scroll, content);
            int first = Mathf.Max(0, Mathf.FloorToInt(scroll.y / rowHeight));
            int end = Mathf.Min(count, Mathf.CeilToInt((scroll.y + height) / rowHeight));
            for (int i = first; i < end; i++)
            {
                var row = new Rect(0, i * rowHeight, width, rowHeight);
                if (settings == null)
                {
                    if (GUI.Toggle(row, _selectedSkinnedMeshToggle == i, _footwearNames[i]))
                        _selectedSkinnedMeshToggle = i;
                }
                else
                {
                    var mesh = settings[i];
                    bool sync = GUI.Toggle(row, mesh.isSync, mesh.meshName);
                    if (sync != mesh.isSync)
                    {
                        mesh.isSync = sync;
                        SaveConfig();
                    }
                }
            }
            GUI.EndScrollView();
        }

        private void DrawAvatar()
        {
            GUILayout.Label("Replace Avatar", _heading);
            if (!string.IsNullOrEmpty(_avatarFileName)) GUILayout.Label(_avatarFileName);
            if (GUILayout.Button(_generatingVrm ? "Loading VRM..." : "Change avatar", _primary, GUILayout.Height(34)))
                ChangeAvatar();

            bool vrmReady = _vrmModel != null && _vrmArmature != null && _currentAvatarMeshSetting != null;
            if (vrmReady)
                _config.avatarSelfScaling = GUILayout.Toggle(_config.avatarSelfScaling, "Avatar self scaling");
            var floor = GUILayout.Toggle(_floorDisplay, "Display Dummy Floor");
            if (floor != _floorDisplay)
            {
                _floorDisplay = floor;
                _floorObject.SetActive(_floorDisplay);
            }

            if (vrmReady)
            {
                float offset = Adjustment("Height offset", _vrmArmature.transform.localPosition.y, -0.5f, 0.5f, 0.001f);
                if (offset != _vrmArmature.transform.localPosition.y)
                {
                    CancelAdjustment();
                    SetArmatureY(offset);
                    if (_avatarModel != null)
                        SaveFloor();
                }
                if (_avatarModel != null)
                {
                    GUILayout.Space(5);
                    using (new GUILayout.VerticalScope(GUI.skin.box))
                    {
                        using (new GUILayout.HorizontalScope())
                        {
                            GUILayout.Label("Footwear", _heading);
                            if (GUILayout.Button("Adjust"))
                                StartAdjustment(_selectedSkinnedMeshToggle);
                        }
                        DrawMeshRows(ref _skinnedMeshScrollPosition, 140f);
                    }
                }

                GUILayout.Space(10);

                using (new GUILayout.VerticalScope(GUI.skin.box))
                {
                    GUILayout.Label("BlendShape sync", _heading);
                    bool preferSync = GUILayout.Toggle(_config.PrioritizeFaceBlendShapeSync,
                        "Use Face Sync");
                    if (preferSync != _config.PrioritizeFaceBlendShapeSync)
                    {
                        _config.PrioritizeFaceBlendShapeSync = preferSync;
                        ConfigStore.Save(_config);
                    }
                    if (_canEditExpressions && _avatarModel != null && !_generatingVrm &&
                        GUILayout.Button("BlendShapeProxy Setup", GUILayout.Height(28)))
                    {
                        var file = new FileInfo(_loadedAvatarPath);
                        var saved = _config.generatedVrms?.Find(e => e != null && e.Matches(file));
                        _setup = new BlendShapeSetup(_avatarModel, _avatarFileName, saved?.expressions);
                        _setup.Resume();
                    }

                    _currentAvatarMeshSetting.ignoreSyncInitialValue = GUILayout.Toggle(_currentAvatarMeshSetting.ignoreSyncInitialValue, "Ignore sync at initial value");

                    GUILayout.Space(10);

                    DrawMeshRows(ref _scrollPosition, _avatarModel != null ? 140f : 280f, _currentAvatarMeshSetting.meshSettings);
                }
            }

            GUILayout.Space(10);
            _config.DisplayUIatStartup = GUILayout.Toggle(_config.DisplayUIatStartup, "Display UI at Startup");
        }
    }
}
