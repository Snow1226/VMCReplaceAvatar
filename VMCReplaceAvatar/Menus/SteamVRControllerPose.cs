using UnityEngine;
using Valve.VR;
using VMC;
using VMCReplaceAvatar.Motion;

namespace VMCReplaceAvatar.Menus
{
    internal sealed class SteamVRControllerPose
    {
        private readonly TrackedDevicePose_t[] poses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
        private int renderFrame = -1;
        private int updateFrame = -1;
        private bool available;

        internal bool TryRead(bool left, bool beforeRender, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            // Share the same OpenVR sample between the hands and the menu.
            var manager = OpenVRTrackerManager.Instance;
            var system = manager != null ? manager.openVR : null;
            if (system == null) return false;

            int frame = Time.frameCount;
            if (renderFrame != frame && (beforeRender || updateFrame != frame))
            {
                // Refresh once before the first HMD eye, then use the same sample for both eyes.
                if (beforeRender) renderFrame = frame;
                updateFrame = frame;
                available = false;
                system.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0f, poses);
                available = true;
            }
            if (!available) return false;
            var role = left ? ETrackedControllerRole.LeftHand : ETrackedControllerRole.RightHand;
            uint index = system.GetTrackedDeviceIndexForControllerRole(role);
            return index < poses.Length && TryConvert(poses[index], out position, out rotation);
        }

        internal static bool TryConvert(TrackedDevicePose_t pose, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            if (!pose.bDeviceIsConnected || !pose.bPoseIsValid ||
                pose.eTrackingResult != ETrackingResult.Running_OK) return false;

            // Match the tracking-space handedness conversion used by VMC.
            var rigid = new SteamVR_Utils.RigidTransform(pose.mDeviceToAbsoluteTracking);
            if (!ScaleSync.IsFinite(rigid.pos) ||
                !(Mathf.Abs(Quaternion.Dot(rigid.rot, rigid.rot) - 1f) < 0.01f)) return false;
            position = rigid.pos;
            rotation = rigid.rot;
            return true;
        }
    }
}
