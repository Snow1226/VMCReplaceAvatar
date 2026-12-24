using UnityEngine;
using VMCReplaceAvatar.Configuration;

namespace VMCReplaceAvatar.Motion
{
    public class SelfScaling : MonoBehaviour
    {
        public bool AvatarSelfScaling = false;
        public Config config;

        private void Start()
        {
            if (config != null)
                AvatarSelfScaling = config.SelfScalingEnabled;
        }

        private void Update()
        {
            if (config != null)
            {
                if (config.SelfScalingEnabled != AvatarSelfScaling)
                {
                    AvatarSelfScaling = config.SelfScalingEnabled;
                }
            }
        }

    }
}
