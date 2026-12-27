using UnityEngine;
using VMC;
using VMCReplaceAvatar.Menus;
using VMCReplaceAvatar.Motion;
using static VMCReplaceAvatar.Menus.ExpressionNavigation;
using VMCReplaceAvatar.Configuration;
using System.IO;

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

        private const float MaxOffsetCm = HandAdjustPreset.LimitCm;
        private string _handPresetStatus;

        private void TransferHandPreset(bool save)
        {
            try
            {
                string path = JsonFileDialog.Select("Hand Adjust", save);
                if (path == null) return;
                if (save)
                {
                    if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(ConfigStore.FilePath),
                        System.StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Choose a separate preset file.");
                    File.WriteAllText(path, HandAdjustPreset.Encode(_config));
                }
                else
                {
                    HandAdjustPreset.Apply(_config, File.ReadAllText(path));
                    if (!HandAdjustEnabled) ReleaseArms();
                    _handMenu.RefreshHandAdjustPage();
                    ScheduleMenuSave();
                    FlushMenuSettings();
                }
                _handPresetStatus = (save ? "Saved " : "Loaded ") + Path.GetFileName(path);
            }
            catch (System.Exception ex)
            {
                _handPresetStatus = (save ? "Save failed: " : "Load failed: ") + ex.Message;
            }
        }
        private Vector3 HandOffsetCm(bool left)
        {
            var offset = left ? _config.LeftHandOffsetCm : _config.RightHandOffsetCm;
            return new Vector3(Mathf.Clamp(offset.X, -MaxOffsetCm, MaxOffsetCm),
                Mathf.Clamp(offset.Y, -MaxOffsetCm, MaxOffsetCm), Mathf.Clamp(offset.Z, -MaxOffsetCm, MaxOffsetCm));
        }

        internal string[] HandAdjustLabels(Section section)
        {
            if (section == Section.HandAdjust) return new[] { HandAdjustLabel, "Left Hand", "Right Hand" };
            var cm = HandOffsetCm(IsLeftPage(section));
            var side = IsLeftPage(section) ? "L" : "R";
            return new[] { $"{side} X\n{cm.x:F1} cm", $"{side} Y\n{cm.y:F1} cm", $"{side} Z\n{cm.z:F1} cm" };
        }

        internal Section SelectHandAdjust(int index)
        {
            if (index == 0) ToggleHandAdjust();
            return HandSections[index];
        }

        internal float ReadDial(Section section) => section == Section.MenuSize ? MenuSizeDial :
            Mathf.InverseLerp(-MaxOffsetCm, MaxOffsetCm, HandOffsetCm(IsLeftPage(section))[DialSlot(section)]);

        private static float DialToCm(float value) => Mathf.Lerp(-MaxOffsetCm, MaxOffsetCm, value);

        internal void WriteDial(Section section, float value)
        {
            if (section == Section.MenuSize) { MenuSizeDial = value; return; }
            SetOffsetDial(section, value);
            ScheduleMenuSave();
        }

        private void SetOffsetDial(Section section, float value)
        {
            var offset = IsLeftPage(section) ? _config.LeftHandOffsetCm : _config.RightHandOffsetCm;
            float cm = DialToCm(value);
            switch (DialSlot(section))
            {
                case 0: offset.X = cm; break;
                case 1: offset.Y = cm; break;
                case 2: offset.Z = cm; break;
            }
        }

        internal string DialText(Section section, float value) => IsOffset(section)
            ? $"{DialToCm(value):F1} cm"
            : (section == Section.MenuSize ? HandMenuScale : value).ToString("P0");

        private GameObject _leftMarker, _rightMarker;
        private Transform _hmdEyeParent;

        private void UpdateControllerMarkers(bool beforeRender)
        {
            if (_config == null) return;
            UpdateMarker(ref _leftMarker, true);
            UpdateMarker(ref _rightMarker, false);

            void UpdateMarker(ref GameObject marker, bool left)
            {
                if (!TryHandTargetPose(left, beforeRender, out var position, out _))
                {
                    if (marker != null) marker.SetActive(false);
                    return;
                }
                if (marker == null)
                {
                    marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    marker.name = left ? "Left controller origin" : "Right controller origin";
                    marker.layer = AvatarLayer;
                    marker.transform.localScale = Vector3.one * 0.05f;
                    var collider = marker.GetComponent<SphereCollider>();
                    collider.enabled = false;
                    Destroy(collider);
                    var renderer = marker.GetComponent<Renderer>();
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    var properties = new MaterialPropertyBlock();
                    properties.SetColor("_Color", left ? Color.cyan : Color.magenta);
                    renderer.SetPropertyBlock(properties);
                }
                marker.transform.position = position;
                if (!marker.activeSelf) marker.SetActive(true);
            }
        }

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
                    !arm.Solve(position + rotation * (HandOffsetCm(left) * 0.01f), rotation, beforeRender, !LocomotionPlaying))
                    arm.Release(!LocomotionPlaying);
            }
            Adjust(_leftArm, true);
            Adjust(_rightArm, false);
        }
    }
}
