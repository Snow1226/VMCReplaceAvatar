using System.Collections.Generic;
using UnityEngine;
using VMC;

namespace VMCReplaceAvatar
{
    public partial class ReplaceAvatar
    {
        private const int UIMask = 1 << UILayer;
        private readonly Dictionary<Camera, int> _originalUIBits = new Dictionary<Camera, int>();
        private float _nextFrustumLog;
        private int _handRenderFrame = -1;

        private void RecordFrustumError(string message, string stackTrace, LogType type)
        {
            if (ModLogger == null || !message.StartsWith("Screen position out of view frustum",
                System.StringComparison.Ordinal) || Time.realtimeSinceStartup < _nextFrustumLog) return;

            // Limit repeated corner errors and never send the message back to Unity's log callback.
            _nextFrustumLog = Time.realtimeSinceStartup + 2f;
            var camera = Camera.current;
            var ik = IKManager.Instance;
            var scale = _scaleSyncTarget == null ? "unknown" : _scaleSyncTarget.transform.localScale.ToString("F5");
            try
            {
                ModLogger.LocalLog($"{message} frame={Time.frameCount}, camera={(camera != null ? camera.name : "unknown")}, " +
                    $"calibration={ik?.CalibrationState}, mirror={_mirror?.CameraState ?? "off"}, " +
                    $"selfScale={_config?.SelfScalingEnabled}, trackerScale={scale}\n{stackTrace}", Logger.LogLevel.Error);
            }
            catch (System.IO.IOException) { /* Logging must not interrupt rendering. */ }
            catch (System.UnauthorizedAccessException) { }
        }

        // Spout creates both eyes at runtime and copies the source camera's culling mask.
        private static bool IsHmdSpout(Camera camera)
        {
            var parent = camera.transform.parent;
            if (parent != null && (parent.name == "VMCSpoutHMD" || parent.name == "rHMDSpout"))
                return camera.name == "Left" || camera.name == "Right";
            return camera.name == "rHMDSpout" || camera.name == "VMCSpoutHMD";
        }

        private static bool IsStandardCamera(Camera camera)
        {
            if (camera == Camera.main) return true;
            var ik = IKManager.Instance;
            if (ik != null && ik.CalibrationCamera != null &&
                camera.transform.IsChildOf(ik.CalibrationCamera.transform)) return true;
            var manager = CameraManager.Current;
            if (manager == null) return false;
            return camera == manager.ControlCamera
                || (manager.FreeCamera != null && camera == manager.FreeCamera.TargetCamera)
                || (manager.FrontCamera != null && camera == manager.FrontCamera.TargetCamera)
                || (manager.BackCamera != null && camera == manager.BackCamera.TargetCamera)
                || (manager.PositionFixedCamera != null && camera == manager.PositionFixedCamera.TargetCamera)
                || camera.gameObject == manager.LeftHandCamera || camera.gameObject == manager.RightHandCamera;
        }

        private void ApplyCameraLayers(Camera camera)
        {
            bool showUI = IsHmdSpout(camera);
            if (showUI)
            {
                if (camera.transform.parent != null && camera.transform.parent.name == "VMCSpoutHMD")
                    _hmdEyeParent = camera.transform.parent;
                // Solve once for the stereo pair, after the HMD rig has been positioned.
                if (_handRenderFrame != Time.frameCount)
                {
                    _handRenderFrame = Time.frameCount;
                    ApplyHandAdjust(true);
                    UpdateHandDebug(true);
                }
                if (_handMenu != null) _handMenu.RefreshMount(beforeRender: true);
            }
            if (!showUI && !IsStandardCamera(camera))
            {
                // Additional display cameras can bypass CameraManager during calibration.
                if (_mirror == null || camera.targetTexture != null || camera.targetDisplay != 0 ||
                    camera.cameraType != CameraType.Game) return;
                if ((camera.cullingMask & UIMask) != 0)
                {
                    _displayCameras.Add(camera);
                    camera.cullingMask &= ~UIMask;
                }
                return;
            }

            int mask = camera.cullingMask;
            int updated = showUI ? mask | UIMask : mask & ~UIMask;
            if (mask == updated) return;
            if (!_originalUIBits.ContainsKey(camera))
                _originalUIBits.Add(camera, mask & UIMask);
            camera.cullingMask = updated;
        }

        private readonly HashSet<Camera> _displayCameras = new HashSet<Camera>();

        private void RestoreDisplayCamera(Camera camera)
        {
            if (_displayCameras.Remove(camera)) camera.cullingMask |= UIMask;
        }

        private void RestoreCameraLayers()
        {
            foreach (var camera in _displayCameras)
                if (camera != null) camera.cullingMask |= UIMask;
            _displayCameras.Clear();
            foreach (var pair in _originalUIBits)
            {
                if (pair.Key != null)
                    pair.Key.cullingMask = (pair.Key.cullingMask & ~UIMask) | pair.Value;
            }
            _originalUIBits.Clear();
        }
    }
}
