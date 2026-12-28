using Newtonsoft.Json;
using System.Collections.Generic;

namespace VMCReplaceAvatar.Configuration
{
    public sealed class HandOffset
    {
        public float X, Y, Z;
    }

    [JsonObject(MemberSerialization.OptIn)]
    public class Config
    {
        [JsonProperty] public bool DisplayUIatStartup = true;
        [JsonProperty] public bool PrioritizeFaceBlendShapeSync = true;
        [JsonProperty] public bool ControllerGestures = true;
        [JsonProperty] public bool HandMenuUseXA = false;
        [JsonProperty] public bool HandMenuConfirmOnTilt = true;
        [JsonProperty] public bool HandAdjust = false;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public HandOffset LeftHandOffsetCm = new HandOffset();
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public HandOffset RightHandOffsetCm = new HandOffset();
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public HandOffset LeftHandRotationDeg = new HandOffset();
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public HandOffset RightHandRotationDeg = new HandOffset();
        // Read old shared offsets without writing the legacy keys back to disk.
        [JsonProperty] private float HandOffsetXcm { set => LeftHandOffsetCm.X = RightHandOffsetCm.X = value; }
        [JsonProperty] private float HandOffsetYcm { set => LeftHandOffsetCm.Y = RightHandOffsetCm.Y = value; }
        [JsonProperty] private float HandOffsetZcm { set => LeftHandOffsetCm.Z = RightHandOffsetCm.Z = value; }
        [JsonProperty] public float HandMenuScale = 1f;
        [JsonProperty] public float HandMenuHoldSeconds = 0.5f;
        [JsonProperty] public bool avatarSelfScaling = false;
        internal bool MeasuringFloor;
        internal bool SelfScalingEnabled => avatarSelfScaling && !MeasuringFloor;
        [JsonProperty] public string FloorOffsetSenderAddress = "127.0.0.1";
        [JsonProperty] public int FloorOffsetPort = 39740;
        [JsonProperty] public int LightReceivePort = 39840;

        [JsonProperty] public bool UseVRCLV = false;
        [JsonProperty] public float VRCLVDirectionalMultiplier = 2.5f;
        [JsonProperty] public float SaberSourceSize = 0.15f;
        [JsonProperty] public bool EnableSaberLight = true;
        [JsonProperty] public float SaberLightRange = 1.5f;
        [JsonProperty] public float SaberLightIntensity = 2.0f;

        [JsonProperty] public List<VRMAvatarMeshSetting> vrmAvatarMeshSettings = new List<VRMAvatarMeshSetting>();
        [JsonProperty] public List<AvatarFloorOffset> avatarFloorOffsets = new List<AvatarFloorOffset>();

        [JsonProperty] public string LastSelectedAvatarPath = "";
        [JsonProperty] public List<string> avatarHistory = new List<string>();
        [JsonProperty] public List<GeneratedVrmEntry> generatedVrms = new List<GeneratedVrmEntry>();
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<string, string> blendShapeJsonByAvatar =
            new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
    }

    public class GeneratedVrmEntry
    {
        internal const int CurrentFormat = 1;
        public int formatVersion;
        public string avatarPath;
        public long avatarSize;
        public long avatarLastWriteUtcTicks;
        public string vrmFileName;
        // null uses automatic matching. An empty list deliberately clears all clips.
        public List<AvatarExpressionBinding> expressions;

        internal bool Matches(System.IO.FileInfo avatar)
        {
            return formatVersion == CurrentFormat &&
                string.Equals(avatarPath, avatar.FullName, System.StringComparison.OrdinalIgnoreCase) &&
                avatarSize == avatar.Length && avatarLastWriteUtcTicks == avatar.LastWriteTimeUtc.Ticks;
        }
    }

    public class AvatarExpressionBinding
    {
        public string expression;
        public string mesh;
        public string shape;
        public float weight = 1f;

        public AvatarExpressionBinding Copy() => (AvatarExpressionBinding)MemberwiseClone();
    }

    public class VRMAvatarMeshSetting
    {
        [JsonProperty] public string avatarName;
        [JsonProperty] public bool ignoreSyncInitialValue;
        [JsonProperty] public List<MeshSetting> meshSettings = new List<MeshSetting>();
    }

    public class MeshSetting
    {
        [JsonProperty] public string meshName;
        [JsonProperty] public bool isSync = false;
    }

    public class AvatarFloorOffset
    {
        [JsonProperty] public string avatarName;
        // A saved zero is valid. An absent offset needs automatic adjustment.
        [JsonProperty] public float offset = float.NaN;
        [JsonProperty] public string footwear;
        [JsonProperty] public int footwearIndex = -1;
    }
}
