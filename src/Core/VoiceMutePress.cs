namespace RetubedCoop
{
    internal sealed class VoiceMutePress
    {
        private ulong target;
        private bool armed;

        // Require a release on the same target before accepting a new press.
        internal bool Toggle(ulong id, bool pressed)
        {
            bool toggle = id != 0 && id == target && armed && pressed;
            target = id;
            armed = id != 0 && !pressed;
            return toggle;
        }
    }
}
