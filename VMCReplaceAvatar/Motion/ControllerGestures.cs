using System.Runtime.InteropServices;
using UnityEngine;
using Valve.VR;
using VMC;

namespace VMCReplaceAvatar.Motion
{
    internal sealed class ControllerGestures
    {
        internal enum Pose { Neutral, Fist, Open, Point, Victory, Rock, Gun, ThumbsUp }

        // Use the action set already updated by VMC. Never replace the host's manifest.
        private CVRInput input;
        private ulong trigger, grip, clickGrip, clickTrigger, touchTrigger, stick, pad, padTouch;
        private ulong a, b, x, y, leftSkeleton, rightSkeleton, leftSource, rightSource;
        private float nextBind;
        private ImitatedDescriptor target;
        private bool wroteLeft, wroteRight;
        private static readonly uint AnalogSize = (uint)Marshal.SizeOf(typeof(InputAnalogActionData_t));
        private static readonly uint DigitalSize = (uint)Marshal.SizeOf(typeof(InputDigitalActionData_t));
        private static readonly uint SkeletonSize = (uint)Marshal.SizeOf(typeof(InputSkeletalActionData_t));

        private bool Bind(CVRInput api)
        {
            if (api == input && input != null) return true;
            if (Time.unscaledTime < nextBind) return false;
            nextBind = Time.unscaledTime + 1f;
            ulong Action(string name)
            {
                ulong handle = 0;
                return api.GetActionHandle("/actions/default/in/" + name, ref handle) == EVRInputError.None ? handle : 0;
            }
            if (api.GetInputSourceHandle("/user/hand/left", ref leftSource) != EVRInputError.None ||
                api.GetInputSourceHandle("/user/hand/right", ref rightSource) != EVRInputError.None ||
                leftSource == 0 || rightSource == 0) return false;
            trigger = Action("PullTrigger");
            if (trigger == 0) return false;
            grip = Action("PullGrip");
            clickGrip = Action("ClickGrip");
            clickTrigger = Action("ClickTrigger");
            touchTrigger = Action("TouchTrigger");
            stick = Action("TouchThumbStick");
            pad = Action("PositionTrackpad");
            padTouch = Action("TouchTrackpad");
            a = Action("TouchAbutton");
            b = Action("TouchBbutton");
            x = Action("TouchXbutton");
            y = Action("TouchYbutton");
            leftSkeleton = Action("SkeletonLeftHand");
            rightSkeleton = Action("SkeletonRightHand");
            input = api;
            return true;
        }

        private bool Down(ulong action, ulong source)
        {
            var data = new InputDigitalActionData_t();
            return action != 0 && input.GetDigitalActionData(action, ref data, DigitalSize, source) == EVRInputError.None
                && data.bActive && data.bState;
        }

        private bool Analog(ulong action, ulong source, out InputAnalogActionData_t data)
        {
            data = new InputAnalogActionData_t();
            return action != 0 && input.GetAnalogActionData(action, ref data, AnalogSize, source) == EVRInputError.None
                && data.bActive && !float.IsNaN(data.x) && !float.IsNaN(data.y);
        }

        internal static Pose Touch(bool gripping, bool thumbDown, bool touching, bool pulling)
        {
            if (pulling && thumbDown) return gripping ? Pose.Fist : Pose.Rock;
            if (touching || pulling) return gripping && !thumbDown ? Pose.ThumbsUp : Pose.Neutral;
            if (gripping) return thumbDown ? Pose.Point : Pose.Gun;
            return thumbDown ? Pose.Victory : Pose.Open;
        }

        internal static Pose Fingers(VRSkeletalSummaryData_t f)
        {
            bool thumb = f.flFingerCurl0 < 0.5f, index = f.flFingerCurl1 < 0.5f;
            bool middle = f.flFingerCurl2 < 0.5f, ring = f.flFingerCurl3 < 0.5f, little = f.flFingerCurl4 < 0.5f;
            if (!middle && !ring && !little)
            {
                if (index) return thumb ? Pose.Gun : Pose.Point;
                return thumb ? Pose.ThumbsUp : Pose.Fist;
            }
            if (index && middle && !ring && !little) return Pose.Victory;
            if (index && !middle && !ring && little) return Pose.Rock;
            if (index && middle && ring && little && thumb) return Pose.Open;
            return Pose.Neutral;
        }

