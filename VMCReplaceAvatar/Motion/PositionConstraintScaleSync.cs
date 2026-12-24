using UnityEngine;
using VMCReplaceAvatar.Configuration;

namespace VMCReplaceAvatar.Motion
{
    public class PositionConstraintScaleSync : MonoBehaviour
    {
        public GameObject TargetScaleReferenceObject;
        public GameObject TargetConstraintObject;
        private bool IsSync = false;
        public Config config;
        public bool IsLocal = true;
        private Vector3 _currentPosition = Vector3.zero;

        private void Update()
        {
            if (TargetConstraintObject == null) return;
            if(config != null && config.SelfScalingEnabled)
                IsSync = true;
            else
                IsSync = false;

            if (IsSync && TargetScaleReferenceObject != null)
            {
                if (!ScaleSync.IsUsable(TargetScaleReferenceObject.transform.localScale)) return;
                if (IsLocal)
                {
                    _currentPosition.x = TargetConstraintObject.transform.localPosition.x * (1 / TargetScaleReferenceObject.transform.localScale.x);
                    _currentPosition.y = TargetConstraintObject.transform.localPosition.y * (1 / TargetScaleReferenceObject.transform.localScale.y);
                    _currentPosition.z = TargetConstraintObject.transform.localPosition.z * (1 / TargetScaleReferenceObject.transform.localScale.z);
                }
                else
                {
                    _currentPosition.x = TargetConstraintObject.transform.position.x * (1 / TargetScaleReferenceObject.transform.localScale.x);
                    _currentPosition.y = TargetConstraintObject.transform.position.y * (1 / TargetScaleReferenceObject.transform.localScale.y);
                    _currentPosition.z = TargetConstraintObject.transform.position.z * (1 / TargetScaleReferenceObject.transform.localScale.z);
                }
            }
            else
            {
                if (IsLocal)
                    _currentPosition = TargetConstraintObject.transform.localPosition;
                else
                    _currentPosition = TargetConstraintObject.transform.position;
            }
            if (!ScaleSync.IsFinite(_currentPosition)) return;
            if (IsLocal)
                transform.localPosition = _currentPosition;
            else
                transform.position = _currentPosition;

            transform.localRotation = TargetConstraintObject.transform.localRotation;
        }
    }
}
