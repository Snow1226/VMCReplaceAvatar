using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Animations;
using VMC;
using VMCMod;
using UniVRM10;
using VMCReplaceAvatar.LightManager;

namespace VMCReplaceAvatar
{
    [VMCPlugin(
    Name: "VMC Replace Avatar",
    Version: "0.6.0",
    Author: "snow",
    Description: "VRMを別のアバターモデルで置き換えるMod",
    AuthorURL: "https://twitter.com/snow_mil",
    PluginURL: "https://github.com/Snow1226/VMCReplaceAvatar")]
    public class ReplaceAvatar : MonoBehaviour
    {
        private Config _config;
        private VRMAvatarMeshSetting _currentAvatarMeshSetting;
        private GameObject _vrmModel = null;
        private bool _startupConfigSeen;
        private string _startupVrmPath;
        private bool _generatingVrm;
        private string _pendingVrmPath;
        private string _pendingAvatarPath;
        private GameObject _preparedAvatar;
        private BlendShapeSetup _setup;
        private bool _ownsTrackingVrm;
        private bool _canEditExpressions;
        private string _loadedAvatarPath;
        private GameObject _vrmArmature = null;
        private GameObject _vrmPose = null;
        private GameObject _vrmPoseRoot = null;

        private bool _restPose = false;

        private GameObject _avatarModel = null;
        private GameObject _rootObject = null;
        private string _avatarFileName;

        private LightManager.LightManager _lightManager = null;
        private ScaleSync _lightScaleSync = null;

        private GameObject _scaleSyncTarget = null;

        private string _currentModelName = string.Empty;
        private const int AvatarLayer = 3;

        private Vector2 _scrollPosition = Vector2.zero;
        private Vector2 _skinnedMeshScrollPosition = Vector2.zero;
        private int _selectedSkinnedMeshToggle = -1;
        private Coroutine _floorAdjustment;
        private Transform _avatarArmature;
        private AvatarFloorOffset _floorSetting;

        private ScaleSync _rootSync = null;
        private PositionConstraintScaleSync _avatarRootConstraintScaleSync = null;

        private SelfScaling _selfScaling;
        private GameObject _floorObject;
        private bool _floorDispay = false;

        private Array _boneArray = Enum.GetValues(typeof(HumanBodyBones));

        private FloorOffset _floorOffset;
        private string _address;
        private string _port;
        private string _lightPort;

        private bool _displayUI;


        private bool _debugLoad = false;
        //private bool _loadedAvatarIsDebugMode = false;
        private bool _debugPose = false;

        
        private bool _replaceAvatarUIEnable = true;
        private bool _lightUIEnable = false;
        private bool _portUIEnable = false;

        private string _fpsText;
        private float _deltaTime = 0.0f;

        public Logger ModLogger;

        private void Awake()
        {
            ModLogger = new Logger();

            LoadConfig();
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
            _floorObject.SetActive(_floorDispay);

            LoadBurstLibrary();

            _floorOffset = new GameObject("FloorOffset").AddComponent<FloorOffset>();
            _floorOffset.Config = _config;
            _address = _config.FloorOffsetSenderAddress;
            _port = _config.FloorOffsetPort.ToString();
            _lightPort = _config.LightReceivePort.ToString();

            _displayUI = _config.DisplayUIatStartup;

            _lightManager = new GameObject("LightManager").AddComponent<LightManager.LightManager>();
            _lightManager.ParentClass = this;
            _lightManager.Config = _config;
            _lightManager.transform.localPosition = Vector3.zero;
            _lightManager.transform.localRotation = Quaternion.identity;
            _lightManager.transform.localScale = Vector3.one;

            _lightScaleSync = _lightManager.gameObject.AddComponent<ScaleSync>();
            _lightScaleSync.config = _config;
            _lightScaleSync.TargetTransform = GameObject.Find("HandTrackerRoot").transform;
        }

        private void OnDestroy()
        {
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
            string dllDirectory = Directory.GetParent(System.Reflection.Assembly.GetExecutingAssembly().Location).FullName;
            if (File.Exists(Path.Combine(dllDirectory, "VMCReplaceAvatar.json")))
                _config = JsonConvert.DeserializeObject<Config>(File.ReadAllText(Path.Combine(dllDirectory, "VMCReplaceAvatar.json")));
            else
            {
                _config = new Config();
                File.WriteAllText(Path.Combine(dllDirectory, "VMCReplaceAvatar.json"), JsonConvert.SerializeObject(_config, Formatting.Indented));
            }
            _config.vrmAvatarMeshSettings.RemoveAll(x => x == null);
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

            string dllDirectory = Directory.GetParent(System.Reflection.Assembly.GetExecutingAssembly().Location).FullName;
            File.WriteAllText(Path.Combine(dllDirectory, "VMCReplaceAvatar.json"), JsonConvert.SerializeObject(_config, Formatting.Indented));

            // Keep the paused sync components alive while the editor owns the weights.
            if (_setup == null) SetBlendshapeSync();
        }

