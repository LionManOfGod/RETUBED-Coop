using System;

namespace RetubedCoop
{
    public static class VoicePacket
    {
        public const int Rate = 16000, Samples = 320, Milliseconds = 20;
        public const int Payload = 60, Offset = 40, Size = Offset + Payload;
        private const float Full = 1.5f, Close = 25, Afar = 120, Faint = .07f, Faintest = .04f;

        // Voices reach everybody in the room. Loudness makes the far ones faint.
        public static bool Audible(TrackedPose a, TrackedPose b) => a.IsValid && b.IsValid;

        // Full beside a player, a murmur at 25 m, and never quite silent on the whole map.
        public static float Loudness(float metres)
        {
            if (metres <= Full) return 1;
            if (metres < Close) return Faint + (1 - Faint) * (float)Math.Pow((Close - metres) / (Close - Full), 1.3);
            return metres >= Afar ? Faintest : Faint + (Faintest - Faint) * (metres - Close) / (Afar - Close);
        }

        internal static void Encode(byte[] buffer, byte[] session, uint room, ulong player,
            uint sequence, uint time, byte[] audio)
        {
            PosePacket.WriteHeader(buffer, session, room, 7, player);
            PosePacket.Write(buffer, 32, sequence);
            PosePacket.Write(buffer, 36, time);
            Buffer.BlockCopy(audio, 0, buffer, Offset, Payload);
        }
    }

    internal sealed class VoiceWindow
    {
        private uint newest, seen;
        internal uint Newest => newest;
        private long refill;
        private int credits = 8;

        public bool Accept(uint sequence, long now)
        {
            int delta = unchecked((int)(sequence - newest));
            if (seen != 0 && (delta <= -32 || (delta <= 0 && (seen & (1u << -delta)) != 0))) return false;
            long ticks = (now - refill) / VoicePacket.Milliseconds;
            if (ticks > 0)
            {
                credits = (int)Math.Min(8, credits + ticks);
                refill += ticks * VoicePacket.Milliseconds;
            }
            if (credits == 0) return false;
            credits--;
            if (seen == 0 || delta > 0)
            {
                seen = delta >= 32 ? 1 : (seen << delta) | 1;
                newest = sequence;
            }
            else seen |= 1u << -delta;
            return true;
        }
    }
}
