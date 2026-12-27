using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace VMCReplaceAvatar.Configuration
{
    internal static class HandAdjustPreset
    {
        internal const float LimitCm = 10f;

        internal static string Encode(Config config) => JsonConvert.SerializeObject(new
        {
            config.HandAdjust, config.LeftHandOffsetCm, config.RightHandOffsetCm
        }, Formatting.Indented);

        internal static void Apply(Config config, string json)
        {
            var data = JObject.Parse(json);
            if (data["HandAdjust"]?.Type != JTokenType.Boolean)
                throw new InvalidDataException("Missing or invalid HandAdjust.");

            HandOffset ReadHand(string key)
            {
                var hand = data[key] as JObject;
                float ReadAxis(string axis)
                {
                    var token = hand?[axis];
                    if (token?.Type == JTokenType.Float || token?.Type == JTokenType.Integer)
                    {
                        float value = (float)token;
                        if (value >= -LimitCm && value <= LimitCm) return value;
                    }
                    throw new InvalidDataException($"{key}.{axis} must be between -10 and 10 cm.");
                }
                return new HandOffset { X = ReadAxis("X"), Y = ReadAxis("Y"), Z = ReadAxis("Z") };
            }

            // Validate both sides before replacing any live values.
            var left = ReadHand("LeftHandOffsetCm");
            var right = ReadHand("RightHandOffsetCm");
            config.HandAdjust = (bool)data["HandAdjust"];
            config.LeftHandOffsetCm = left;
            config.RightHandOffsetCm = right;
        }
    }
}
