using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UniGLTF;
using UniVRM10;
using UnityEngine;
using UnityEngine.Animations;
using VMC;
using VMCMod;
using VMCReplaceAvatar.Configuration;
using VMCReplaceAvatar.Expressions;
using VMCReplaceAvatar.Motion;
using VMCReplaceAvatar.Tracking;

namespace VMCReplaceAvatar
{
    public partial class ReplaceAvatar
    {
        private bool _generatingVrm;
        private GameObject _pendingTrackingModel;
        private string _pendingAvatarPath;
        private GameObject _preparedAvatar;

        private string _loadedAvatarPath;
        private List<AvatarExpressionBinding> _activeBindings;

        private void LinkBlendShapeJson(string jsonPath)
        {
            _config.blendShapeJsonByAvatar[Path.GetFullPath(_loadedAvatarPath)] = Path.GetFullPath(jsonPath);
            ConfigStore.Save(_config);
        }

        private List<AvatarExpressionBinding> ReadAvatarBindings(GameObject avatar, string avatarPath)
        {
            var file = new FileInfo(avatarPath);
            if (!_config.blendShapeJsonByAvatar.TryGetValue(file.FullName, out var path))
                return _config.generatedVrms?.Find(e => e != null && e.Matches(file))?.expressions;
            try
            {
                var expressions = new HashSet<string>(TrackingVrm.Presets.Concat(TrackingVrm.PerfectSync));
                var shapes = new HashSet<(string, string)>();
                foreach (var renderer in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var mesh = renderer.sharedMesh;
                    if (mesh == null) continue;
                    for (int i = 0; i < mesh.blendShapeCount; i++)
                        shapes.Add((renderer.name, mesh.GetBlendShapeName(i)));
                }
                return BlendShapePreset.Decode(File.ReadAllText(path),
                    (expression, mesh, shape) => expressions.Contains(expression) && shapes.Contains((mesh, shape)));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is InvalidDataException || ex is Newtonsoft.Json.JsonException || ex is ArgumentException ||
                ex is OverflowException || ex is FormatException || ex is NotSupportedException ||
                ex is InvalidCastException)
            {
                ModLogger.LogWarning($"Cannot load BlendShapeProxy {path}: {ex.Message}. Using automatic bindings.");
                return null;
            }
        }

        // LoadNewModel is public, but VMC's path-based importer sets these two properties privately.
        private static void PrepareTrackingModel(ControlWPFWindow controller, Vrm10Instance instance, byte[] bytes)
        {
            var type = typeof(ControlWPFWindow);
            var compute = type.GetMethod("ComputeHash", BindingFlags.Static | BindingFlags.NonPublic,
                null, new[] { typeof(byte[]) }, null);
            var hash = type.GetProperty("CurrentVRMHash")?.GetSetMethod(true);
            var posture = type.GetProperty("BonePostureConverter")?.GetSetMethod(true);
            if (compute == null || hash == null || posture == null)
                throw new MissingMemberException("Unsupported VMC model importer.");
            var converter = BonePostureConverter.Capture(instance);
            hash.Invoke(controller, new[] { compute.Invoke(null, new object[] { bytes }) });
            posture.Invoke(controller, new object[] { converter });
        }

