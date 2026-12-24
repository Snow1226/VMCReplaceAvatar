using System;
using System.Diagnostics;
using UnityEngine;
using VRCLightVolumes;
using VMCReplaceAvatar.Osc;
using VMCReplaceAvatar.Configuration;

namespace VMCReplaceAvatar.Lighting
{
    public class LightManager : MonoBehaviour
    {
        public Config Config;
        public ReplaceAvatar ParentClass;
        public Light LeftSaberLight;
        public Light RightSaberLight;

        private OscServer _oscServer;
        private Light _directionalLight;
        private GameObject _volumeRoot;
        private LightVolumeManager _volumeManager;
        private PointLightVolumeInstance _left, _right, _directional;
        private bool? _savedDirectionalEnabled;

        private struct Sample
        {
            public long ReceivedAt;
            public Vector3 Position;
            public Quaternion Rotation;
            public Color Color;
        }

        // The OSC server runs on a worker thread. Only touch Unity objects in Update.
        private readonly object _gate = new object();
        private Sample? _leftSample, _rightSample, _directionalSample;

        private static Sample ReadSample(OscDataHandle data)
        {
            return new Sample
            {
                ReceivedAt = Stopwatch.GetTimestamp(),
                Position = new Vector3(data.GetElementAsFloat(1), data.GetElementAsFloat(2), data.GetElementAsFloat(3)),
                Rotation = new Quaternion(data.GetElementAsFloat(4), data.GetElementAsFloat(5),
                    data.GetElementAsFloat(6), data.GetElementAsFloat(7)),
                Color = new Color(data.GetElementAsFloat(8), data.GetElementAsFloat(9),
                    data.GetElementAsFloat(10), data.GetElementAsFloat(11))
            };
        }

        private void Start()
        {
            _directionalLight = GameObject.Find("Directional Light")?.GetComponent<Light>();
            Initialize();
        }

        private Light CreateSaber(string name)
        {
            var light = new GameObject(name).AddComponent<Light>();
            light.transform.SetParent(transform, false);
            light.enabled = false;
            light.type = LightType.Point;
            light.shadows = LightShadows.Soft;
            return light;
        }

        private void CreateVolumes()
        {
            _volumeRoot = new GameObject("VRCLV");
            _volumeRoot.SetActive(false);
            _volumeRoot.transform.SetParent(transform, false);
            _volumeManager = _volumeRoot.AddComponent<LightVolumeManager>();
            _volumeManager.Clustering = false;
        }

        private static PointLightVolumeInstance CreateVolume(LightVolumeManager manager, string name)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(manager.transform, false);
            var volume = obj.AddComponent<PointLightVolumeInstance>();
            volume.LightVolumeManager = manager;
            volume.IsDynamic = true;
            return volume;
        }

        private void Update()
        {
            Sample? left, right;
            Sample? directional;
            lock (_gate)
            {
                left = _leftSample;
                right = _rightSample;
                directional = _directionalSample;
            }

            if (Config.UseVRCLV && !_volumeRoot) CreateVolumes();

            long now = Stopwatch.GetTimestamp();
            UpdateDirectional(directional, now);
            UpdateSaber("LeftSaber", ref LeftSaberLight, ref _left, left, now);
            UpdateSaber("RightSaber", ref RightSaberLight, ref _right, right, now);
            if (_volumeRoot && _volumeRoot.activeSelf != Config.UseVRCLV) _volumeRoot.SetActive(Config.UseVRCLV);
        }

        private static bool IsRecent(Sample? sample, long now) =>
            sample.HasValue && now - sample.Value.ReceivedAt < 10L * Stopwatch.Frequency;

        private void RestoreDirectional()
        {
            if (_directional && _directional.gameObject.activeSelf) _directional.gameObject.SetActive(false);
            if (_directionalLight && _savedDirectionalEnabled.HasValue)
                _directionalLight.enabled = _savedDirectionalEnabled.Value;
            _savedDirectionalEnabled = null;
        }

