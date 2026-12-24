using UnityEngine;
using VMCReplaceAvatar.Configuration;

namespace VMCReplaceAvatar.Motion
{
    public class ScaleSync : MonoBehaviour
    {
        public Transform TargetTransform;
        public Config config;

        internal static bool IsFinite(Vector3 v) =>
            IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        internal static bool IsUsable(Vector3 scale) => IsFinite(scale) &&
            scale.x > 0.000001f && scale.y > 0.000001f && scale.z > 0.000001f;

        private void Update()
        {
            if (TargetTransform != null && config != null)
            {
                var scale = TargetTransform.localScale;
                if (!IsUsable(scale)) return;
                transform.localScale = config.SelfScalingEnabled
                    ? new Vector3(1 / scale.x, 1 / scale.y, 1 / scale.z) : Vector3.one;
            }
        }
    }
}
