using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;

namespace VMCReplaceAvatar.Motion
{
    internal sealed class ArmIK
    {
        private readonly Transform upper, elbow, wrist, sourceUpper, sourceElbow, sourceWrist;
        private readonly List<RotationConstraint> constraints = new List<RotationConstraint>(18);
        private readonly List<(Transform source, Transform target, Quaternion offset)> fingers =
            new List<(Transform, Transform, Quaternion)>(15);
        private Transform poseWrist;
        private readonly Quaternion wristInController;
        private readonly bool left;
        private readonly Quaternion upperRest, elbowRest;
        private readonly Quaternion handInForearm;
        private readonly List<Transform> knuckles = new List<Transform>(5);
        private Quaternion fingerReferenceOffset;
        private Vector3 lastBend;
        private float wristTwist;
        internal bool Active { get; private set; }

        internal ArmIK(Animator avatar, Animator source, bool left)
        {
            this.left = left;
            var arm = left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm;
            var forearm = left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm;
            var hand = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
            upper = avatar.GetBoneTransform(arm);
            elbow = avatar.GetBoneTransform(forearm);
            wrist = avatar.GetBoneTransform(hand);
            sourceUpper = source.GetBoneTransform(arm);
            sourceElbow = source.GetBoneTransform(forearm);
            sourceWrist = source.GetBoneTransform(hand);
            if (upper != null) upperRest = upper.localRotation;
            if (elbow != null) elbowRest = elbow.localRotation;
            if (elbow != null && wrist != null)
            {
                handInForearm = Quaternion.Inverse(elbow.rotation) * wrist.rotation;
                wristInController = BindWrist(avatar, left, wrist, elbow);
            }

            // Humanoid fingers are ordered proximal/intermediate/distal per digit.
            var first = left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal;
            for (int i = 0; i < 5; i++)
            {
                var bone = avatar.GetBoneTransform((HumanBodyBones)((int)first + 3 * i));
                if (bone != null && wrist != null && bone.IsChildOf(wrist)) knuckles.Add(bone);
            }
        }

