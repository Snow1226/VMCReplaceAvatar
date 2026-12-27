using System;
using System.IO;
using UnityEngine;
using VMC;
using VMCMod;
using VMCReplaceAvatar.Configuration;
using VMCReplaceAvatar.Expressions;
using VMCReplaceAvatar.Floor;
using VMCReplaceAvatar.Lighting;
using VMCReplaceAvatar.Menus;
using VMCReplaceAvatar.Motion;

namespace VMCReplaceAvatar
{
    [VMCPlugin(
    Name: "VMC Replace Avatar",
    Version: "0.8.0",
    Author: "snow",
    Description: "VRMを別のアバターモデルで置き換えるMod",
    AuthorURL: "https://twitter.com/snow_mil",
    PluginURL: "https://github.com/Snow1226/VMCReplaceAvatar")]
    public partial class ReplaceAvatar : MonoBehaviour
    {
        private Config _config;
        private HandExpressionMenu _handMenu;

        private VRMAvatarMeshSetting _currentAvatarMeshSetting;
        private GameObject _vrmModel = null;

        private BlendShapeSetup _setup;

        private GameObject _vrmArmature = null;
        private GameObject _vrmPose = null;
        private GameObject _vrmPoseRoot = null;

        private bool _restPose = false;

        private GameObject _avatarModel = null;
        private GameObject _rootObject = null;
        private string _avatarFileName;

        private LightManager _lightManager = null;
        private ScaleSync _lightScaleSync = null;

        private GameObject _scaleSyncTarget = null;

        private string _currentModelName = string.Empty;
        private const int AvatarLayer = 3;
        private const int UILayer = 5;

        private Transform _avatarArmature;

        private ScaleSync _rootSync = null;
        private PositionConstraintScaleSync _avatarRootConstraintScaleSync = null;

        private SelfScaling _selfScaling;

        private FloorOffset _floorOffset;

        public Logger ModLogger;

        private void Awake()
        {
            ModLogger = new Logger();

            LoadConfig();
            _handMenu = gameObject.AddComponent<HandExpressionMenu>();
            _handMenu.Bind(this, null, null, UILayer);
            var controller = FindObjectOfType<ControlWPFWindow>();
            if (controller != null && !string.IsNullOrEmpty(controller.lastLoadedConfigPath))
                OnConfigLoaded(controller.lastLoadedConfigPath);
            VMCEvents.OnLoadedConfigPathChanged += OnConfigLoaded;
            VMCEvents.OnModelLoaded += OnModelLoaded;
            VMCEvents.AfterApplyMotion += AfterApplyMotion;

            _selfScaling = new GameObject("AvatarSelfScaling").AddComponent<SelfScaling>();
            _selfScaling.config = _config;

            _floorObject = GameObject.CreatePrimitive(PrimitiveType.Plane);
            _floorObject.transform.position = Vector3.zero;
            _floorObject.transform.rotation = Quaternion.identity;
            _floorObject.transform.localScale = new Vector3(0.3f, 0.3f, 0.3f);
            _floorObject.SetActive(_floorDisplay);

            LoadBurstLibrary();

            _floorOffset = new GameObject("FloorOffset").AddComponent<FloorOffset>();
            _floorOffset.Config = _config;
            _address = _config.FloorOffsetSenderAddress;
            _port = _config.FloorOffsetPort.ToString();
            _lightPort = _config.LightReceivePort.ToString();

            _displayUI = _config.DisplayUIatStartup;

            _lightManager = new GameObject("LightManager").AddComponent<LightManager>();
            _lightManager.ParentClass = this;
            _lightManager.Config = _config;
            _lightManager.transform.localPosition = Vector3.zero;
            _lightManager.transform.localRotation = Quaternion.identity;
            _lightManager.transform.localScale = Vector3.one;

            _lightScaleSync = _lightManager.gameObject.AddComponent<ScaleSync>();
            _lightScaleSync.config = _config;
            _scaleSyncTarget = GameObject.Find("HandTrackerRoot");
            if (_scaleSyncTarget != null) _lightScaleSync.TargetTransform = _scaleSyncTarget.transform;
        }