        [OnSetting]
        public void OnSetting()
        {
            _displayUI = true;
            if (isActiveAndEnabled) _setup?.Resume();
        }

        private void SetBlendshapeSync()
        {
            if (_vrmModel == null || _avatarModel == null || _currentAvatarMeshSetting == null) return;

            _avatarModel.GetComponentsInChildren<BlendShapeSync>(true).ToList().ForEach(x => DestroyImmediate(x));
            Renderer[] newRenderers = _avatarModel.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (Renderer renderer in newRenderers)
            {
                if (_currentAvatarMeshSetting.meshSettings.Find(x => x.meshName == renderer.gameObject.name)?.isSync == true)
                {
                    BlendShapeSync sync = renderer.gameObject.AddComponent<BlendShapeSync>();
                    sync.ParentClass = this;
                    sync.meshSetting = _currentAvatarMeshSetting;
                    sync.sourceRenderer = _vrmModel.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(x => x.gameObject.name == renderer.gameObject.name);
                }
            }
        }

        private void AfterApplyMotion(GameObject currentModel)
        {
            Animator vrmAnimator = currentModel.GetComponent<Animator>();

            //中間ArmatureのPoseをVRMモデルのPoseに合わせる
            if (_vrmPose != null)
            {
                if (!_debugPose)
                {
                    //Root Constraint
                    _vrmPose.transform.localPosition = currentModel.transform.localPosition;
                    _vrmPose.transform.localRotation = currentModel.transform.localRotation;

                    Animator initialPoseAnimator = _vrmPose.GetComponent<Animator>();

                    //ArmatureConstraint
                    initialPoseAnimator.GetBoneTransform(HumanBodyBones.Hips).parent.gameObject.transform.localPosition = vrmAnimator.GetBoneTransform(HumanBodyBones.Hips).parent.gameObject.transform.localPosition;
                    initialPoseAnimator.GetBoneTransform(HumanBodyBones.Hips).parent.gameObject.transform.localRotation = vrmAnimator.GetBoneTransform(HumanBodyBones.Hips).parent.gameObject.transform.localRotation;

                    if (vrmAnimator != null && initialPoseAnimator != null)
                    {
                        foreach (var bone in _boneArray)
                        {
                            if ((HumanBodyBones)bone == HumanBodyBones.LastBone)
                                continue;

                            var vrmBone = vrmAnimator.GetBoneTransform((HumanBodyBones)bone);
                            var initialPoseBone = initialPoseAnimator.GetBoneTransform((HumanBodyBones)bone);

                            if (!_restPose)
                            {

                                if (vrmBone != null && initialPoseBone != null)
                                {
                                    initialPoseBone.localPosition = vrmBone.localPosition;
                                    initialPoseBone.localRotation = vrmBone.localRotation;
                                }
                            }
                            else
                            {
                                var initialTransform = initialPoseBone.gameObject.GetComponent<InitialTransform>();
                                initialPoseBone.localPosition = initialTransform.initialPosition;
                                initialPoseBone.localRotation = initialTransform.initialRotation;
                            }
                        }
                    }
                }
                else
                {
                    var poseAnimator = _vrmPose.GetComponent<Animator>();
                    // 一旦同期用VRMを初期ポーズに戻す
                    var rootInitial = _vrmPose.GetComponent<InitialTransform>();
                    if (rootInitial != null)
                    {
                        _vrmPose.transform.localPosition = rootInitial.initialPosition;
                        _vrmPose.transform.localRotation = rootInitial.initialRotation;
                    }
                    foreach (var bone in _boneArray)
                    {
                        if ((HumanBodyBones)bone == HumanBodyBones.LastBone)
                            continue;
                        var poseBone = poseAnimator.GetBoneTransform((HumanBodyBones)bone);
                        if (poseBone != null)
                        {
                            var initialTrans = poseBone.gameObject.GetComponent<InitialTransform>();
                            if (initialTrans != null)
                            {
                                poseBone.localPosition = initialTrans.initialPosition;
                                poseBone.localRotation = initialTrans.initialRotation;
                            }
                        }
                    }
                }
            }

            if(_avatarModel != null && _vrmPose != null)
            {
                Animator avatarAnimator = _avatarModel.GetComponent<Animator>();
                Animator poseAnimator = _vrmPose.GetComponent<Animator>();

                _avatarModel.transform.localPosition = _vrmPose.transform.localPosition;
                _avatarModel.transform.localRotation = _vrmPose.transform.localRotation;

                if (avatarAnimator != null && poseAnimator != null)
                {
                    foreach (var bone in _boneArray)
                    {
                        if ((HumanBodyBones)bone == HumanBodyBones.LastBone)
                            continue;

                        var avatarBone = avatarAnimator.GetBoneTransform((HumanBodyBones)bone);
                        var poseBone = poseAnimator.GetBoneTransform((HumanBodyBones)bone);

                        if (avatarBone != null && poseBone != null)
                        {
                            var boneConstraint = avatarBone.gameObject.GetComponent<BoneConstraint>();
                            if (boneConstraint != null)
                            {
                                var worldDelta = boneConstraint.sourceTransform.transform.rotation * Quaternion.Inverse(boneConstraint.sourceTransform.initialRotation);
                                avatarBone.rotation = worldDelta * boneConstraint.worldRotationAtRest;
                            }
                        }
                    }

                }
            }
        }