        private void UpdateDirectional(Sample? latest, long now)
        {
            bool receiving = IsRecent(latest, now);
            if (!Config.UseVRCLV || !receiving)
            {
                RestoreDirectional();
                if (receiving && _directionalLight) _directionalLight.color = latest.Value.Color;
                return;
            }

            if (_directionalLight)
            {
                if (!_savedDirectionalEnabled.HasValue) _savedDirectionalEnabled = _directionalLight.enabled;
                if (_directionalLight.enabled) _directionalLight.enabled = false;
                if (_savedDirectionalEnabled == false) return;
            }
            if (!_directional) _directional = CreateVolume(_volumeManager, "Directional");
            if (!_directional.gameObject.activeSelf) _directional.gameObject.SetActive(true);

            var rotation = latest.Value.Rotation;
            float norm = Quaternion.Dot(rotation, rotation);
            var forward = norm > 1e-8f && !float.IsInfinity(norm)
                ? rotation.normalized * Vector3.forward
                : (_directionalLight ? _directionalLight.transform.forward : Vector3.forward);

            // Approximate parallel rays and compensate for attenuation at torso height.
            const float distance = 30f, radius = 3f;
            const float gain = (1f + distance * distance / (radius * radius)) / (2f * Mathf.PI);
            _directional.transform.localPosition = Vector3.up * 1.2f - forward * distance;
            _directional.SetLightSourceSize(radius);
            float intensity = _directionalLight ? _directionalLight.intensity : 1f;
            _directional.SetColorAndIntensity(latest.Value.Color, gain * intensity * Config.VRCLVDirectionalMultiplier);
        }

        private void UpdateSaber(string name, ref Light light, ref PointLightVolumeInstance volume,
            Sample? latest, long now)
        {
            bool active = Config.EnableSaberLight && IsRecent(latest, now);
            bool standard = active && !Config.UseVRCLV;
            bool useVolume = active && Config.UseVRCLV;

            if (standard && !light)
            {
                light = CreateSaber(name + "Light");
                ApplyLightData(light);
            }
            if (useVolume && !volume) volume = CreateVolume(_volumeManager, name);
            if (light && light.enabled != standard) light.enabled = standard;
            if (volume && volume.gameObject.activeSelf != useVolume) volume.gameObject.SetActive(useVolume);
            if (!active) return;

            var sample = latest.Value;
            if (useVolume)
            {
                volume.transform.localPosition = sample.Position;
                volume.SetLightSourceSize(Config.SaberSourceSize);
                volume.SetColorAndIntensity(sample.Color, Config.SaberLightIntensity);
            }
            else
            {
                light.transform.localPosition = sample.Position;
                light.transform.localRotation = sample.Rotation;
                light.color = sample.Color;
            }
        }

        private void OnDisable()
        {
            RestoreDirectional();
            if (_volumeRoot) _volumeRoot.SetActive(false);
            if (LeftSaberLight) LeftSaberLight.enabled = false;
            if (RightSaberLight) RightSaberLight.enabled = false;
        }

        private void OnDestroy() => OscServerFinalized();

        public void SetLightData()
        {
            ApplyLightData(LeftSaberLight);
            ApplyLightData(RightSaberLight);
        }

        private void ApplyLightData(Light light)
        {
            if (!light) return;
            light.range = Config.SaberLightRange;
            light.intensity = Config.SaberLightIntensity;
        }

        public void Initialize()
        {
            if (Config == null || _oscServer != null) return;
            try
            {
                _oscServer = new OscServer(Config.LightReceivePort);
                var dispatcher = _oscServer.MessageDispatcher;
                dispatcher.AddCallback("/VMC/Ext/DirectionalLight", (address, data) =>
                {
                    lock (_gate) _directionalSample = ReadSample(data);
                });
                dispatcher.AddCallback("/VMC/Ext/LeftSaber", (address, data) =>
                {
                    lock (_gate) _leftSample = ReadSample(data);
                });
                dispatcher.AddCallback("/VMC/Ext/RightSaber", (address, data) =>
                {
                    lock (_gate) _rightSample = ReadSample(data);
                });
            }
            catch (Exception e)
            {
                OscServerFinalized();
                if (ParentClass != null)
                    ParentClass.ModLogger.LogError($"Failed to initialize OscServer: {e.Message}");
            }
        }

        public void OscServerFinalized()
        {
            _oscServer?.Dispose();
            _oscServer = null;
            lock (_gate) _leftSample = _rightSample = _directionalSample = null;
        }
    }
}
