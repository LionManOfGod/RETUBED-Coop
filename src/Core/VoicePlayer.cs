using System;

namespace RetubedCoop
{
    // A looping two-second sound that is written a little ahead of where it plays.
    // Unity asks a streamed clip for a quarter of a second at a time, more than ever
    // waits in the VoiceStream, so half of the speech used to be lost.
    public sealed class VoicePlayer
    {
        public const int Length = VoicePacket.Rate * 2;
        private const int Lead = VoicePacket.Rate * 9 / 100, Least = VoicePacket.Rate / 50, Most = VoicePacket.Rate / 4;
        public readonly float[] Sound = new float[Length];
        private readonly float[] piece = new float[VoicePacket.Samples];
        private int write, dirty;
        private float first, second;
        public int Skips { get; private set; }

        private static int Wrap(int at) => (at % Length + Length) % Length;

        // Moves decoded speech into the loop. True when the loop changed. Muffle 0 is
        // clear, 1 is behind a thick wall.
        public bool Fill(VoiceStream stream, int playing, float muffle)
        {
            bool changed = dirty > 0;
            if (dirty > 0)
            {
                // What was heard must not come round again.
                for (int i = Length / 2; i > Least; i--) Sound[Wrap(playing - i)] = 0;
                dirty--;
            }
            while (stream.Queued >= piece.Length)
            {
                stream.Read(piece);
                int ahead = Wrap(write - playing);
                if (ahead < Least || ahead > Most)
                {
                    if (ahead <= Most * 2) Skips++;
                    // Everything not heard yet goes, or it would play over the new start.
                    if (ahead > Most) for (int i = 0; i < Length / 2; i++) Sound[Wrap(playing + Least + i)] = 0;
                    write = Wrap(playing + Lead);
                }
                float share = muffle < .01f ? 1 : 1 - (float)Math.Exp(-2 * Math.PI * Cutoff(muffle) / VoicePacket.Rate);
                for (int i = 0; i < piece.Length; i++)
                {
                    first += (piece[i] - first) * share;
                    second += (first - second) * share;
                    Sound[Wrap(write + i)] = second;
                }
                write = Wrap(write + piece.Length);
                // Long enough for the whole loop to be cleaned after the last word.
                dirty = 400;
                changed = true;
            }
            return changed;
        }

        // From the top of what the microphone picks up down to a mumble.
        internal static float Cutoff(float muffle) => 8000 * (float)Math.Pow(800 / 8000.0, Math.Min(1, muffle));
    }
}
