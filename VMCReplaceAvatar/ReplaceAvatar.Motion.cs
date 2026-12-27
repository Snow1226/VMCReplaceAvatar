using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using VMCReplaceAvatar.Expressions;
using VMCReplaceAvatar.Motion;

namespace VMCReplaceAvatar
{
    public partial class ReplaceAvatar
    {
        private readonly List<RotationConstraint> _locomotionConstraints = new List<RotationConstraint>();
        private ImitatedDescriptor _motionDescriptor;
        private readonly ControllerGestures _gestures = new ControllerGestures();
        private RuntimeAnimatorController _locomotionController;
        private ImitatedDescriptor.FxMode _exportedFxMode;
        private bool _locomotionEnabled;
        private bool LocomotionPlaying => _locomotionEnabled && CanPlayLocomotion &&
            !_motionDescriptor.LocomotionDisabled && !_debugPose && !_restPose;
        private Vector3? _lastHipPosition;
        private Vector3 _walkVelocity;

        private static bool IsLocomotionBone(HumanBodyBones bone)
        {
            switch (bone)
            {
                case HumanBodyBones.Neck:
                case HumanBodyBones.Head:
                case HumanBodyBones.LeftShoulder:
                case HumanBodyBones.RightShoulder:
                case HumanBodyBones.LeftUpperArm:
                case HumanBodyBones.RightUpperArm:
                case HumanBodyBones.LeftLowerArm:
                case HumanBodyBones.RightLowerArm:
                case HumanBodyBones.LeftHand:
                case HumanBodyBones.RightHand:
                case HumanBodyBones.LeftUpperLeg:
                case HumanBodyBones.RightUpperLeg:
                case HumanBodyBones.LeftLowerLeg:
                case HumanBodyBones.RightLowerLeg:
                case HumanBodyBones.LeftFoot:
                case HumanBodyBones.RightFoot:
                case HumanBodyBones.LeftToes:
                case HumanBodyBones.RightToes:
                    return true;
                default:
                    // Unity groups all 30 finger joints contiguously in HumanBodyBones.
                    return bone >= HumanBodyBones.LeftThumbProximal && bone <= HumanBodyBones.RightLittleDistal;
            }
        }

        private void BindLocomotion(ImitatedDescriptor descriptor)
        {
            _gestures.Release();
            _leftArm = _rightArm = null;
            _locomotionConstraints.Clear();
            _motionDescriptor = descriptor;
            _locomotionController = descriptor != null ? descriptor.locomotion : null;
            _locomotionEnabled = false;
            _lastHipPosition = null;
            if (_locomotionController == null || descriptor.fxMode == ImitatedDescriptor.FxMode.ReplaceAnimator ||
                descriptor.fx == _locomotionController)
            {
                _locomotionController = null;
                return;
            }
            _exportedFxMode = descriptor.fxMode;
            // VMC exports keep the controller reference but External skips the body binding.
            if (_exportedFxMode == ImitatedDescriptor.FxMode.Overlay) SetLocomotion(false);
        }

        private bool CanPlayLocomotion => _locomotionController != null && _motionDescriptor != null &&
            _motionDescriptor.isActiveAndEnabled && _motionDescriptor.IsInitialized;

        internal string LocomotionLabel => !CanPlayLocomotion ? "Locomotion\nN/A" :
            _locomotionEnabled ? "Locomotion\nON" : "Locomotion\nOFF";

        internal void ToggleLocomotion()
        {
            if (CanPlayLocomotion) SetLocomotion(!_locomotionEnabled);
        }

        private void SetLocomotion(bool enabled)
        {
            // The descriptor binds the body controller during Initialize, underneath FX.
            var descriptor = _motionDescriptor;
            descriptor.fxMode = enabled ? ImitatedDescriptor.FxMode.Overlay : _exportedFxMode;
            descriptor.locomotion = enabled || _exportedFxMode == ImitatedDescriptor.FxMode.External
                ? _locomotionController : null;
            if (descriptor.IsInitialized)
            {
                var values = new Dictionary<string, float>();
                if (descriptor.expressionParameters != null && descriptor.expressionParameters.parameters != null)
                    foreach (var p in descriptor.expressionParameters.parameters)
                        if (p != null && !string.IsNullOrWhiteSpace(p.name))
                            values[p.name] = descriptor.GetParameter(p.name);
                descriptor.Initialize();
                foreach (var pair in values) descriptor.SetParameter(pair.Key, pair.Value);
            }
            _locomotionEnabled = enabled;
            _lastHipPosition = null;
            _walkVelocity = Vector3.zero;
            SetLocomotionBoneTracking(!LocomotionPlaying);
        }

