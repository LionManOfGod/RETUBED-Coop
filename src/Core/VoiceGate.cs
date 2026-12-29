using System;

namespace RetubedCoop
{
    // Opens an open microphone for speech. It learns how loud the room is without anybody talking,
    // so that a quiet microphone needs no shouting and a fan does not keep a noisy one open.
    public sealed class VoiceGate
    {
        // Never harder to open than Highest, whatever the room sounds like.
        private const float Lowest = .003f, Highest = .012f, Above = 2.5f;
        private float room = Lowest / Above;
        public float Threshold => Math.Max(Lowest, Math.Min(Highest, room * Above));

        // One frame of 20 ms. True for speech. While another player's voice comes out of the speakers it takes a louder voice,
        // and a frame that is mostly echo never opens it.
        public bool Hear(float level, bool others = false, float echo = 0)
        {
            bool speech = level >= Threshold * (others ? 1.8f : 1) && echo < .7f;
            // Pauses between words bring it down at once. It climbs slowly, or a long sentence would close it.
            room = level < room ? room + (level - room) * .2f : Math.Min(level, room * 1.003f + 1e-7f);
            return speech;
        }
    }
}