        // +Z follows the fingers, +Y points toward the thumb on either hand.
        // Capture in avatar rest space, independent of the tracking model and activation pose.
        private static Quaternion BindWrist(Animator avatar, bool left, Transform wrist, Transform elbow)
        {
            var middle = avatar.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            var index = avatar.GetBoneTransform(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
            var little = avatar.GetBoneTransform(left ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
            var forward = middle != null ? middle.position - wrist.position :
                index != null && little != null ? (index.position + little.position) * 0.5f - wrist.position :
                wrist.position - elbow.position;
            if (!ScaleSync.IsFinite(forward) || forward.sqrMagnitude < 1e-8f) return Quaternion.identity;
            var thumb = index != null && little != null ? index.position - little.position : avatar.transform.forward;
            thumb = Vector3.ProjectOnPlane(thumb, forward);
            if (!ScaleSync.IsFinite(thumb) || thumb.sqrMagnitude < 1e-8f)
                thumb = Vector3.Cross(avatar.transform.up, forward) * (left ? 1f : -1f);
            if (thumb.sqrMagnitude < 1e-8f) thumb = avatar.transform.forward;
            return Quaternion.Inverse(Quaternion.LookRotation(forward, thumb)) * wrist.rotation;
        }

        internal void AddConstraint(RotationConstraint constraint, Transform poseBone, Quaternion offset)
        {
            constraints.Add(constraint);
            var bone = constraint.transform;
            if (bone == wrist)
            {
                poseWrist = poseBone;
                fingerReferenceOffset = offset;
            }
            else if (bone != upper && bone != elbow)
            {
                // World rotations must be applied from the knuckle towards the fingertip.
                int child = fingers.FindIndex(f => f.target.IsChildOf(bone));
                fingers.Insert(child < 0 ? fingers.Count : child, (poseBone, bone, offset));
            }
        }

        internal void SetTracking(bool tracked)
        {
            bool enabled = tracked && !Active;
            foreach (var constraint in constraints)
                if (constraint != null && constraint.enabled != enabled) constraint.enabled = enabled;
        }

        internal void Release(bool tracked)
        {
            Active = false;
            lastBend = Vector3.zero;
            wristTwist = 0f;
            SetTracking(tracked);
        }

        internal bool Solve(Vector3 target, Quaternion controllerRotation, Quaternion localCorrection, bool trackFingers)
        {
            if (upper == null || elbow == null || wrist == null) return false;
            var root = upper.position;
            var a = Vector3.Distance(root, elbow.position);
            var b = Vector3.Distance(elbow.position, wrist.position);
            var hint = sourceUpper != null && sourceElbow != null && sourceWrist != null
                ? Vector3.ProjectOnPlane(sourceElbow.position - sourceUpper.position,
                    sourceWrist.position - sourceUpper.position) : Vector3.zero;
            if (!ScaleSync.IsFinite(hint) || hint.sqrMagnitude < 0.000025f)
                hint = lastBend.sqrMagnitude > 0f ? lastBend :
                    upper.root.TransformDirection(new Vector3(left ? -0.25f : 0.25f, -1, -1));

            var handRotation = controllerRotation * localCorrection * wristInController;
            if (!(Mathf.Abs(Quaternion.Dot(handRotation, handRotation) - 1f) < 0.01f)) return false;

            // Use the live scaled hand geometry, rotated into the desired hand frame.
            if (knuckles.Count > 0)
            {
                var offset = Vector3.zero;
                foreach (var bone in knuckles) offset += bone.position - wrist.position;
                target -= (handRotation * Quaternion.Inverse(wrist.rotation)) * (offset / knuckles.Count);
            }
            if (!TrySolve(root, target, a, b, hint, lastBend, out var joint, out var end, out var bend))
                return false;
            if (!Active)
            {
                Active = true;
                SetTracking(false);
            }
            lastBend = bend;
            // Start from the same local axes each time to avoid accumulating twist.
            upper.localRotation = upperRest;
            elbow.localRotation = elbowRest;
            upper.rotation = Quaternion.FromToRotation(elbow.position - root, joint - root) * upper.rotation;
            elbow.rotation = Quaternion.FromToRotation(wrist.position - elbow.position, end - elbow.position) * elbow.rotation;
            // Save the solved world frame so the upper arm's roll isn't added twice.
            var forearmRotation = elbow.rotation;
            var axis = (wrist.position - elbow.position).normalized;
            var relative = handRotation * Quaternion.Inverse(forearmRotation * handInForearm);
            wristTwist = ContinuousTwist(relative, axis, wristTwist);
            var upperAxis = (elbow.position - upper.position).normalized;
            upper.rotation = Quaternion.AngleAxis(wristTwist * 0.25f, upperAxis) * upper.rotation;
            elbow.rotation = Quaternion.AngleAxis(wristTwist * 0.5f, axis) * forearmRotation;
            wrist.rotation = handRotation;
            if (trackFingers && poseWrist != null)
            {
                // Retain finger articulation relative to the source wrist, not its world pose.
                var delta = handRotation * Quaternion.Inverse(poseWrist.rotation * fingerReferenceOffset);
                foreach (var finger in fingers)
                    finger.target.rotation = delta * finger.source.rotation * finger.offset;
            }
            return true;
        }

        internal static float ContinuousTwist(Quaternion rotation, Vector3 axis, float previous)
        {
            float along = rotation.x * axis.x + rotation.y * axis.y + rotation.z * axis.z;
            if (along * along + rotation.w * rotation.w < 1e-8f) return previous;
            // Unwrap before scaling so crossing +/-180 degrees doesn't flip the arm.
            float angle = 2f * Mathf.Atan2(along, rotation.w) * Mathf.Rad2Deg;
            return previous + Mathf.DeltaAngle(previous, angle);
        }

        internal static bool TrySolve(Vector3 root, Vector3 target, float a, float b,
            Vector3 hint, Vector3 previous, out Vector3 joint, out Vector3 end, out Vector3 bend)
        {
            joint = end = bend = Vector3.zero;
            var delta = target - root;
            float distance = delta.magnitude;
            if (!(a > 0.0001f && b > 0.0001f) || !ScaleSync.IsFinite(delta) ||
                float.IsInfinity(distance) || float.IsInfinity(a + b)) return false;
            var axis = distance > 0.00001f ? delta / distance : Vector3.forward;
            bend = Vector3.ProjectOnPlane(hint, axis);
            if (bend.sqrMagnitude < 0.000001f) bend = Vector3.ProjectOnPlane(previous, axis);
            if (bend.sqrMagnitude < 0.000001f)
                bend = Vector3.ProjectOnPlane(Mathf.Abs(axis.y) < 0.9f ? Vector3.down : Vector3.back, axis);
            bend.Normalize();

            // Intersect the upper-arm and forearm spheres in the VRM elbow plane.
            // Clamp unreachable wrists without translating or stretching either bone.
            float reach = Mathf.Clamp(distance, Mathf.Max(0.00001f, Mathf.Abs(a - b)), a + b);
            float along = (a * a - b * b + reach * reach) / (2f * reach);
            float height = Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
            end = root + axis * reach;
            joint = distance >= a + b ? root + axis * a : root + axis * along + bend * height;
            return ScaleSync.IsFinite(joint) && ScaleSync.IsFinite(end);
        }
    }
}