        private void OnDestroy()
        {
            HideMirror();
            if (_handMenu != null) Destroy(_handMenu);
            if (_lightManager) Destroy(_lightManager.gameObject);
            if (_panelSkin) Destroy(_panelSkin);
            foreach (var texture in _uiTextures) Destroy(texture);
            _setup?.Suspend();
            VMCEvents.OnLoadedConfigPathChanged -= OnConfigLoaded;
            VMCEvents.OnModelLoaded -= OnModelLoaded;
            VMCEvents.AfterApplyMotion -= AfterApplyMotion;
            SaveConfig();
        }

        private void LoadBurstLibrary()
        {
            var burstLibraryPath = Path.Combine(Application.dataPath, "Plugins/x86_64/physics.burst.dll");
            ModLogger.Log($"Burst Library Path : {burstLibraryPath}");
            if (File.Exists(burstLibraryPath))
            {
                if (!Unity.Burst.BurstRuntime.LoadAdditionalLibrary(burstLibraryPath))
                    ModLogger.LogWarning("physics.burst.dll load failed.");
                else
                    ModLogger.LogWarning("physics.burst.dll loaded.");
            }
            else
                ModLogger.LogWarning("physics.burst.dll not found.");
        }

        private void LoadConfig()
        {
            _config = ConfigStore.Load();
            if (_config.avatarHistory.Count == 0)
            {
                if (_config.generatedVrms != null)
                    foreach (var entry in _config.generatedVrms) RememberAvatar(entry?.avatarPath);
                RememberAvatar(_config.LastSelectedAvatarPath);
            }
        }

        private void SaveConfig()
        {
            if (_config == null) return;
            if (_currentAvatarMeshSetting != null)
            {
                var avatarMeshSetting = _config.vrmAvatarMeshSettings.FindIndex(x => x != null && x.avatarName == _currentModelName);
                if (avatarMeshSetting >= 0)
                    _config.vrmAvatarMeshSettings[avatarMeshSetting] = _currentAvatarMeshSetting;
                else
                    _config.vrmAvatarMeshSettings.Add(_currentAvatarMeshSetting);
            }

            ConfigStore.Save(_config);

            // Keep the paused sync components alive while the editor owns the weights.
            if (_setup == null) SetBlendshapeSync();
        }

        private void LateUpdate()
        {
            if (RecoverInvalidTrackerScale()) return;
            if (_vrmModel != null && _scaleSyncTarget != null && ScaleSync.IsUsable(_scaleSyncTarget.transform.localScale))
            {
                // AfterApplyMotion also runs from VMC's event. Sample velocity only once per frame.
                if (_locomotionEnabled) UpdateLocomotion(_vrmModel.GetComponent<Animator>());
                AfterApplyMotion(_vrmModel);
            }
            if (_displayUI) _setup?.Preview();
            UpdateControllerMarkers(false);
            UpdateCalibrationMirror();
        }

        private void Update()
        {
            if (_config.ControllerGestures) _gestures.Update(_motionDescriptor);
            if (_menuSaveAt.HasValue && Time.unscaledTime >= _menuSaveAt.Value) FlushMenuSettings();
            AttachCalibrationCheck();
            RecoverInvalidTrackerScale();
            // FPSを計算
            _deltaTime += (Time.unscaledDeltaTime - _deltaTime) * 0.1f;
            if (_displayUI && Time.unscaledTime >= _nextFpsRefresh)
            {
                _nextFpsRefresh = Time.unscaledTime + 0.25f;
                _fpsText = string.Format("{0:0} FPS ({1:0.0} ms)", 1f / Mathf.Max(_deltaTime, 0.00001f), _deltaTime * 1000f);
            }

            if ((_setup == null || !_displayUI) && Input.GetKeyDown(KeyCode.S))
            {
                _config.avatarSelfScaling = !_config.avatarSelfScaling;
                SaveConfig();
            }
            if (Input.GetKeyDown(KeyCode.F11))
            {
                _debugPose = !_debugPose;
            }
            if (Input.GetKeyDown(KeyCode.Tab))
            {
                _displayUI = !_displayUI;
                if (_displayUI) _setup?.Resume();
                else _setup?.Suspend();
            }
        }
    }
}
