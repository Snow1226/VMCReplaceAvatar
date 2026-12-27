using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace VMCReplaceAvatar.Configuration
{
    internal static class ConfigStore
    {
        internal static readonly string FilePath = Path.Combine(
            Path.GetDirectoryName(typeof(ConfigStore).Assembly.Location), "VMCReplaceAvatar.json");

        internal static Config Load()
        {
            if (!File.Exists(FilePath))
            {
                var defaults = new Config();
                Save(defaults);
                return defaults;
            }

            var config = JsonConvert.DeserializeObject<Config>(File.ReadAllText(FilePath)) ?? new Config();
            if (config.vrmAvatarMeshSettings == null)
                config.vrmAvatarMeshSettings = new List<VRMAvatarMeshSetting>();
            config.vrmAvatarMeshSettings.RemoveAll(x => x == null);
            if (config.avatarHistory == null) config.avatarHistory = new List<string>();
            return config;
        }

        internal static void Save(Config config)
        {
            File.WriteAllText(FilePath, JsonConvert.SerializeObject(config, Formatting.Indented));
        }
    }
}