        private void LateUpdate()
        {
            if(_vrmModel != null && _scaleSyncTarget != null)
                if(_scaleSyncTarget.transform.localScale != Vector3.zero)
                    AfterApplyMotion(_vrmModel);
            if (_displayUI) _setup?.Preview();
        }

        private void OnConfigLoaded(string configPath)
        {
            // VMC starts importing asynchronously, then reports the configuration path.
            // A later settings switch must not arm automatic restoration again.
            _startupVrmPath = _startupConfigSeen ? null : VMC.Settings.Current?.VRMPath;
            _startupConfigSeen = true;
        }

        private void OnModelLoaded(GameObject currentModel)
        {
            _setup?.Suspend();
            _setup = null;
            _loadedAvatarPath = null;
            _canEditExpressions = false;
            _ownsTrackingVrm = false;
            string loadedPath = VMC.Settings.Current.VRMPath;
            bool restoreAvatar = !string.IsNullOrEmpty(_startupVrmPath) &&
                string.Equals(loadedPath, _startupVrmPath, StringComparison.OrdinalIgnoreCase);
            _startupConfigSeen = true;
            _startupVrmPath = null;
            bool generatedNow = _preparedAvatar != null && !string.IsNullOrEmpty(_pendingVrmPath) &&
                string.Equals(loadedPath, _pendingVrmPath, StringComparison.OrdinalIgnoreCase);

            CancelAdjustment();
            if (_rootObject != null) Destroy(_rootObject);
            else if (_avatarModel != null) Destroy(_avatarModel);
            _rootObject = null;
            _avatarModel = null;
            _footwearNames = Array.Empty<string>();
            _avatarArmature = null;
            _floorSetting = null;

            if(_vrmPose != null)
                Destroy(_vrmPose);

            if(_vrmPoseRoot != null)
                Destroy(_vrmPoseRoot);

            if (_scaleSyncTarget == null)
                _scaleSyncTarget = GameObject.Find("HandTrackerRoot");

            _vrmModel = currentModel;
            var vrmInstance = currentModel.GetComponent<Vrm10Instance>();
            _currentModelName = vrmInstance.Vrm.Meta.Name;

            //VRM初期ポーズを複製
            Animator vrmAnimator = _vrmModel.GetComponent<Animator>();
            _vrmArmature = vrmAnimator.GetBoneTransform(HumanBodyBones.Hips).parent.gameObject;

            _vrmPoseRoot = new GameObject("VRM Pose Root");
            _vrmPoseRoot.transform.position = Vector3.zero;
            _vrmPoseRoot.transform.rotation = Quaternion.identity;  

            _vrmPose = InstantiateArmature(currentModel, "VRM Initial Pose");
            _vrmPose.transform.SetParent(_vrmPoseRoot.transform);
            _vrmPose.transform.localPosition = Vector3.zero;
            _vrmPose.transform.localRotation = Quaternion.identity;

            Animator initialPoseAnimator = _vrmPose.GetComponent<Animator>();
            Array boneArray = Enum.GetValues(typeof(HumanBodyBones));

            //InitialTransform
            var rootConstraint = _vrmPose.AddComponent<InitialTransform>();
            if(rootConstraint != null)
            {
                rootConstraint.initialPosition = _vrmPose.transform.localPosition;
                rootConstraint.initialRotation = _vrmPose.transform.localRotation;
            }
            foreach (var bone in boneArray)
            {
                if ((HumanBodyBones)bone == HumanBodyBones.LastBone)
                    continue;

                var initialBone = initialPoseAnimator.GetBoneTransform((HumanBodyBones)bone);

                if (initialBone != null)
                {
                    var constraint = initialBone.gameObject.AddComponent<InitialTransform>();
                    constraint.initialPosition = initialBone.localPosition;
                    constraint.initialRotation = initialBone.localRotation;
                }
            }

            var avatarMeshSetting = _config.vrmAvatarMeshSettings.Find(x => x != null && x.avatarName == _currentModelName);
            _currentAvatarMeshSetting = avatarMeshSetting ?? new VRMAvatarMeshSetting { avatarName = _currentModelName };
            bool trackingVrm = generatedNow || (!string.IsNullOrEmpty(loadedPath) &&
                string.Equals(Path.GetDirectoryName(loadedPath), TrackingVrm.DirectoryPath, StringComparison.OrdinalIgnoreCase));
            _ownsTrackingVrm = generatedNow || (restoreAvatar && trackingVrm);
            if (trackingVrm)
            {
                // Keep the weight-only triangles hidden even without a display avatar.
                foreach (var renderer in currentModel.GetComponentsInChildren<Renderer>(true))
                    renderer.enabled = false;
                // Rebuild the UI from the actual imported meshes, removing obsolete markers.
                var previous = _currentAvatarMeshSetting.meshSettings;
                _currentAvatarMeshSetting.meshSettings = currentModel.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(r => r.sharedMesh != null && r.sharedMesh.blendShapeCount > 0)
                    .Select(r => r.name).Distinct()
                    .Select(name => new MeshSetting
                    {
                        meshName = name,
                        isSync = generatedNow || (previous.Find(x => x.meshName == name)?.isSync ?? true)
                    }).ToList();
                _scrollPosition = Vector2.zero;
                SaveConfig();
            }
            else if (avatarMeshSetting == null)
            {
                foreach (var renderer in currentModel.GetComponentsInChildren<Renderer>(true))
                {
                    MeshSetting meshSetting = new MeshSetting()
                    {
                        meshName = renderer.gameObject.name,
                        isSync = false
                    };
                    _currentAvatarMeshSetting.meshSettings.Add(meshSetting);
                }
                SaveConfig();
            }

            if (generatedNow)
            {
                var prepared = _preparedAvatar;
                _preparedAvatar = null;
                try
                {
                    LoadAvatar(_pendingAvatarPath, prepared);
                }
                catch (Exception ex)
                {
                    ModLogger.LogError($"Failed to apply avatar to generated VRM: {ex}");
                }
                finally
                {
                    if (_avatarModel != prepared) Destroy(prepared);
                }
            }
            else if (restoreAvatar && File.Exists(_config.LastSelectedAvatarPath))
            {
                LoadAvatar(_config.LastSelectedAvatarPath);
            }
        }

