using UnityEngine;
using VMC;
using VMCReplaceAvatar.Calibration;
using VMCReplaceAvatar.Motion;
using UnityMemoryMappedFile;
using System.Threading;
using System;

namespace VMCReplaceAvatar
{
    public partial class ReplaceAvatar
    {
        private bool _calibrating;
        private CalibrationMirror _mirror;
        private Camera _pausedPreview;
        private MemoryMappedFileServer _calibrationServer;
        private EventHandler<DataReceivedEventArgs> _ikReceiver;
        private EventHandler<DataReceivedEventArgs> _checkedReceiver;

        // VMC registers the IK command handler in Start. Keep other subscribers and
        // non-calibration commands intact, and run all Unity access on its main thread.
        private void AttachCalibrationCheck()
        {
            if (_calibrationServer != null)
            {
                if (_vmcWindow != null && _vmcWindow.server == _calibrationServer) return;
                DetachCalibrationCheck();
            }
            if (_vmcWindow == null) _vmcWindow = FindObjectOfType<ControlWPFWindow>();
            var server = _vmcWindow?.server;
            var context = SynchronizationContext.Current;
            var handlers = server?.ReceivedEvent;
            if (handlers == null || context == null) return;
            foreach (EventHandler<DataReceivedEventArgs> handler in handlers.GetInvocationList())
            {
                if (!(handler.Target is IKManager ik) || handler.Method.Name != "Server_Received") continue;
                _ikReceiver = handler;
                _checkedReceiver = (sender, args) =>
                {
                    if (args.CommandType != typeof(PipeCommands.Calibrate))
                    {
                        handler(sender, args);
                        return;
                    }
                    var command = (PipeCommands.Calibrate)args.Data;
                    context.Post(_ =>
                    {
                        if (ik == null) return;
                        if (this == null || !isActiveAndEnabled || CheckCalibration(ik, command.CalibrateType))
                            ik.StartCoroutine(ik.Calibrate(command.CalibrateType));
                    }, null);
                };
                if (ReplaceReceiver(server, handler, _checkedReceiver))
                {
                    _calibrationServer = server;
                    ModLogger.LocalLog("ControlPanel calibration input check enabled.");
                }
                return;
            }
        }

        private static bool ReplaceReceiver(MemoryMappedFileServer server,
            EventHandler<DataReceivedEventArgs> before, EventHandler<DataReceivedEventArgs> after)
        {
            var current = server.ReceivedEvent;
            if (current == null) return false;
            var list = current.GetInvocationList();
            int index = Array.IndexOf(list, before);
            if (index < 0) return false;
            list[index] = after;
            var updated = (EventHandler<DataReceivedEventArgs>)Delegate.Combine(list);
            return ReferenceEquals(Interlocked.CompareExchange(ref server.ReceivedEvent, updated, current), current);
        }

        private void DetachCalibrationCheck()
        {
            if (_calibrationServer == null) return;
            ReplaceReceiver(_calibrationServer, _checkedReceiver, _ikReceiver);
            _calibrationServer = null;
            _ikReceiver = _checkedReceiver = null;
        }

        private bool CheckCalibration(IKManager ik, PipeCommands.CalibrateType pose)
        {
            if (pose != PipeCommands.CalibrateType.Ipose && pose != PipeCommands.CalibrateType.Tpose)
                return true;
            var error = CalibrationInput.Check(ik);
            if (error == null) return true;
            ik.CalibrationResult = new PipeCommands.CalibrationResult
            {
                Type = PipeCommands.CalibrateType.Invalid,
                Message = error
            };
            ik.CalibrationState = CalibrationState.Uncalibrated;
            HideMirror();
            ModLogger.LogWarning($"[Calib Fail] {error} Restore tracking and retry.");
            return false;
        }