        private void SetLocomotionBoneTracking(bool tracked)
        {
            _leftArm?.SetTracking(tracked);
            _rightArm?.SetTracking(tracked);
            foreach (var constraint in _locomotionConstraints)
                if (constraint != null && constraint.enabled != tracked) constraint.enabled = tracked;
        }

        private void UpdateLocomotion(Animator source)
        {
            if (!_locomotionEnabled) return;
            bool play = LocomotionPlaying;
            SetLocomotionBoneTracking(!play);
            if (!play)
            {
                _lastHipPosition = null;
                _walkVelocity = Vector3.zero;
                return;
            }

            var hips = source.GetBoneTransform(HumanBodyBones.Hips);
            var position = hips.position;
            if (!ScaleSync.IsFinite(position)) return;
            var delta = position - (_lastHipPosition ?? position);
            _lastHipPosition = position;
            delta.y = 0;
            float dt = Time.deltaTime;
            // Ignore jumps from recentering and filter small tracker movements.
            var velocity = dt > 0 && delta.sqrMagnitude < 0.25f ? delta / dt : Vector3.zero;
            _walkVelocity = Vector3.Lerp(_walkVelocity, velocity, 1f - Mathf.Exp(-12f * dt));
            var local = Quaternion.Inverse(Quaternion.Euler(0, hips.eulerAngles.y, 0)) * _walkVelocity;
            if (local.sqrMagnitude < 0.0025f) local = Vector3.zero;
            _motionDescriptor.SetParameter("VelocityX", local.x);
            _motionDescriptor.SetParameter("VelocityY", 0f);
            _motionDescriptor.SetParameter("VelocityZ", local.z);
            _motionDescriptor.SetParameter("VelocityMagnitude", local.magnitude);
        }

        internal Vector3 MenuAnchorPosition(Vector3 position, bool fromController)
        {
            // The replacement avatar's hand already inherits the inverse scale from LoadAvatarRoot.
            if (!_config.SelfScalingEnabled || (!fromController && _avatarModel != null))
                return position;

            if (_scaleSyncTarget == null) return position;
            var scale = _scaleSyncTarget.transform.localScale;
            if (!ScaleSync.IsUsable(scale)) return position;
            return new Vector3(position.x / scale.x, position.y / scale.y, position.z / scale.z);
        }

        private Array _boneArray = Enum.GetValues(typeof(HumanBodyBones));

        internal bool PrioritizeFaceSync => _config.PrioritizeFaceBlendShapeSync && _motionDescriptor != null;
        internal bool UsesTrackingFaceMeshes { get; private set; }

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
            if (_scaleSyncTarget != null && !ScaleSync.IsUsable(_scaleSyncTarget.transform.localScale)) return;
            if (!ScaleSync.IsFinite(currentModel.transform.position)) return;
            Animator vrmAnimator = currentModel.GetComponent<Animator>();

            //中間ArmatureのPoseをVRMモデルのPoseに合わせる
            if (_vrmPose != null)
            {
                if (!_debugPose && !_restPose)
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

                            if (vrmBone != null && initialPoseBone != null && ScaleSync.IsFinite(vrmBone.localPosition))
                            {
                                initialPoseBone.localPosition = vrmBone.localPosition;
                                initialPoseBone.localRotation = vrmBone.localRotation;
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

            if (_avatarModel != null && _vrmPose != null)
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
                            // Humanoid FX can rewrite both Hips and its parent after Update.
                            // Match the tracked position in avatar space, preserving LoadAvatarRoot scaling.
                            if ((HumanBodyBones)bone == HumanBodyBones.Hips &&
                                avatarAnimator.TryGetComponent<ImitatedDescriptor>(out var descriptor) &&
                                descriptor.isActiveAndEnabled && (descriptor.fx || _locomotionEnabled))
                            {
                                var position = _vrmPose.transform.InverseTransformPoint(poseBone.position);
                                avatarBone.position = _avatarModel.transform.TransformPoint(position);
                            }

                            var boneConstraint = avatarBone.gameObject.GetComponent<BoneConstraint>();
                            if (boneConstraint != null && ArmFor((HumanBodyBones)bone)?.Active != true &&
                                !(LocomotionPlaying && IsLocomotionBone((HumanBodyBones)bone)))
                            {
                                var worldDelta = boneConstraint.sourceTransform.transform.rotation * Quaternion.Inverse(boneConstraint.sourceTransform.initialRotation);
                                avatarBone.rotation = worldDelta * boneConstraint.worldRotationAtRest;
                            }
                        }
                    }
                    ApplyHandAdjust(false);
                }
            }
        }
    }
}