        private bool TryFingers(ulong action, out Pose pose)
        {
            pose = Pose.Neutral;
            var data = new InputSkeletalActionData_t();
            var fingers = new VRSkeletalSummaryData_t();
            var level = EVRSkeletalTrackingLevel.VRSkeletalTracking_Estimated;
            if (action == 0 || input.GetSkeletalActionData(action, ref data, SkeletonSize) != EVRInputError.None ||
                !data.bActive || input.GetSkeletalTrackingLevel(action, ref level) != EVRInputError.None ||
                level == EVRSkeletalTrackingLevel.VRSkeletalTracking_Estimated ||
                input.GetSkeletalSummaryData(action, EVRSummaryType.FromDevice, ref fingers) != EVRInputError.None)
                return false;
            pose = Fingers(fingers);
            return true;
        }

        internal static Pose Wand(bool gripping, bool pulling, bool touched, float u, float v)
        {
            if (gripping) return Pose.Fist;
            if (!touched || u*u + v*v < 0.09f) return pulling ? Pose.Point : Pose.Neutral;
            if (v > 0.5f) return u < -0.35f ? Pose.Victory : u > 0.35f ? Pose.Rock : Pose.Open;
            if (v < -0.5f) return Pose.ThumbsUp;
            return u < 0 ? Pose.Point : Pose.Gun;
        }

        private bool Read(CVRSystem system, bool left, out Pose pose, out float weight)
        {
            ulong source = left ? leftSource : rightSource;
            weight = 0;
            pose = Pose.Neutral;
            var role = left ? ETrackedControllerRole.LeftHand : ETrackedControllerRole.RightHand;
            uint device = system.GetTrackedDeviceIndexForControllerRole(role);
            if (device >= OpenVR.k_unMaxTrackedDeviceCount || !system.IsTrackedDeviceConnected(device)) return false;
            bool analog = Analog(trigger, source, out var pull);
            if (analog) weight = Mathf.Clamp01(pull.x);
            if (TryFingers(left ? leftSkeleton : rightSkeleton, out pose)) return true;
            if (!analog) return false;
            bool gripping = (Analog(grip, source, out var squeeze) && squeeze.x >= 0.5f) || Down(clickGrip, source);
            bool pulling = weight >= 0.5f || Down(clickTrigger, source);
            if (Analog(pad, source, out var trackpad))
                pose = Wand(gripping, pulling, Down(padTouch, source), trackpad.x, trackpad.y);
            else
                pose = Touch(gripping, Down(stick, source) || Down(a, source) || Down(b, source) ||
                    Down(x, source) || Down(y, source), Down(touchTrigger, source), pulling);
            return true;
        }

        private void Send(bool left, Pose pose, float weight)
        {
            target.SetParameter(left ? "GestureLeft" : "GestureRight", (float)pose);
            target.SetParameter(left ? "GestureLeftWeight" : "GestureRightWeight", weight);
        }

        private void UpdateHand(CVRSystem system, bool left, bool swap, ref bool wrote)
        {
            bool active = Read(system, left ^ swap, out var pose, out var weight);
            if (active || wrote) Send(left, pose, weight);
            wrote = active;
        }

        internal void Update(ImitatedDescriptor descriptor)
        {
            if (descriptor != target) Release();
            var host = SteamVR2Input.Instance;
            var manager = OpenVRTrackerManager.Instance;
            if (descriptor == null || !descriptor.isActiveAndEnabled || !descriptor.IsInitialized ||
                host == null || manager == null || manager.openVR == null || OpenVR.Input == null || !Bind(OpenVR.Input))
            {
                Release();
                return;
            }
            target = descriptor;
            UpdateHand(manager.openVR, true, host.handSwap, ref wroteLeft);
            UpdateHand(manager.openVR, false, host.handSwap, ref wroteRight);
        }

        internal void Release()
        {
            if (target != null && target.IsInitialized)
            {
                if (wroteLeft) Send(true, Pose.Neutral, 0);
                if (wroteRight) Send(false, Pose.Neutral, 0);
            }
            wroteLeft = wroteRight = false;
            target = null;
        }
    }
}
