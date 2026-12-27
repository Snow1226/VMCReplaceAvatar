using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        private string _pendingVrmPath;
        private string _pendingAvatarPath;
        private GameObject _preparedAvatar;

        private bool _ownsTrackingVrm;
        private bool _canEditExpressions;
        private string _loadedAvatarPath;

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
            if (_vrmModel != null)
            {
                try { LoadAvatar(path); }
                catch (Exception ex) { ModLogger.LogError($"Failed to load {path}: {ex}"); }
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
