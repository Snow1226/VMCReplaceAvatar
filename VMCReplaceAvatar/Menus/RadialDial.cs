using System;

namespace VMCReplaceAvatar.Menus
{
    internal sealed class RadialDial
    {
        private double? previousAngle;
        private float rawValue, lastOutput;

        internal static float Snap(float value)
        {
            const float tolerance = 0.02f;
            for (int i = 1; i <= 3; i++)
            {
                float mark = i * 0.25f;
                if (value >= mark - tolerance && value <= mark + tolerance) return mark;
            }
            return value;
        }

        public float Update(float value, float x, float y, bool snap)
        {
            // Releasing the stick lets the user re-grip at any angle without changing the value.
            float radiusSquared = x * x + y * y;
            if (radiusSquared <= 0.04f) previousAngle = null;
            if (radiusSquared < 0.16f) return value;

            double angle = Math.Atan2(x, y);
            // Keep accumulating unsnapped motion so even slow turns can leave a mark.
            if (!previousAngle.HasValue || value != lastOutput) rawValue = value;
            double delta = Math.IEEERemainder(angle - (previousAngle ?? angle), 2 * Math.PI);
            previousAngle = angle;
            if (delta == 0) return lastOutput = value;
            rawValue = Math.Max(0f, Math.Min(1f, rawValue + (float)(delta / (2 * Math.PI))));
            lastOutput = snap ? Snap(rawValue) : rawValue;
            return lastOutput;
        }
    }
}
