using System;

namespace VMCReplaceAvatar.Menus
{
    internal sealed class RadialDial
    {
        private double? previousAngle;

        public float Update(float value, float x, float y)
        {
            // Releasing the stick lets the user re-grip at any angle without changing the value.
            float radiusSquared = x * x + y * y;
            if (radiusSquared <= 0.04f) previousAngle = null;
            if (radiusSquared < 0.16f) return value;

            double angle = Math.Atan2(x, y);
            double delta = Math.IEEERemainder(angle - (previousAngle ?? angle), 2 * Math.PI);
            previousAngle = angle;
            return Math.Max(0f, Math.Min(1f, value + (float)(delta / (2 * Math.PI))));
        }
    }
}
