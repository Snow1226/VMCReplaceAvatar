using System;
using System.Reflection;
using UnityEngine;
using VMC;
using VMCReplaceAvatar.Motion;

namespace VMCReplaceAvatar.Calibration
{
    internal static class CalibrationInput
    {
        // Use the same serial/role selection as VMC, including automatically assigned hands.
        private static readonly MethodInfo Resolve = typeof(IKManager).GetMethod(
            "GetTrackerTransformBySerialNumber", BindingFlags.Instance | BindingFlags.NonPublic);

        private static Transform Tracker(IKManager ik, object serial, string role, Transform head)
        {
            var targetType = Resolve.GetParameters()[1].ParameterType;
            var point = Resolve.Invoke(ik, new[] { serial, Enum.Parse(targetType, role), head }) as TrackingPoint;
            return point?.TargetTransform;
        }

        internal static string Check(IKManager ik)
        {
            var settings = VMC.Settings.Current;
            if (settings == null || TrackingPointManager.Instance == null)
                return "Tracking is not ready.";
            if (Resolve == null) return "VMC tracker selection API unavailable.";
            try
            {
                var head = Tracker(ik, settings.Head, "Head", null);
                var left = Tracker(ik, settings.LeftHand, "LeftArm", head);
                var right = Tracker(ik, settings.RightHand, "RightArm", head);
                if (head == null || left == null || right == null)
                    return "Check the HMD and both hand tracker assignments.";
                var h = head.position;
                var l = left.position;
                var r = right.position;
                return ValidPositions(h, l, r) ? null :
                    $"Invalid tracking positions: head={h}, left={l}, right={r}.";
            }
            catch (Exception ex)
            {
                return $"Tracker lookup failed: {ex.GetBaseException().Message}";
            }
        }

        internal static bool ValidPositions(Vector3 head, Vector3 left, Vector3 right)
        {
            if (!ScaleSync.IsFinite(head) || !ScaleSync.IsFinite(left) || !ScaleSync.IsFinite(right))
                return false;
            // A collapsed hand span produces an infinite calibration scale.
            return (right - left).sqrMagnitude > 0.0001f && head.sqrMagnitude > 0.000001f;
        }
    }
}
