using System.Collections.Generic;
using UnityEngine;
using VMCReplaceAvatar.Configuration;
using VMCReplaceAvatar.Tracking;

namespace VMCReplaceAvatar.Expressions
{
    [DefaultExecutionOrder(10000)]
    public class BlendShapeSync : MonoBehaviour
    {
        public Renderer sourceRenderer;
        public VRMAvatarMeshSetting meshSetting;
        public ReplaceAvatar ParentClass;

        private InitialShapes _initialShapes;
        private void Start()
        {
            _target = GetComponent<SkinnedMeshRenderer>();
            _initialShapes = GetComponent<InitialShapes>();
            if ( _initialShapes == null)
            {
                if(ParentClass != null)
                {
                    ParentClass.ModLogger.LogError("InitialShapes component not found on the GameObject.");
                }
            }
        }

        private SkinnedMeshRenderer _target;
        private Mesh _sourceMesh, _targetMesh;
        private int[] _targetIndices;
        private int _targetCount;
        private bool _face;

        private void Update()
        {
            ApplyWeights(false);
        }

        private void LateUpdate()
        {
            // Animator and ImitatedDescriptor have evaluated their expression curves.
            if (ParentClass != null && ParentClass.PrioritizeFaceSync) ApplyWeights(true);
        }

        private void ApplyWeights(bool late)
        {
            if (sourceRenderer == null || meshSetting == null || _initialShapes == null || _target == null) return;
            var source = sourceRenderer as SkinnedMeshRenderer;
            if (source == null) return;
            var from = source.sharedMesh;
            var to = _target.sharedMesh;
            if (from == null || to == null) return;

            // Resolve names only when a renderer changes meshes or its shape count changes.
            int count = from.blendShapeCount;
            if (_sourceMesh != from || _targetMesh != to || _targetIndices == null ||
                _targetIndices.Length != count || _targetCount != to.blendShapeCount)
            {
                _sourceMesh = from;
                _targetMesh = to;
                _targetCount = to.blendShapeCount;
                _face = ParentClass != null && ParentClass.UsesTrackingFaceMeshes;
                if (!_face)
                {
                    var animator = _target.GetComponentInParent<Animator>();
                    var head = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
                    var names = new string[_targetCount];
                    for (int i = 0; i < names.Length; i++) names[i] = to.GetBlendShapeName(i);
                    _face = TrackingVrm.IsFaceMesh(_target, head, names) ||
                        TrackingVrm.AutoBindings(_target.name, names).Count > 0;
                }
                _targetIndices = new int[count];
                for (int i = 0; i < count; i++)
                    _targetIndices[i] = to.GetBlendShapeIndex(from.GetBlendShapeName(i));
            }

            if (late != (_face && ParentClass != null && ParentClass.PrioritizeFaceSync)) return;
            var initial = _initialShapes.initialBlendShapes;
            for (int i = 0; i < count; i++)
            {
                int index = _targetIndices[i];
                if (index < 0) continue;
                float weight = meshSetting.ignoreSyncInitialValue && index < initial.Count && initial[index].initialWeight != 0f
                    ? initial[index].initialWeight : source.GetBlendShapeWeight(i);
                // Other components may have changed the target since the previous frame.
                if (_target.GetBlendShapeWeight(index) != weight)
                    _target.SetBlendShapeWeight(index, weight);
            }
        }
    }
}