        private GameObject InstantiateArmature(GameObject armatureObject,string objectName)
        {
            var retObj = Instantiate(armatureObject, armatureObject.transform.position, armatureObject.transform.rotation);
            retObj.name = objectName;

            Renderer[] renderers = retObj.GetComponentsInChildren<Renderer>(true);
            foreach (var renderer in renderers)
            {
                if(renderer != null)
                    renderer.enabled = false;
            }

            if (!_debugLoad)
            {
                var comps = retObj.GetComponentsInChildren<Behaviour>(true);
                var exclusionList = new string[] { "Animator","Constraint", "Humanoid" };
                foreach (var comp in comps)
                {
                    try
                    {
                        if (comp != null)
                        {
                            var typeName = comp.GetType().Name;
                            var isExcluded = exclusionList.Any(d => typeName.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0);
                            if (!isExcluded)
                                GameObject.Destroy(comp);
                        }
                    }
                    catch (Exception ex)
                    {
                        ModLogger.LogError($"Component Destroy Error : {comp.gameObject.name} - {comp.GetType().Name} / {ex.Message}");
                    }
                }
            }
            return retObj;
        }


        private void Update()
        {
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
            /*
            if (Input.GetKeyDown(KeyCode.F12))
            {
                Renderer[] vrmRenderers = _vrmModel.GetComponentsInChildren<Renderer>(true);
                foreach (var renderer in vrmRenderers)
                {
                    renderer.enabled = !renderer.enabled;
                }
                Renderer[] vrmPoseRenderers = _vrmPose.GetComponentsInChildren<Renderer>(true);
                foreach (var renderer in vrmPoseRenderers)
                {
                    renderer.enabled = !renderer.enabled;
                }
            }
            */
            if(Input.GetKeyDown(KeyCode.F11))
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

        private static GameObject LoadAvatarPrefab(string path)
        {
            var bundle = AssetBundle.LoadFromFile(path);
            if (bundle == null) throw new InvalidDataException($"Cannot open avatar bundle: {path}");
            try
            {
                var names = bundle.GetAllAssetNames();
                var name = names.FirstOrDefault(n => n.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    ?? names.FirstOrDefault();
                var prefab = name == null ? null : bundle.LoadAsset<GameObject>(name);
                if (prefab == null) throw new InvalidDataException($"No avatar prefab in {path}");
                return prefab;
            }
            finally
            {
                bundle.Unload(false);
            }
        }

        private string GetOrCreateTrackingVrm(GameObject avatar, string path, List<AvatarExpressionBinding> edits)
        {
            var source = new FileInfo(path);
            if (_config.generatedVrms == null) _config.generatedVrms = new List<GeneratedVrmEntry>();
            var entries = _config.generatedVrms;
            var entry = entries.Find(x => x != null && x.Matches(source));
            var cached = edits == null ? TrackingVrm.FindCached(entry?.vrmFileName) : null;
            if (cached != null)
            {
                ModLogger.Log($"Reusing tracking VRM: {source.Name} -> {entry.vrmFileName}");
                return cached;
            }

            var setup = edits ?? entry?.expressions;
            var generated = TrackingVrm.Export(avatar, source.FullName, ModLogger, setup);
            entries.RemoveAll(x => x == null || string.Equals(x.avatarPath, source.FullName, StringComparison.OrdinalIgnoreCase));
            entries.Add(new GeneratedVrmEntry
            {
                formatVersion = GeneratedVrmEntry.CurrentFormat,
                expressions = setup,
                avatarPath = source.FullName,
                avatarSize = source.Length,
                avatarLastWriteUtcTicks = source.LastWriteTimeUtc.Ticks,
                vrmFileName = Path.GetFileName(generated)
            });
            SaveConfig();
            ModLogger.Log($"Generated tracking VRM: {source.Name} -> {generated}");
            return generated;
        }

        private void ChangeAvatar()
        {
            if (_generatingVrm) return;
            var path = WindowsDialogs.OpenFileDialog("Select Avatar", ".avatar");
            if (string.IsNullOrEmpty(path)) return;
            if (_vrmModel != null)
            {
                LoadAvatar(path);
                return;
            }
            ImportTrackingVrm(path, null);
        }

        private async void ImportTrackingVrm(string path, List<AvatarExpressionBinding> edits)
        {
            if (_generatingVrm) return;
            var previousModel = _vrmModel;
            var controller = FindObjectOfType<ControlWPFWindow>();
            if (controller == null || controller.server == null)
            {
                if (_setup != null) _setup.Error = "VMC control panel unavailable.";
                ModLogger.LogError("The VMC control panel connection is unavailable.");
                return;
            }

            _generatingVrm = true;
            string previousPath = VMC.Settings.Current.VRMPath;
            bool sentPath = false;
            try
            {
                _preparedAvatar = Instantiate(LoadAvatarPrefab(path), Vector3.zero, Quaternion.identity);
                _pendingAvatarPath = path;
                _pendingVrmPath = GetOrCreateTrackingVrm(_preparedAvatar, path, edits);
                _preparedAvatar.SetActive(false);

                // Mirror VMC's ApplySettings. ImportVRM dispatches OnModelLoaded,
                // which consumes the prepared instance instead of the previous avatar.
                await controller.server.SendCommandAsync(new UnityMemoryMappedFile.PipeCommands.LoadVRMPath { Path = _pendingVrmPath });
                sentPath = true;
                if (this == null || _vrmModel != previousModel) return;
                await controller.ImportVRM(_pendingVrmPath);
                if (this == null) return;
                if (_vrmModel == null || _preparedAvatar != null || _avatarModel == null ||
                    !string.Equals(VMC.Settings.Current.VRMPath, _pendingVrmPath, StringComparison.OrdinalIgnoreCase))
                {
                    if (_setup != null) _setup.Error = "Import failed. See the mod log.";
                    ModLogger.LogError("Generated VRM was not applied to the selected avatar.");
                    return;
                }
                var notify = controller.VRMmetaLoadedAction;
                if (notify != null)
                {
                    var loaded = _vrmModel;
                    var meta = await controller.LoadVRMMetaAsync(_pendingVrmPath);
                    if (this != null && loaded != null && loaded == _vrmModel) notify(meta);
                }
                ModLogger.Log("Generated VRM import completed.");
            }
            catch (Exception ex)
            {
                if (_setup != null) _setup.Error = "Could not apply setup. See the mod log.";
                ModLogger.LogError($"Avatar to VRM conversion or import failed: {ex}");
            }
            finally
            {
                if (_preparedAvatar != null) Destroy(_preparedAvatar);
                if (sentPath && _vrmModel == previousModel && controller != null)
                {
                    try
                    {
                        if (VMC.Settings.Current.VRMPath == _pendingVrmPath)
                            VMC.Settings.Current.VRMPath = previousPath;
                        await controller.server.SendCommandAsync(new UnityMemoryMappedFile.PipeCommands.LoadVRMPath { Path = VMC.Settings.Current.VRMPath });
                    }
                    catch (Exception ex)
                    {
                        ModLogger.LogError($"Failed to restore VMC VRM path: {ex}");
                    }
                }
                _preparedAvatar = null;
                _pendingVrmPath = null;
                _pendingAvatarPath = null;
                _generatingVrm = false;
            }
        }

        private void LoadAvatar(string avatarPath, GameObject prepared = null)
        {
            if (!string.IsNullOrEmpty(avatarPath))
            {
                _config.LastSelectedAvatarPath = avatarPath;
                SaveConfig();

                if (_vrmModel == null || _vrmPose == null) return;

                _avatarFileName = Path.GetFileNameWithoutExtension(avatarPath);

                if (_scaleSyncTarget == null)
                    _scaleSyncTarget = GameObject.Find("HandTrackerRoot");

                if (_rootObject != null)
                    Destroy(_rootObject);

                _rootObject = new GameObject("LoadAvatarRoot");
                _rootObject.transform.position = Vector3.zero;
                _rootObject.transform.rotation = Quaternion.identity;
                _rootObject.transform.localScale = Vector3.one;
                _rootSync = _rootObject.AddComponent<ScaleSync>();
                _rootSync.config = _config;
                _rootSync.TargetTransform = GameObject.Find("HandTrackerRoot").transform;

                GameObject avatar = prepared != null ? prepared : LoadAvatarPrefab(avatarPath);
                if (avatar != null && _vrmPose != null && _vrmModel != null)
                {
                    if (_avatarModel != null)
                        Destroy(_avatarModel);

                    // 初期ポーズルートを初期値に戻す
                    var root = _vrmPose.GetComponent<InitialTransform>();
                    if (root != null)
                    {
                        _vrmPose.transform.localPosition = root.initialPosition;
                        _vrmPose.transform.localRotation = root.initialRotation;
                    }
                    _avatarModel = prepared != null ? prepared :
                        Instantiate(avatar, _vrmPose.transform.localPosition, _vrmPose.transform.localRotation);
                    _loadedAvatarPath = avatarPath;
                    var sourceFile = new FileInfo(avatarPath);
                    _canEditExpressions = _ownsTrackingVrm && sourceFile.Exists &&
                        _config.generatedVrms?.Exists(entry => entry != null && entry.Matches(sourceFile) &&
                            string.Equals(entry.vrmFileName, Path.GetFileName(VMC.Settings.Current.VRMPath),
                                StringComparison.OrdinalIgnoreCase)) == true;
                    if (prepared != null) _avatarModel.SetActive(true);
                    _avatarModel.transform.localScale = _vrmPose.transform.localScale;

                    _avatarModel.transform.SetParent(_rootObject.transform);

                    _avatarRootConstraintScaleSync = _avatarModel.AddComponent<PositionConstraintScaleSync>();
                    _avatarRootConstraintScaleSync.TargetConstraintObject = _vrmPose;
                    _avatarRootConstraintScaleSync.TargetScaleReferenceObject = _scaleSyncTarget;
                    _avatarRootConstraintScaleSync.config = _config;
                    _avatarRootConstraintScaleSync.IsLocal = true;

                    var armature = _avatarModel.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips).parent.gameObject.AddComponent<PositionConstraintScaleSync>();
                    if (armature == null)
                    {
                        ModLogger.LogError("Failed to get Armature in LoadAvatar.");
                        Destroy(_avatarModel);
                        return;
                    }

                    // Armatureの子に床コライダー等がいた場合、PositionConstraintScaleSyncで回転される前に回転させておく
                    var avatarHips = _avatarModel.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips);
                    if (avatarHips != null)
                    {
                        foreach (Transform child in armature.transform)
                        {
                            if (child != null && child != avatarHips)
                            {
                                child.localRotation = armature.transform.localRotation;
                            }
                        }
                    }
                    armature.TargetConstraintObject = _vrmModel.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips).parent.gameObject;
                    armature.TargetScaleReferenceObject = _scaleSyncTarget;
                    armature.IsLocal = true;



                    // レイヤー移動
                    Transform[] transforms = _avatarModel.GetComponentsInChildren<Transform>(true);
                    foreach (var t in transforms)
                    {
                        if(t != null)
                            t.gameObject.layer = AvatarLayer;
                    }

                    // BlendShapeSync追加
                    Renderer[] newRenderers = _avatarModel.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    _footwearNames = Array.ConvertAll(newRenderers, renderer => renderer.name);
                    _skinnedMeshScrollPosition = Vector2.zero;
                    foreach (var renderer in newRenderers)
                    {
                        if (renderer != null)
                            renderer.gameObject.AddComponent<InitialShapes>();
                        else
                            ModLogger.LogError($"Renderer is not SkinnedMeshRenderer : {renderer.gameObject.name}");

                    }
                    SetBlendshapeSync();

                    _avatarArmature = armature.transform;
                    InitializeFloor();
                    //VRM Mesh非表示
                    Renderer[] vrmRenderers = _vrmModel.GetComponentsInChildren<Renderer>(true);
                    foreach (var renderer in vrmRenderers)
                    {
                        renderer.enabled = false;
                    }
                    Animator avatarAnimator = _avatarModel.GetComponent<Animator>();
                    Animator poseAnimator = _vrmPose.GetComponent<Animator>();

                    _restPose = true;

                    if (avatarAnimator != null && poseAnimator != null)
                    {
                        // 一旦同期用VRMを初期ポーズに戻す
                        var rootInitial = _vrmPose.GetComponent<InitialTransform>();
                        if (rootInitial != null)
                        {
                            _vrmPose.transform.localPosition = rootInitial.initialPosition;
                            _vrmPose.transform.localRotation = rootInitial.initialRotation;
                        }
                        foreach (var bone in _boneArray)
                        {
                            if ((HumanBodyBones)bone == HumanBodyBones.LastBone)
                                continue;
                            var poseBone = poseAnimator.GetBoneTransform((HumanBodyBones)bone);
                            if (poseBone != null)
                            {
                                var initialTrans = poseBone.gameObject.GetComponent<InitialTransform>();
                                if (initialTrans != null)
                                {
                                    poseBone.localPosition = initialTrans.initialPosition;
                                    poseBone.localRotation = initialTrans.initialRotation;
                                }
                            }
                        }

                        foreach (var bone in _boneArray)
                        {
                            if ((HumanBodyBones)bone == HumanBodyBones.LastBone)
                                continue;

                            var poseBone = poseAnimator.GetBoneTransform((HumanBodyBones)bone);
                            var avatarBone = avatarAnimator.GetBoneTransform((HumanBodyBones)bone);

                            if (poseBone != null && avatarBone != null)
                            {
                                try
                                {
                                    var initialTrans = poseBone.gameObject.GetComponent<InitialTransform>();
                                    if (initialTrans != null)
                                    {
                                        poseBone.localPosition = initialTrans.initialPosition;
                                        poseBone.localRotation = initialTrans.initialRotation;

                                        var rot = avatarBone.gameObject.AddComponent<RotationConstraint>();
                                        rot.weight = 1;
                                        rot.AddSource(new UnityEngine.Animations.ConstraintSource() { sourceTransform = poseBone, weight = 1 });

                                        rot.rotationAtRest = avatarBone.localEulerAngles;
                                        rot.rotationOffset = (Quaternion.Inverse(poseBone.rotation) * avatarBone.rotation).eulerAngles;
                                        rot.locked = true;
                                        rot.constraintActive = true;
                                        rot.enabled = true;

                                        //_loadedAvatarIsDebugMode = true;
                                    }

                                    if ((HumanBodyBones)bone == HumanBodyBones.Hips)
                                    {
                                        //Hips高さ合わせ -> 不要
                                        //avatarBone.localPosition = new Vector3(avatarBone.localPosition.x, poseBone.localPosition.y, avatarBone.localPosition.z);

                                        var pos = avatarBone.gameObject.AddComponent<PositionConstraintScaleSync>();
                                        pos.TargetConstraintObject = poseBone.gameObject;
                                        pos.TargetScaleReferenceObject = _scaleSyncTarget;
                                    }
                                }
                                catch (Exception ex)
                                {
                                    ModLogger.LogError($"Bone Constraint Error : {bone} / {ex.Message}");
                                }
                            }
                        }
                    }
                    _restPose = false;
                }
            }

        }

