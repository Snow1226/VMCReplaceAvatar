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
    Version: "0.4.4",
    Author: "snow",
    Description: "VRMを別のアバターモデルで置き換えるMod",
    AuthorURL: "https://twitter.com/snow_mil",
    PluginURL: "https://github.com/Snow1226/VMCReplaceAvatar")]
    public class ReplaceAvatar : MonoBehaviour
    {
        private Config _config;
        private VRMAvatarMeshSetting _currentAvatarMeshSetting;
        private GameObject _vrmModel = null;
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
        private int _port;
        private int _lightPort;

        private bool _displayUI;

        //private bool _disableVMCMouseMove = false;

        private bool _debugLoad = false;
        //private bool _loadedAvatarIsDebugMode = false;
        private bool _debugPose = false;

        private Color _buttonToggleColor = new Color(0.2f, 0.2f, 0.4f);
        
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
            _port = _config.FloorOffsetPort;
            _lightPort = _config.LightReceivePort;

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
            if (_currentAvatarMeshSetting == null) return;
            var avatarMeshSetting = _config.vrmAvatarMeshSettings.FindIndex(x => x != null && x.avatarName == _currentModelName);
            if (avatarMeshSetting >= 0)
                _config.vrmAvatarMeshSettings[avatarMeshSetting] = _currentAvatarMeshSetting;
            else
                _config.vrmAvatarMeshSettings.Add(_currentAvatarMeshSetting);

            string dllDirectory = Directory.GetParent(System.Reflection.Assembly.GetExecutingAssembly().Location).FullName;
            File.WriteAllText(Path.Combine(dllDirectory, "VMCReplaceAvatar.json"), JsonConvert.SerializeObject(_config, Formatting.Indented));

            //BlendShape Sync
            SetBlendshapeSync();
        }

        [OnSetting]
        public void OnSetting()
        {
            _displayUI = true;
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
        }

        private void OnModelLoaded(GameObject currentModel)
        {
            if (_avatarModel != null)
                Destroy(_avatarModel);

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
            if (avatarMeshSetting != null)
                _currentAvatarMeshSetting = avatarMeshSetting;
            else
            {
                _currentAvatarMeshSetting = new VRMAvatarMeshSetting() { avatarName = _currentModelName };
                Renderer[] renderers = currentModel.GetComponentsInChildren<Renderer>(true);
                foreach (var renderer in renderers)
                {
                    MeshSetting meshSetting = new MeshSetting()
                    {
                        meshName = renderer.gameObject.name,
                        isSync = false
                    };
                    _currentAvatarMeshSetting.meshSettings.Add(meshSetting);
                }
                _config.vrmAvatarMeshSettings.Add(_currentAvatarMeshSetting);
                SaveConfig();
            }

            if (!string.IsNullOrEmpty(_config.LastSelectedAvatarPath) && File.Exists(_config.LastSelectedAvatarPath))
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
            float msec = _deltaTime * 1000.0f;
            float fps = 1.0f / _deltaTime;
            _fpsText = string.Format("{0:0.} FPS ({1:0.0} ms)", fps, msec);

            if (Input.GetKeyDown(KeyCode.S))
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
            }
        }

        private void LoadAvatar(string avatarPath = "")
        {
            if (string.IsNullOrEmpty(avatarPath))
            {
                avatarPath = WindowsDialogs.OpenFileDialog("Select Avatar", ".avatar");
            }

            if (avatarPath != null)
            {
                _config.LastSelectedAvatarPath = avatarPath;
                SaveConfig();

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

                string dllDirectory = Directory.GetParent(System.Reflection.Assembly.GetExecutingAssembly().Location).FullName;

                AssetBundle asset = AssetBundle.LoadFromFile(avatarPath);
                asset.GetAllAssetNames().ToList().ForEach(x => ModLogger.Log(x));

                GameObject avatar = asset.LoadAsset<GameObject>(asset.GetAllAssetNames()[0]);
                asset.Unload(false);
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
                    _avatarModel = Instantiate(avatar, _vrmPose.transform.localPosition, _vrmPose.transform.localRotation);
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
                    foreach (var renderer in newRenderers)
                    {
                        if (renderer != null)
                            renderer.gameObject.AddComponent<InitialShapes>();
                        else
                            ModLogger.LogError($"Renderer is not SkinnedMeshRenderer : {renderer.gameObject.name}");

                        if (_currentAvatarMeshSetting.meshSettings.Find(x => x.meshName == renderer.gameObject.name)?.isSync == true)
                            SetBlendshapeSync();
                    }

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

        private void OnGUI()
        {
            if (_vrmModel != null && _vrmArmature != null && _displayUI)
            {
                GUILayout.BeginArea(new Rect(0, 0, Screen.width, Screen.height));
                using (new GUILayout.VerticalScope())
                {
                    using (new GUILayout.HorizontalScope())
                    {
                        GUILayout.FlexibleSpace();

                        if (_portUIEnable)
                        {
                            using (new GUILayout.VerticalScope(GUI.skin.box, GUILayout.Width(240), GUILayout.Height(160)))
                            {
                                using (new GUILayout.VerticalScope())
                                {
                                    GUILayout.Label("Floor Offset Sender");
                                    using (new GUILayout.HorizontalScope())
                                    {
                                        GUILayout.Label("Address");
                                        GUILayout.Label("Port");
                                        GUILayout.Label(" ");
                                    }
                                    using (new GUILayout.HorizontalScope())
                                    {
                                        _address = GUILayout.TextField(_address);
                                        _port = int.Parse(GUILayout.TextField(_port.ToString()));
                                        if (GUILayout.Button("Apply"))
                                        {
                                            if (_address != _config.FloorOffsetSenderAddress || _port != _config.FloorOffsetPort)
                                            {
                                                _floorOffset.RemoveTask(_config.FloorOffsetPort);

                                                _config.FloorOffsetSenderAddress = _address;
                                                _config.FloorOffsetPort = _port;

                                                _floorOffset.AddSendTask();

                                            }
                                        }
                                    }
                                }
                                GUILayout.Space(10);

                                GUILayout.Label("Light Receiver Port");
                                using (new GUILayout.HorizontalScope())
                                {
                                    _lightPort = int.Parse(GUILayout.TextField(_lightPort.ToString()));
                                    if (GUILayout.Button("Apply"))
                                    {
                                        if (_lightPort != _config.LightReceivePort)
                                        {
                                            _lightManager.OscServerFinalized();

                                            _config.LightReceivePort = _lightPort;

                                            _lightManager.Initialize();
                                        }
                                    }
                                }
                            }
                        }

                        if (_lightUIEnable)
                        {
                            using (new GUILayout.VerticalScope(GUI.skin.box, GUILayout.Width(240), GUILayout.Height(200)))
                            {
                                _config.EnableSaberLight = GUILayout.Toggle(_config.EnableSaberLight, "Use SaberLight");

                                GUILayout.Space(10);

                                GUILayout.Label($"SaberLight Range : {_config.SaberLightRange.ToString("0.##")}");

                                float lightRange = _config.SaberLightRange;

                                using (new GUILayout.HorizontalScope())
                                {
                                    if (GUILayout.Button("<<"))
                                        lightRange = lightRange - 0.1f;
                                    if (GUILayout.Button("<"))
                                        lightRange = lightRange - 0.01f;

                                    if (GUILayout.Button(">"))
                                        lightRange = lightRange + 0.01f;
                                    if (GUILayout.Button(">>"))
                                        lightRange = lightRange + 0.1f;
                                }
                                lightRange = GUILayout.HorizontalSlider(lightRange, 0.01f, 20f);

                                lightRange = Mathf.Clamp(lightRange, 0.01f, 20f);
                                if (lightRange != _config.SaberLightRange)
                                {
                                    _config.SaberLightRange = lightRange;
                                    _lightManager.SetLightData();
                                }

                                GUILayout.Space(10);

                                GUILayout.Label($"SaberLight Intensity : {_config.SaberLightIntensity.ToString("0.##")}");

                                float lightIntensity = _config.SaberLightIntensity;

                                using (new GUILayout.HorizontalScope())
                                {
                                    if (GUILayout.Button("<<"))
                                        lightIntensity = lightIntensity - 0.1f;
                                    if (GUILayout.Button("<"))
                                        lightIntensity = lightIntensity - 0.01f;

                                    if (GUILayout.Button(">"))
                                        lightIntensity = lightIntensity + 0.01f;
                                    if (GUILayout.Button(">>"))
                                        lightIntensity = lightIntensity + 0.1f;
                                }
                                lightIntensity = GUILayout.HorizontalSlider(lightIntensity, 0.01f, 20f);

                                lightIntensity = Mathf.Clamp(lightIntensity, 0.01f, 20f);
                                if (lightIntensity != _config.SaberLightIntensity)
                                {
                                    _config.SaberLightIntensity = lightIntensity;
                                    _lightManager.SetLightData();
                                }
                            }

                        }

                        if (_replaceAvatarUIEnable)
                        {
                            using (new GUILayout.VerticalScope(GUI.skin.box, GUILayout.Width(240), GUILayout.Height(600)))
                            {
                                _config.avatarSelfScaling = GUILayout.Toggle(_config.avatarSelfScaling, "Avatar Self Scaling");

                                if (GUILayout.Button("\nAvatar Change\n"))
                                {
                                    LoadAvatar();
                                }

                                /*
                                using(new GUILayout.HorizontalScope())
                                {
                                    GUILayout.FlexibleSpace();
                                    _debugLoad = GUILayout.Toggle(_debugLoad, "Debug Mode");
                                }
                                */

                                GUILayout.Space(10);

                                var floor = GUILayout.Toggle(_floorDispay, "Display Dummy Floor");
                                if (floor != _floorDispay)
                                {
                                    _floorDispay = floor;
                                    _floorObject.SetActive(_floorDispay);
                                }

                                GUILayout.Label($"Height Adjust Offset : {_vrmArmature.transform.localPosition.y.ToString("0.###")}");

                                float offset = _vrmArmature.transform.localPosition.y;

                                using (new GUILayout.HorizontalScope())
                                {
                                    if (GUILayout.Button("<<"))
                                        offset = offset - 0.01f;
                                    if (GUILayout.Button("<"))
                                        offset = offset - 0.001f;

                                    if (GUILayout.Button(">"))
                                        offset = offset + 0.001f;
                                    if (GUILayout.Button(">>"))
                                        offset = offset + 0.01f;
                                }
                                offset = GUILayout.HorizontalSlider(offset, -0.5f, 0.5f);

                                offset = Mathf.Clamp(offset, -0.5f, 0.5f);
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
                                        var meshes = _avatarModel.GetComponentsInChildren<SkinnedMeshRenderer>(true);

                                        using (new GUILayout.HorizontalScope())
                                        {
                                            GUILayout.Label("Select footwear");
                                            if (GUILayout.Button("Adjust"))
                                                StartAdjustment(_selectedSkinnedMeshToggle);
                                        }
                                        _skinnedMeshScrollPosition = GUILayout.BeginScrollView(_skinnedMeshScrollPosition, GUILayout.Height(140));
                                        var toggleCount = 0;
                                        foreach (var mesh in meshes)
                                        {
                                            if (GUILayout.Toggle(_selectedSkinnedMeshToggle == toggleCount, mesh.name))
                                                _selectedSkinnedMeshToggle = toggleCount;
                                            toggleCount++;
                                        }
                                        GUILayout.EndScrollView();
                                    }
                                }

                                GUILayout.Space(10);

                                using (new GUILayout.VerticalScope(GUI.skin.box))
                                {
                                    GUILayout.Label("BlendShape Sync Mesh");

                                    _currentAvatarMeshSetting.ignoreSyncInitialValue = GUILayout.Toggle(_currentAvatarMeshSetting.ignoreSyncInitialValue, "Ignore Sync if initial Value");

                                    GUILayout.Space(10);

                                    _scrollPosition = GUILayout.BeginScrollView(_scrollPosition, GUILayout.Height(_avatarModel != null ? 140 : 280));
                                    foreach (var meshSetting in _currentAvatarMeshSetting.meshSettings)
                                    {
                                        bool isSync = GUILayout.Toggle(meshSetting.isSync, meshSetting.meshName);
                                        if (isSync != meshSetting.isSync)
                                        {
                                            meshSetting.isSync = isSync;
                                            SaveConfig();
                                        }
                                    }
                                    GUILayout.EndScrollView();
                                }

                                GUILayout.Space(10);
                                _config.DisplayUIatStartup = GUILayout.Toggle(_config.DisplayUIatStartup, "Display UI at Startup");
                            }

                        }
                    }
                    GUILayout.FlexibleSpace();
                    using (new GUILayout.HorizontalScope(GUILayout.Height(40)))
                    {
                        GUI.color = Color.black;
                        GUI.Label(new Rect(10, Screen.height - 20, 120, 20), _fpsText);
                        GUI.color = Color.white;

                        GUILayout.FlexibleSpace();
                        /*
                        if (_disableVMCMouseMove)
                            GUI.color = _buttonToggleColor;
                        if (GUILayout.Button("Mouse Move", GUILayout.Width(120), GUILayout.Height(30)))
                            _disableVMCMouseMove = !_disableVMCMouseMove;
                        GUI.color = Color.white;
                        GUILayout.Space(30);
                        */
                        if (_portUIEnable)
                            GUI.color = _buttonToggleColor;
                        if (GUILayout.Button("VMCProtocol", GUILayout.Width(120), GUILayout.Height(30)))
                            _portUIEnable = !_portUIEnable;
                        GUI.color = Color.white;

                        if (_lightUIEnable)
                            GUI.color = _buttonToggleColor;
                        if (GUILayout.Button("Light", GUILayout.Width(120), GUILayout.Height(30)))
                            _lightUIEnable = !_lightUIEnable;
                        GUI.color = Color.white;

                        if (_replaceAvatarUIEnable)
                            GUI.color = _buttonToggleColor;
                        if (GUILayout.Button("ReplaceAvatar", GUILayout.Width(120), GUILayout.Height(30)))
                            _replaceAvatarUIEnable = !_replaceAvatarUIEnable;
                        GUI.color = Color.white;

                        //GUILayout.FlexibleSpace();
                        GUILayout.Space(60);
                        if (GUILayout.Button("x", GUILayout.Width(30), GUILayout.Height(30)))
                            _displayUI = false;
                    }
                }
                GUILayout.EndArea();
            }
        }
    }
}
