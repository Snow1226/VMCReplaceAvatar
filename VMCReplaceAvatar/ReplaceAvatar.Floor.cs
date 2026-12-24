using System;
using System.Collections.Generic;
using UnityEngine;
using VMCReplaceAvatar.Configuration;
using VMCReplaceAvatar.Motion;

namespace VMCReplaceAvatar
{
    public partial class ReplaceAvatar
    {
        private int _selectedSkinnedMeshToggle = -1;
        private Coroutine _floorAdjustment;

        private AvatarFloorOffset _floorSetting;

        private GameObject _floorObject;
        private bool _floorDisplay = false;

        private void InitializeFloor()
        {
            CancelAdjustment();
            _skinnedMeshScrollPosition = Vector2.zero;
            _selectedSkinnedMeshToggle = -1;
            if (_config.avatarFloorOffsets == null)
                _config.avatarFloorOffsets = new List<AvatarFloorOffset>();

            _floorSetting = _config.avatarFloorOffsets.Find(x => x != null && x.avatarName == _avatarFileName);
            if (_floorSetting != null && _floorSetting.offset >= -0.5f && _floorSetting.offset <= 0.5f)
            {
                var meshes = _avatarModel.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                int i = _floorSetting.footwearIndex;
                _selectedSkinnedMeshToggle = i >= 0 && i < meshes.Length && meshes[i].name == _floorSetting.footwear
                    ? i : Array.FindIndex(meshes, m => m.name == _floorSetting.footwear);
                SetArmatureY(_floorSetting.offset);
                return;
            }

            SetArmatureY(0f);
            StartAdjustment(-1);
        }

        private void CancelAdjustment()
        {
            if (_floorAdjustment != null)
            {
                StopCoroutine(_floorAdjustment);
                EndAdjustment();
            }
        }

        private void EndAdjustment()
        {
            _restPose = false;
            _config.MeasuringFloor = false;
            _floorAdjustment = null;
        }

        private void StartAdjustment(int selection)
        {
            CancelAdjustment();
            _floorAdjustment = StartCoroutine(AdjustFloor(selection));
        }

        private void SetArmatureY(float y)
        {
            var position = _vrmArmature.transform.localPosition;
            position.y = y;
            _vrmArmature.transform.localPosition = position;
        }

        private void SaveFloor(SkinnedMeshRenderer mesh = null, int index = -1)
        {
            if (_floorSetting == null)
            {
                _floorSetting = new AvatarFloorOffset { avatarName = _avatarFileName };
                _config.avatarFloorOffsets.Add(_floorSetting);
            }
            _floorSetting.offset = _vrmArmature.transform.localPosition.y;
            if (mesh != null)
            {
                _floorSetting.footwear = mesh.name;
                _floorSetting.footwearIndex = index;
                _selectedSkinnedMeshToggle = index;
            }
        }

        private System.Collections.IEnumerator AdjustFloor(int selection)
        {
            _restPose = true;
            _config.MeasuringFloor = true;
            try
            {
                // Allow position sync, animation constraints and skinning to settle.
                for (int frame = 0; frame < 3; frame++)
                    yield return null;
                yield return new WaitForEndOfFrame();
                if (_avatarModel == null || _avatarArmature == null || _vrmArmature == null)
                    yield break;

                var meshes = _avatarModel.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                if (!GetFloorHeight(meshes, selection, out float height, out int index))
                    yield break;

                // PositionConstraintScaleSync copies the local Armature position.
                float scale = _avatarArmature.parent.TransformVector(Vector3.up).y;
                if (Mathf.Abs(scale) < 0.00001f)
                    yield break;

                float target = _avatarArmature.localPosition.y - height / scale;
                SetArmatureY(Mathf.Clamp(target, -0.5f, 0.5f));
                SaveFloor(meshes[index], index);
                ModLogger.Log($"Adjust {_avatarFileName} / {meshes[index].name} Y={height:F6} Armature={_floorSetting.offset:F6}");
            }
            finally
            {
                EndAdjustment();
            }
        }

        private bool GetFloorHeight(SkinnedMeshRenderer[] meshes, int selection, out float height, out int index)
        {
            height = float.PositiveInfinity;
            index = -1;
            var baked = new Mesh();
            try
            {
                for (int i = 0; i < meshes.Length; i++)
                {
                    var renderer = meshes[i];
                    if (renderer == null || renderer.sharedMesh == null ||
                        (selection >= 0 ? i != selection : !renderer.enabled || !renderer.gameObject.activeInHierarchy))
                        continue;

                    try
                    {
                        float y = MeasureBottom(renderer, baked);
                        if (y >= height)
                            continue;

                        // Some accessories have vertices outside the Armature hierarchy.
                        // Only accept a bottom that actually moves with the Armature.
                        var original = _avatarArmature.position;
                        try
                        {
                            _avatarArmature.position = original + Vector3.up * 0.01f;
                            float movement = MeasureBottom(renderer, baked) - y;
                            if (Mathf.Abs(movement - 0.01f) > 0.0001f)
                                continue;
                        }
                        finally
                        {
                            _avatarArmature.position = original;
                        }
                        height = y;
                        index = i;
                    }
                    catch (Exception ex)
                    {
                        ModLogger.LogWarning($"GetFloorHeight {renderer.name} : {ex.Message}");
                    }
                }
            }
            finally
            {
                Destroy(baked);
            }
            if (index < 0)
                ModLogger.LogWarning("GetFloorHeight : No valid vertices");
            return index >= 0;
        }
        private static float MeasureBottom(SkinnedMeshRenderer renderer, Mesh baked)
        {
            // BakeMesh also works when Read/Write is disabled on the source.
            baked.Clear();
            renderer.BakeMesh(baked);
            var matrix = renderer.transform.localToWorldMatrix;
            float bottom = float.PositiveInfinity;
            foreach (var vertex in baked.vertices)
            {
                float y = matrix.MultiplyPoint3x4(vertex).y;
                if (y < bottom && !float.IsInfinity(y))
                    bottom = y;
            }
            return bottom;
        }
    }
}
