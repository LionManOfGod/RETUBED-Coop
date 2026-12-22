namespace RetubedCoop
{
    // Independent Unity callbacks can arrive in either order. Only an
    // observed release while input is available can arm push-to-talk.
    internal sealed class VoiceFocusGate
    {
        private bool focused = true, paused, armed;
        private long lastInput;
        // Do not trust the previous button state after a half-second without
        // sampling input. Unity can stall or skip updates without a pause event.
        internal const int InputTimeoutMs = 500;
        internal void Disarm() => armed = false;

        // A scene swap preserves app state but never a release, held press or
        // input timestamp from the outgoing microphone.
        internal VoiceFocusGate Replacement()
        {
            Disarm();
            return new VoiceFocusGate { focused = this.focused, paused = this.paused };
        }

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

        internal bool CanListen(bool appFocused)
        {
            // A receive callback can observe lost focus between input updates.
            if (focused && !paused && appFocused) return true;
            Disarm();
            return false;
        }

        internal bool CanSpeak(bool appFocused, bool eligible, bool pressed, long now)
        {
            if (now < lastInput || now - lastInput >= InputTimeoutMs) Disarm();
            lastInput = now;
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
