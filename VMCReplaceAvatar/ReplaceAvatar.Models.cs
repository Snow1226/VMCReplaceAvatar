using System;
using System.IO;
using System.Linq;
using UniVRM10;
using UnityEngine;
using UnityEngine.Animations;
using VMC;
using VMCReplaceAvatar.Configuration;
using VMCReplaceAvatar.Motion;
using VMCReplaceAvatar.Tracking;

namespace VMCReplaceAvatar
{
    public partial class ReplaceAvatar
    {
        private bool _startupConfigSeen;
        private string _startupVrmPath;

        private void OnConfigLoaded(string configPath)
        {
            // VMC starts importing asynchronously, then reports the configuration path.
            // A later settings switch must not arm automatic restoration again.
            _startupVrmPath = _startupConfigSeen ? null : VMC.Settings.Current?.VRMPath;
            _startupConfigSeen = true;
        }

        private void OnModelLoaded(GameObject currentModel)
        {
            _setup?.Suspend();
            _setup = null;
            _loadedAvatarPath = null;
            _canEditExpressions = false;
            _ownsTrackingVrm = false;
            UsesTrackingFaceMeshes = false;
            string loadedPath = VMC.Settings.Current.VRMPath;
            bool restoreAvatar = !string.IsNullOrEmpty(_startupVrmPath) &&
                string.Equals(loadedPath, _startupVrmPath, StringComparison.OrdinalIgnoreCase);
            _startupConfigSeen = true;
            _startupVrmPath = null;
            bool generatedNow = _preparedAvatar != null && !string.IsNullOrEmpty(_pendingVrmPath) &&
                string.Equals(loadedPath, _pendingVrmPath, StringComparison.OrdinalIgnoreCase);

            CancelAdjustment();
            if (_rootObject != null) Destroy(_rootObject);
            else if (_avatarModel != null) Destroy(_avatarModel);
            _rootObject = null;
            _avatarModel = null;
            BindLocomotion(null);
            _footwearNames = Array.Empty<string>();
            _avatarArmature = null;
            _floorSetting = null;

            if (_vrmPose != null)
                Destroy(_vrmPose);

            if (_vrmPoseRoot != null)
                Destroy(_vrmPoseRoot);

            if (_scaleSyncTarget == null)
                _scaleSyncTarget = GameObject.Find("HandTrackerRoot");

            _vrmModel = currentModel;
            var vrmInstance = currentModel.GetComponent<Vrm10Instance>();
            _currentModelName = vrmInstance.Vrm.Meta.Name;

            //VRM初期ポーズを複製
            Animator vrmAnimator = _vrmModel.GetComponent<Animator>();
            _vrmArmature = vrmAnimator.GetBoneTransform(HumanBodyBones.Hips).parent.gameObject;

            _vrmPoseRoot = new GameObject("VRM Pose Root");
            _vrmPoseRoot.transform.position = Vector3.zero;
            _vrmPoseRoot.transform.rotation = Quaternion.identity;

            _vrmPose = InstantiateArmature(currentModel, "VRM Initial Pose");
            _vrmPose.transform.SetParent(_vrmPoseRoot.transform);
            _vrmPose.transform.localPosition = Vector3.zero;
            _vrmPose.transform.localRotation = Quaternion.identity;

            Animator initialPoseAnimator = _vrmPose.GetComponent<Animator>();
            Array boneArray = Enum.GetValues(typeof(HumanBodyBones));

            //InitialTransform
            var rootConstraint = _vrmPose.AddComponent<InitialTransform>();
            if (rootConstraint != null)
            {
                rootConstraint.initialPosition = _vrmPose.transform.localPosition;
                rootConstraint.initialRotation = _vrmPose.transform.localRotation;
            }
            foreach (var bone in boneArray)
            {
                if ((HumanBodyBones)bone == HumanBodyBones.LastBone)
                    continue;

                var initialBone = initialPoseAnimator.GetBoneTransform((HumanBodyBones)bone);

                if (initialBone != null)
                {
                    var constraint = initialBone.gameObject.AddComponent<InitialTransform>();
                    constraint.initialPosition = initialBone.localPosition;
                    constraint.initialRotation = initialBone.localRotation;
                }
            }

            var avatarMeshSetting = _config.vrmAvatarMeshSettings.Find(x => x != null && x.avatarName == _currentModelName);
            _currentAvatarMeshSetting = avatarMeshSetting ?? new VRMAvatarMeshSetting { avatarName = _currentModelName };
            bool trackingVrm = generatedNow || (!string.IsNullOrEmpty(loadedPath) &&
                string.Equals(Path.GetDirectoryName(loadedPath), TrackingVrm.DirectoryPath, StringComparison.OrdinalIgnoreCase));
            _ownsTrackingVrm = generatedNow || (restoreAvatar && trackingVrm);
            UsesTrackingFaceMeshes = trackingVrm;
            if (trackingVrm)
            {
                // Keep the weight-only triangles hidden even without a display avatar.
                foreach (var renderer in currentModel.GetComponentsInChildren<Renderer>(true))
                    renderer.enabled = false;
                // Rebuild the UI from the actual imported meshes, removing obsolete markers.
                var previous = _currentAvatarMeshSetting.meshSettings;
                _currentAvatarMeshSetting.meshSettings = currentModel.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(r => r.sharedMesh != null && r.sharedMesh.blendShapeCount > 0)
                    .Select(r => r.name).Distinct()
                    .Select(name => new MeshSetting
                    {
                        meshName = name,
                        isSync = generatedNow || (previous.Find(x => x.meshName == name)?.isSync ?? true)
                    }).ToList();
                _scrollPosition = Vector2.zero;
                SaveConfig();
            }
            else if (avatarMeshSetting == null)
            {
                foreach (var renderer in currentModel.GetComponentsInChildren<Renderer>(true))
                {
                    MeshSetting meshSetting = new MeshSetting()
                    {
                        meshName = renderer.gameObject.name,
                        isSync = false
                    };
                    _currentAvatarMeshSetting.meshSettings.Add(meshSetting);
                }
                SaveConfig();
            }

            _handMenu.Bind(this, vrmAnimator, null, UILayer);
            if (generatedNow)
            {
                var prepared = _preparedAvatar;
                _preparedAvatar = null;
                try
                {
                    LoadAvatar(_pendingAvatarPath, prepared);
                }
                catch (Exception ex)
                {
                    ModLogger.LogError($"Failed to apply avatar to generated VRM: {ex}");
                }
                finally
                {
                    if (_avatarModel != prepared) Destroy(prepared);
                }
            }
            else if (restoreAvatar && File.Exists(_config.LastSelectedAvatarPath))
            {
                LoadAvatar(_config.LastSelectedAvatarPath);
            }
        }

        private GameObject InstantiateArmature(GameObject armatureObject, string objectName)
        {
            var retObj = Instantiate(armatureObject, armatureObject.transform.position, armatureObject.transform.rotation);
            retObj.name = objectName;

            Renderer[] renderers = retObj.GetComponentsInChildren<Renderer>(true);
            foreach (var renderer in renderers)
            {
                if (renderer != null)
                    renderer.enabled = false;
            }

            if (!_debugLoad)
            {
                var comps = retObj.GetComponentsInChildren<Behaviour>(true);
                var exclusionList = new string[] { "Animator", "Constraint", "Humanoid" };
                foreach (var comp in comps)
                {
                    try
                    {
                        if (comp != null)
                        {
                            var typeName = comp.GetType().Name;
                            var isExcluded = exclusionList.Any(d => typeName.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0);
                            if (!isExcluded)
                                GameObject.Destroy(comp);
                        }
                    }
                    catch (Exception ex)
                    {
                        ModLogger.LogError($"Component Destroy Error : {comp.gameObject.name} - {comp.GetType().Name} / {ex.Message}");
                    }
                }
            }
            return retObj;
        }
    }
}