        private void InitializeFloor()
        {
            CancelAdjustment();
            _skinnedMeshScrollPosition = Vector2.zero;
            _selectedSkinnedMeshToggle = -1;
            if (_config.avatarFloorOffsets == null)
                _config.avatarFloorOffsets = new List<AvatarFloorOffset>();

            _floorSetting = _config.avatarFloorOffsets.Find(x => x != null && x.avatarName == _avatarFileName);
            if (_floorSetting != null && _floorSetting.offset >= -0.5f && _floorSetting.offset <= 0.5f)
            {
                var meshes = _avatarModel.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                int i = _floorSetting.footwearIndex;
                _selectedSkinnedMeshToggle = i >= 0 && i < meshes.Length && meshes[i].name == _floorSetting.footwear
                    ? i : Array.FindIndex(meshes, m => m.name == _floorSetting.footwear);
                SetArmatureY(_floorSetting.offset);
                return;
            }

            SetArmatureY(0f);
            StartAdjustment(-1);
        }

        private void CancelAdjustment()
        {
            if (_floorAdjustment != null)
                StopCoroutine(_floorAdjustment);
            _floorAdjustment = null;
        }

        private void StartAdjustment(int selection)
        {
            CancelAdjustment();
            _floorAdjustment = StartCoroutine(AdjustFloor(selection));
        }

