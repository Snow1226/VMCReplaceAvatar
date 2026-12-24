namespace VMCReplaceAvatar.Menus
{
    // One confirmation per outward motion, even if the selected page changes.
    internal sealed class TiltConfirmation
    {
        private const float Center = 0.25f * 0.25f;
        private const float FullTilt = 0.95f * 0.95f;
        private bool ready;

        internal void Reset(float magnitudeSquared) => ready = magnitudeSquared <= Center;

        internal bool Push(float magnitudeSquared)
        {
            if (magnitudeSquared <= Center) ready = true;
            if (!ready || !(magnitudeSquared >= FullTilt)) return false;
            ready = false;
            return true;
        }
    }
}
