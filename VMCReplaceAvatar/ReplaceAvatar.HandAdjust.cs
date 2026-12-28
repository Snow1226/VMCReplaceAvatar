using UnityEngine;
using VMC;
using VMCReplaceAvatar.Menus;
using VMCReplaceAvatar.Motion;
using static VMCReplaceAvatar.Menus.ExpressionNavigation;
using VMCReplaceAvatar.Configuration;

namespace VMCReplaceAvatar
{
    public partial class ReplaceAvatar
    {
        internal readonly SteamVRControllerPose ControllerPoses = new SteamVRControllerPose();
        private ArmIK _leftArm, _rightArm;
        internal bool HandAdjustEnabled => _config != null && _config.HandAdjust &&
            IKManager.Instance?.CalibrationState == CalibrationState.Calibrated;
        internal string HandAdjustLabel => HandAdjustEnabled ? "Adjust\nON" :
            _config?.HandAdjust == true ? "Adjust\nWAIT" : "Adjust\nOFF";

        private bool _handDebug;
        private GameObject _leftDebugSphere, _rightDebugSphere;
        internal string HandDebugLabel => _handDebug ? "Debug\nON" : "Debug\nOFF";
        internal bool HandOptionActive(int index) => (index == 0 && HandAdjustEnabled) || (index == 3 && _handDebug);

        private void UpdateHandDebug(bool beforeRender)
        {
            if (!_handDebug) return;
            UpdateSphere(ref _leftDebugSphere, true);
            UpdateSphere(ref _rightDebugSphere, false);

            void UpdateSphere(ref GameObject sphere, bool left)
            {
                // Use the same tracked sample as IK, before any user offsets.
                if (!TryHandTargetPose(left, beforeRender, out var position, out _))
                {
                    if (sphere != null && sphere.activeSelf) sphere.SetActive(false);
                    return;
                }
                if (sphere == null)
                {
                    sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    sphere.name = left ? "Left controller origin" : "Right controller origin";
                    sphere.layer = AvatarLayer;
                    sphere.transform.localScale = Vector3.one * 0.05f;
                    var collider = sphere.GetComponent<SphereCollider>();
                    collider.enabled = false;
                    Destroy(collider);
                    var renderer = sphere.GetComponent<Renderer>();
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    var properties = new MaterialPropertyBlock();
                    properties.SetColor("_Color", left ? Color.cyan : Color.magenta);
                    renderer.SetPropertyBlock(properties);
                }
                sphere.transform.position = position;
                if (!sphere.activeSelf) sphere.SetActive(true);
            }
        }

        private void ClearHandDebug()
        {
            _handDebug = false;
            if (_leftDebugSphere != null) Destroy(_leftDebugSphere);
            if (_rightDebugSphere != null) Destroy(_rightDebugSphere);
            _leftDebugSphere = _rightDebugSphere = null;
        }

        private const float MaxOffsetCm = 20f, MaxRotationDeg = 180f;

        private HandOffset AdjustmentAxes(bool left, bool rotation) => rotation
            ? (left ? _config.LeftHandRotationDeg : _config.RightHandRotationDeg)
            : (left ? _config.LeftHandOffsetCm : _config.RightHandOffsetCm);

        private Vector3 HandAdjustment(bool left, bool rotation)
        {
            var offset = AdjustmentAxes(left, rotation);
            float limit = rotation ? MaxRotationDeg : MaxOffsetCm;
            return new Vector3(Mathf.Clamp(offset.X, -limit, limit),
                Mathf.Clamp(offset.Y, -limit, limit), Mathf.Clamp(offset.Z, -limit, limit));
        }

        internal string[] HandAdjustLabels(Section section)
        {
            if (section == Section.HandAdjust) return new[] { HandAdjustLabel, "Left Hand", "Right Hand", HandDebugLabel };
            var values = HandAdjustment(IsLeftPage(section), IsRotation(section));
            var side = IsLeftPage(section) ? "L" : "R";
            if (IsRotation(section))
                return new[] { $"{side} X\n{values.x:F1}°", $"{side} Y\n{values.y:F1}°", $"{side} Z\n{values.z:F1}°" };
            return new[] { $"{side} X\n{values.x:F1} cm", $"{side} Y\n{values.y:F1} cm", $"{side} Z\n{values.z:F1} cm", "Rotation" };
        }

        internal Section SelectHandAdjust(int index)
        {
            if (index == 3)
            {
                if (_handDebug) ClearHandDebug();
                else _handDebug = true;
                return Section.HandAdjust;
            }
            if (index == 0) ToggleHandAdjust();
            return HandSections[index];
        }

        internal float ReadDial(Section section)
        {
            if (section == Section.MenuSize) return MenuSizeDial;
            float limit = IsRotation(section) ? MaxRotationDeg : MaxOffsetCm;
            return Mathf.InverseLerp(-limit, limit, HandAdjustment(IsLeftPage(section), IsRotation(section))[DialSlot(section)]);
        }

        private static float DialValue(Section section, float value)
        {
            float limit = IsRotation(section) ? MaxRotationDeg : MaxOffsetCm;
            return Mathf.Lerp(-limit, limit, value);
        }