        private void SetArmatureY(float y)
        {
            var position = _vrmArmature.transform.localPosition;
            position.y = y;
            _vrmArmature.transform.localPosition = position;
        }

        private void SaveFloor(SkinnedMeshRenderer mesh = null, int index = -1)
        {
            if (_floorSetting == null)
            {
                _floorSetting = new AvatarFloorOffset { avatarName = _avatarFileName };
                _config.avatarFloorOffsets.Add(_floorSetting);
            }
            _floorSetting.offset = _vrmArmature.transform.localPosition.y;
            if (mesh != null)
            {
                _floorSetting.footwear = mesh.name;
                _floorSetting.footwearIndex = index;
                _selectedSkinnedMeshToggle = index;
            }
        }

        private System.Collections.IEnumerator AdjustFloor(int selection)
        {
            // Allow position sync, animation constraints and skinning to settle.
            for (int frame = 0; frame < 3; frame++)
                yield return null;
            yield return new WaitForEndOfFrame();
            if (_avatarModel == null || _avatarArmature == null || _vrmArmature == null)
                yield break;

            var meshes = _avatarModel.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (!GetFloorHeight(meshes, selection, out float height, out int index))
                yield break;

            // PositionConstraintScaleSync copies the local Armature position.
            float scale = _avatarArmature.parent.TransformVector(Vector3.up).y;
            if (Mathf.Abs(scale) < 0.00001f)
                yield break;

            float target = _avatarArmature.localPosition.y - height / scale;
            SetArmatureY(Mathf.Clamp(target, -0.5f, 0.5f));
            SaveFloor(meshes[index], index);
            ModLogger.Log($"Adjust {_avatarFileName} / {meshes[index].name} Y={height:F6} Armature={_floorSetting.offset:F6}");
            _floorAdjustment = null;
        }

