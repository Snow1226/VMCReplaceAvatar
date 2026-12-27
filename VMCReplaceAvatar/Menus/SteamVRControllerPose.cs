using UnityEngine;
using Valve.VR;
using VMC;
using VMCReplaceAvatar.Motion;

namespace VMCReplaceAvatar.Menus
{
    internal sealed class SteamVRControllerPose
    {
        private readonly TrackedDevicePose_t[] updatePoses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
        private readonly TrackedDevicePose_t[] renderPoses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
        private int renderFrame = -1;
        private int updateFrame = -1;
        private MonoBehaviour spout;
        private System.Func<CVRSystem, float> predictionSeconds;
        private float nextLookup;
        private bool predicted;

        private float RenderPrediction(CVRSystem system)
        {
            // VMCSpout is optional. Bind once to the same vsync clock and prediction
            // setting used by GetHeadPose, without modifying the camera or its buffers.
            if (spout == null)
            {
                if (Time.unscaledTime < nextLookup) return 0f;
                nextLookup = Time.unscaledTime + 2f;
                predictionSeconds = null;
                foreach (var assembly in System.AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.GetName().Name != "VMCSpout") continue;
                    var type = assembly.GetType("VMCSpout.VMCSpout");
                    var method = type?.GetMethod("PredictionSeconds", System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public,
                        null, new[] { typeof(CVRSystem) }, null);
                    if (method == null || method.ReturnType != typeof(float)) break;
                    spout = Object.FindObjectOfType(type) as MonoBehaviour;
                    if (spout != null)
                        predictionSeconds = System.Delegate.CreateDelegate(typeof(System.Func<CVRSystem, float>),
                            spout, method, false) as System.Func<CVRSystem, float>;
                    break;
                }
            }
            if (predictionSeconds == null || spout == null || !spout.isActiveAndEnabled) return 0f;
            float seconds = predictionSeconds(system);
            return seconds > 0f && seconds <= 0.1f ? seconds : 0f;
        }

        internal bool TryRead(bool left, bool beforeRender, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            // Share the same OpenVR sample between the hands and the menu.
            var manager = OpenVRTrackerManager.Instance;
            var system = manager != null ? manager.openVR : null;
            if (system == null) return false;

            int frame = Time.frameCount;
            const ETrackingUniverseOrigin space = ETrackingUniverseOrigin.TrackingUniverseStanding;
            if (beforeRender && renderFrame != frame)
            {
                float seconds = RenderPrediction(system);
                system.GetDeviceToAbsoluteTrackingPose(space, seconds, renderPoses);
                predicted = seconds > 0f;
                renderFrame = frame;
            }
            else if (!beforeRender && updateFrame != frame)
            {
                // ArmIK needs an unpredicted baseline for the calibrated wrist delta.
                system.GetDeviceToAbsoluteTrackingPose(space, 0f, updatePoses);
                updateFrame = frame;
            }
            var role = left ? ETrackedControllerRole.LeftHand : ETrackedControllerRole.RightHand;
            uint index = system.GetTrackedDeviceIndexForControllerRole(role);
            if (index >= updatePoses.Length) return false;
            var pose = beforeRender ? renderPoses[index] : updatePoses[index];
            if (TryConvert(pose, out position, out rotation)) return true;
            return beforeRender && predicted && pose.bDeviceIsConnected && updateFrame == frame &&
                TryConvert(updatePoses[index], out position, out rotation);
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