        internal void WriteDial(Section section, float value)
        {
            if (section == Section.MenuSize) { MenuSizeDial = value; return; }
            SetOffsetDial(section, value);
            ScheduleMenuSave();
        }

        private void SetOffsetDial(Section section, float value)
        {
            var offset = AdjustmentAxes(IsLeftPage(section), IsRotation(section));
            float amount = DialValue(section, value);
            switch (DialSlot(section))
            {
                case 0: offset.X = amount; break;
                case 1: offset.Y = amount; break;
                case 2: offset.Z = amount; break;
            }
        }

        internal string DialText(Section section, float value) => IsOffset(section)
            ? (IsRotation(section) ? $"{DialValue(section, value):F1}°" : $"{DialValue(section, value):F1} cm")
            : (section == Section.MenuSize ? HandMenuScale : value).ToString("P0");

        private Transform _hmdEyeParent;

        internal void ToggleHandAdjust()
        {
            _config.HandAdjust = !_config.HandAdjust;
            if (!HandAdjustEnabled) ReleaseArms();
            ScheduleMenuSave();
            FlushMenuSettings();
        }

        private void ReleaseArms()
        {
            _leftArm?.Release(!LocomotionPlaying);
            _rightArm?.Release(!LocomotionPlaying);
        }

        private ArmIK ArmFor(HumanBodyBones bone)
        {
            if (bone >= HumanBodyBones.LeftThumbProximal && bone <= HumanBodyBones.LeftLittleDistal) return _leftArm;
            if (bone >= HumanBodyBones.RightThumbProximal && bone <= HumanBodyBones.RightLittleDistal) return _rightArm;
            switch (bone)
            {
                case HumanBodyBones.LeftUpperArm:
                case HumanBodyBones.LeftLowerArm:
                case HumanBodyBones.LeftHand: return _leftArm;
                case HumanBodyBones.RightUpperArm:
                case HumanBodyBones.RightLowerArm:
                case HumanBodyBones.RightHand: return _rightArm;
                default: return null;
            }
        }

        private bool TryAbsoluteControllerPose(bool left, bool beforeRender,
            out Vector3 position, out Quaternion rotation)
        {
            var input = SteamVR2Input.Instance;
            bool deviceLeft = left ^ (input != null && input.handSwap);
            return ControllerPoses.TryRead(deviceLeft, beforeRender, out position, out rotation);
        }

        private bool TryHandTargetPose(bool left, bool beforeRender, out Vector3 position, out Quaternion rotation)
        {
            if (!TryAbsoluteControllerPose(left, beforeRender, out position, out rotation)) return false;

            // Match VMCSpout.SetTrackedPose: standing space -> VMC tracking world
            // -> HandTrackerRoot local coordinates -> actual stereo camera rig.
            var hmd = TrackingPointManager.Instance?.GetHmdTrackingPoint()?.TargetTransform;
            var origin = hmd != null ? hmd.parent : null;
            if (origin != null)
            {
                position = origin.TransformPoint(position);
                rotation = origin.rotation * rotation;
            }
            if (_hmdEyeParent != null && _hmdEyeParent.gameObject.activeInHierarchy && _scaleSyncTarget != null)
            {
                var root = _scaleSyncTarget.transform;
                if (!ScaleSync.IsUsable(root.lossyScale) || !ScaleSync.IsUsable(_hmdEyeParent.lossyScale))
                    return false;
                position = _hmdEyeParent.TransformPoint(root.InverseTransformPoint(position));
                rotation = _hmdEyeParent.rotation * Quaternion.Inverse(root.rotation) * rotation;
            }
            return ScaleSync.IsFinite(position) && Mathf.Abs(Quaternion.Dot(rotation, rotation) - 1f) < 0.01f;
        }

        internal bool TryMenuControllerPose(bool left, Transform controller, bool beforeRender,
            out Vector3 position, out Quaternion rotation)
        {
            if (!TryAbsoluteControllerPose(left, beforeRender, out position, out rotation)) return false;
            var space = controller != null ? controller.parent : TrackingPointManager.Instance?.transform;
            if (space != null)
            {
                position = space.TransformPoint(position);
                rotation = space.rotation * rotation;
            }
            position = MenuAnchorPosition(position, true);
            return ScaleSync.IsFinite(position) && Mathf.Abs(Quaternion.Dot(rotation, rotation) - 1f) < 0.01f;
        }

        private void ApplyHandAdjust(bool beforeRender)
        {
            if (_leftArm == null || _rightArm == null || _avatarModel == null) return;
            if (!isActiveAndEnabled || !HandAdjustEnabled || _debugPose || _restPose || _config.MeasuringFloor)
            {
                if (_leftArm.Active || _rightArm.Active) ReleaseArms();
                return;
            }

            void Adjust(ArmIK arm, bool left)
            {
                if (!TryHandTargetPose(left, beforeRender, out var position, out var rotation) ||
                    !arm.Solve(position + rotation * (HandAdjustment(left, false) * 0.01f), rotation,
                        Quaternion.Euler(HandAdjustment(left, true)), !LocomotionPlaying))
                    arm.Release(!LocomotionPlaying);
            }
            Adjust(_leftArm, true);
            Adjust(_rightArm, false);
        }
    }
}