        private async void ImportTrackingVrm(string path, List<AvatarExpressionBinding> edits)
        {
            if (_generatingVrm) return;
            var controller = FindObjectOfType<ControlWPFWindow>();
            if (controller == null) { ModLogger.LogError("VMC controller unavailable."); return; }
            _generatingVrm = true;
            var previousModel = _vrmModel;
            Vrm10Instance instance = null;
            try
            {
                _pendingAvatarPath = Path.GetFullPath(path);
                _preparedAvatar = Instantiate(LoadAvatarPrefab(path), Vector3.zero, Quaternion.identity);
                var bindings = edits ?? ReadAvatarBindings(_preparedAvatar, path);
                // Expressions must be bound before UniVRM builds its runtime expression table.
                var bytes = TrackingVrm.Export(_preparedAvatar, path, ModLogger, bindings);
                _preparedAvatar.SetActive(false);
                instance = await Vrm10.LoadBytesAsync(bytes, showMeshes: false,
                    awaitCaller: new RuntimeOnlyAwaitCaller(0.001f));
                if (this == null || controller == null || previousModel != _vrmModel) return;
                if (instance == null) throw new InvalidDataException("VRM 1.0 import failed.");
                var runtime = instance.GetComponent<RuntimeGltfInstance>();
                if (runtime == null || runtime.Root == null) throw new InvalidDataException("Missing VRM root.");
                PrepareTrackingModel(controller, instance, bytes);
                _pendingTrackingModel = runtime.Root;
                _activeBindings = bindings;
                // VMC reimports this setting as a real VRM on startup. Never persist a bundle here.
                VMC.Settings.Current.VRMPath = string.Empty;
                controller.LoadNewModel(_pendingTrackingModel);
                if (_vrmModel != _pendingTrackingModel || _preparedAvatar != null || _avatarModel == null)
                    throw new InvalidOperationException("VMC did not apply the prepared avatar.");

                var meta = instance.Vrm.Meta;
                controller.VRMmetaLoadedAction?.Invoke(new UnityMemoryMappedFile.VRMData
                {
                    FilePath = string.Empty, Title = meta.Name, Version = meta.Version,
                    Author = string.Join(", ", meta.Authors)
                });
                if (controller.server != null && _vrmModel == _pendingTrackingModel)
                {
                    // ControlPanel checks CurrentVRMFilePath separately from VRMLoadStatus
                    // when opening calibration. Identify the in-memory model by its source.
                    await controller.server.SendCommandAsync(new UnityMemoryMappedFile.PipeCommands.LoadVRMPath
                    {
                        Path = _pendingAvatarPath
                    });
                    if (this != null && controller != null && _vrmModel == _pendingTrackingModel)
                        await controller.server.SendCommandAsync(new UnityMemoryMappedFile.PipeCommands.VRMLoadStatus { Valid = true });
                }
                ModLogger.Log($"Loaded tracking VRM in memory for {path}");
            }
            catch (Exception ex)
            {
                if (_setup != null) _setup.Error = "Could not apply setup. See the mod log.";
                ModLogger.LogError($"Avatar to VRM conversion or import failed: {ex}");
            }
            finally
            {
                // After LoadNewModel VMC owns the instance, including its eventual disposal.
                if (instance != null && _pendingTrackingModel == null) Destroy(instance.gameObject);
                if (_preparedAvatar != null) Destroy(_preparedAvatar);
                _preparedAvatar = null;
                _pendingTrackingModel = null;
                _pendingAvatarPath = null;
                _generatingVrm = false;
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

        private void ChangeAvatar()
        {
            if (_generatingVrm || _calibrating) return;
            var path = WindowsDialogs.OpenFileDialog("Select Avatar", ".avatar");
            SelectAvatar(path);
        }

        private void RememberAvatar(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".avatar", StringComparison.OrdinalIgnoreCase)) return;
            _config.avatarHistory.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            _config.avatarHistory.Insert(0, path);
        }

        internal string[] AvatarHistory() => _config.avatarHistory
            .Where(p => File.Exists(p) && p.EndsWith(".avatar", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        internal void SelectAvatar(string path)
        {
            if (_generatingVrm || _calibrating || !File.Exists(path)) return;
            if (_vrmModel != null && !UsesTrackingFaceMeshes)
            {
                try { LoadAvatar(path); }
                catch (Exception ex) { ModLogger.LogError($"Failed to load {path}: {ex}"); }
                return;
            }
            ImportTrackingVrm(path, null);
        }

        private void LoadAvatar(string avatarPath, GameObject prepared = null)
        {
            if (!string.IsNullOrEmpty(avatarPath))
            {
                if (_vrmModel == null || _vrmPose == null) return;
                GameObject avatar = prepared != null ? prepared : LoadAvatarPrefab(avatarPath);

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
                    _avatarModel = prepared != null ? prepared : Instantiate(avatar, Vector3.zero, Quaternion.identity);
                    _loadedAvatarPath = avatarPath;
                    // Both the prepared and direct paths bind from the same initial root pose.
                    _avatarModel.transform.SetParent(_rootObject.transform, false);
                    _avatarModel.transform.localPosition = _vrmPose.transform.localPosition;
                    _avatarModel.transform.localRotation = _vrmPose.transform.localRotation;
                    _avatarModel.transform.localScale = _vrmPose.transform.localScale;
                    if (prepared != null) _avatarModel.SetActive(true);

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
                        if (t != null)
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
                    var descriptor = _avatarModel.GetComponentInChildren<ImitatedDescriptor>(true);
                    BindLocomotion(descriptor);
                    _handMenu.Bind(this, _avatarModel.GetComponent<Animator>(), descriptor, UILayer);
                    //VRM Mesh非表示
                    Renderer[] vrmRenderers = _vrmModel.GetComponentsInChildren<Renderer>(true);
                    foreach (var renderer in vrmRenderers)
                    {
                        renderer.enabled = false;
                    }
                    Animator avatarAnimator = _avatarModel.GetComponent<Animator>();
                    Animator poseAnimator = _vrmPose.GetComponent<Animator>();

                    if (avatarAnimator != null && poseAnimator != null)
                    {
                        var source = _vrmModel.GetComponent<Animator>();
                        _leftArm = new ArmIK(avatarAnimator, source, true);
                        _rightArm = new ArmIK(avatarAnimator, source, false);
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
                                        var offset = Quaternion.Inverse(poseBone.rotation) * avatarBone.rotation;
                                        rot.rotationOffset = offset.eulerAngles;
                                        rot.locked = true;
                                        rot.constraintActive = true;
                                        rot.enabled = true;
                                        var arm = ArmFor((HumanBodyBones)bone);
                                        if (arm != null) arm.AddConstraint(rot, poseBone, offset);
                                        else if (IsLocomotionBone((HumanBodyBones)bone)) _locomotionConstraints.Add(rot);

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
                    InitializeFloor();
                    _config.LastSelectedAvatarPath = avatarPath;
                    RememberAvatar(avatarPath);
                    SaveConfig();
                }
            }

        }
    }
}
