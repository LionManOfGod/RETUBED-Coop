namespace RetubedCoop
{
    // Independent Unity callbacks can arrive in either order. Only an
    // observed release while input is available can arm push-to-talk.
    internal sealed class VoiceFocusGate
    {
        private bool focused = true, paused, armed;
        internal void Disarm() => armed = false;

        internal void SetFocused(bool value)
        {
            focused = value;
            if (!focused) armed = false;
        }

        internal void SetPaused(bool value)
        {
            paused = value;
            if (paused) armed = false;
        }

        internal bool CanListen(bool appFocused) => focused && !paused && appFocused;

        internal bool CanSpeak(bool appFocused, bool eligible, bool pressed)
        {
            if (!CanListen(appFocused) || !eligible)
            {
                armed = false;
                return false;
            }
            if (!pressed) armed = true;
            return armed && pressed;
        }
    }
}