        // VMC can publish a non-finite scale before its calibration coroutine finishes.
        // Reset both roots together and let EndCalibrate take its normal failure path.
        private bool RecoverInvalidTrackerScale()
        {
            var ik = IKManager.Instance;
            if (_vrmModel == null || ik == null || ik.HandTrackerRoot == null ||
                ik.PelvisTrackerRoot == null) return false;
            var hand = ik.HandTrackerRoot.localScale;
            var pelvis = ik.PelvisTrackerRoot.localScale;
            if (ScaleSync.IsFinite(hand) && ScaleSync.IsFinite(pelvis)) return false;

            ik.ResetTrackerScale();
            if (ik.CalibrationResult != null)
            {
                ik.CalibrationResult.Type = UnityMemoryMappedFile.PipeCommands.CalibrateType.Invalid;
                ik.CalibrationResult.Message = "Invalid tracker scale. Check tracking and retry calibration.";
            }
            // While calibration is still running, its caller owns EndCalibrate.
            if (ik.CalibrationState == CalibrationState.Calibrating)
                ik.CalibrationState = CalibrationState.Uncalibrated;
            else if (ik.CalibrationState == CalibrationState.Calibrated)
            {
                ik.CalibrationState = CalibrationState.Uncalibrated;
                ik.EndCalibrate();
            }
            HideMirror();
            ModLogger.LogWarning($"Invalid tracker scale (hand={hand}, pelvis={pelvis}). Reset tracking. Please recalibrate.");
            return true;
        }

        private void UpdateCalibrationMirror()
        {
            var ik = IKManager.Instance;
            if (_vrmModel != null && ik != null &&
                (ik.CalibrationState == CalibrationState.WaitingForCalibrating ||
                 ik.CalibrationState == CalibrationState.Calibrating))
            {
                var model = _avatarModel != null ? _avatarModel : _vrmModel;
                if (_mirror != null && _mirror.Model != model) HideMirror();
                if (_mirror == null)
                {
                    var head = model.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head);
                    if (head == null || !ScaleSync.IsFinite(head.position)) return;
                    _mirror = new CalibrationMirror(model, UILayer);
                }
                _mirror.Render();
            }
            else HideMirror();
        }

        private void HideMirror()
        {
            ResumeCalibrationPreview();
            _mirror?.Dispose();
            _mirror = null;
        }

        private void ResumeCalibrationPreview()
        {
            if (_pausedPreview != null) _pausedPreview.enabled = true;
            _pausedPreview = null;
        }

        internal void StartCalibration(UnityMemoryMappedFile.PipeCommands.CalibrateType pose)
        {
            var ik = IKManager.Instance;
            if (_generatingVrm || _calibrating || _vrmModel == null || ik == null ||
                ik.CalibrationState == CalibrationState.Calibrating ||
                ik.CalibrationState == CalibrationState.WaitingForCalibrating) return;
            StartCoroutine(CalibrateHandMenu(ik, pose, _vrmModel));
        }

        private System.Collections.IEnumerator CalibrateHandMenu(IKManager ik,
            UnityMemoryMappedFile.PipeCommands.CalibrateType pose, GameObject model)
        {
            // VMC reads the selected pose before Calibrate(type), during initialization.
            var selected = typeof(IKManager).GetField("currentSelectCalibrateType",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (selected == null)
            {
                ModLogger.LogError("VMC calibration pose selector unavailable.");
                yield break;
            }
            _calibrating = true;
            try
            {
                selected.SetValue(ik, pose);
                ik.ModelCalibrationInitialize();
                // Keep tracker markers active, but suppress VMC's separate desktop preview.
                if (ik.CalibrationCamera != null)
                {
                    var preview = ik.CalibrationCamera.GetComponentInChildren<Camera>();
                    if (preview != null && preview.enabled && preview.targetTexture == null &&
                        preview.targetDisplay == 0 && !IsHmdSpout(preview))
                    {
                        _pausedPreview = preview;
                        preview.enabled = false;
                    }
                }
                yield return new WaitForSecondsRealtime(3f);
                if (ik == null || model == null || model != _vrmModel ||
                    ik.CalibrationState != CalibrationState.WaitingForCalibrating) yield break;
                if (CheckCalibration(ik, pose)) yield return ik.Calibrate(pose);
                if (ik != null && model != null && model == _vrmModel) ik.EndCalibrate();
            }
            finally
            {
                ResumeCalibrationPreview();
                _calibrating = false;
            }
        }
    }
}