        private bool GetFloorHeight(SkinnedMeshRenderer[] meshes, int selection, out float height, out int index)
        {
            height = float.PositiveInfinity;
            index = -1;
            var baked = new Mesh();
            try
            {
                for (int i = 0; i < meshes.Length; i++)
                {
                    var renderer = meshes[i];
                    if (renderer == null || renderer.sharedMesh == null ||
                        (selection >= 0 ? i != selection : !renderer.enabled || !renderer.gameObject.activeInHierarchy))
                        continue;

                    try
                    {
                        float y = MeasureBottom(renderer, baked);
                        if (y >= height)
                            continue;

                        // Some accessories have vertices outside the Armature hierarchy.
                        // Only accept a bottom that actually moves with the Armature.
                        var original = _avatarArmature.position;
                        try
                        {
                            _avatarArmature.position = original + Vector3.up * 0.01f;
                            float movement = MeasureBottom(renderer, baked) - y;
                            if (Mathf.Abs(movement - 0.01f) > 0.0001f)
                                continue;
                        }
                        finally
                        {
                            _avatarArmature.position = original;
                        }
                        height = y;
                        index = i;
                    }
                    catch (Exception ex)
                    {
                        ModLogger.LogWarning($"GetFloorHeight {renderer.name} : {ex.Message}");
                    }
                }
            }
            finally
            {
                Destroy(baked);
            }
            if (index < 0)
                ModLogger.LogWarning("GetFloorHeight : No valid vertices");
            return index >= 0;
        }
        private static float MeasureBottom(SkinnedMeshRenderer renderer, Mesh baked)
        {
            // BakeMesh also works when Read/Write is disabled on the source.
            baked.Clear();
            renderer.BakeMesh(baked);
            var matrix = renderer.transform.localToWorldMatrix;
            float bottom = float.PositiveInfinity;
            foreach (var vertex in baked.vertices)
            {
                float y = matrix.MultiplyPoint3x4(vertex).y;
                if (y < bottom && !float.IsInfinity(y))
                    bottom = y;
            }
            return bottom;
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
        private readonly Rect[] _panelRects = new Rect[3];
        private int _panelCount;
        private Rect _panelViewport, _toolbarRect, _scrollbarRect;
        private Vector2 _guiOrigin;
        private bool _mouseCaptured;
        private Coroutine _mouseGuard;

        private void OnEnable()
        {
            _mouseGuard = StartCoroutine(GuardMouseInput());
            if (_displayUI) _setup?.Resume();
        }

        private void OnDisable()
        {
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
            if (_toolbarRect.Contains(point) || (Screen.width > 600 && StatusRect.Contains(point))) return true;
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
            int count = (_portUIEnable ? 1 : 0) + (_lightUIEnable ? 1 : 0) + (_replaceAvatarUIEnable ? 1 : 0);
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

            float bar = Mathf.Min(Screen.width - 16, 410);
            if (Screen.width > 600)
                GUI.Box(StatusRect, _fpsText);
            _toolbarRect = new Rect(Screen.width - bar - 8, Screen.height - 58, bar, 50);
            GUILayout.BeginArea(_toolbarRect, GUI.skin.box);
            using (new GUILayout.HorizontalScope())
            {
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
            var floor = GUILayout.Toggle(_floorDispay, "Display Dummy Floor");
            if (floor != _floorDispay)
            {
                _floorDispay = floor;
                _floorObject.SetActive(_floorDispay);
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
