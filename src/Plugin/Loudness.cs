using System;
using System.Linq;
using UnityEngine;

namespace RetubedCoop
{
    // People record at very different distances from their microphones, and everything is quieter
    // than the game's own voices. Brings the spoken parts to one level and holds back the peaks.
    internal static class Loudness
    {
        private const float Target = .33f, Most = 2.8f, Ceiling = .97f;

        internal static void Level(float[] samples, int rate)
        {
            int part = Math.Max(1, rate / 20);
            var parts = Enumerable.Range(0, (samples.Length + part - 1) / part).Select(p =>
            {
                double sum = 0;
                int from = p * part, to = Math.Min(samples.Length, from + part);
                for (int i = from; i < to; i++) sum += samples[i] * samples[i];
                return Math.Sqrt(sum / (to - from));
            }).OrderBy(l => l).ToArray();
            // Pauses do not count.
            float speech = (float)parts.Skip(parts.Length * 7 / 10).Average();
            if (speech < .003f) return;
            float gain = Mathf.Clamp(Target / speech, 1, Most);
            // A peak lowers what is around it, a few milliseconds ahead and slower afterwards.
            int ahead = Math.Max(1, rate / 200);
            float release = Mathf.Exp(-1f / (rate * .08f)), attack = Mathf.Exp(-3f / ahead), held = 1;
            var give = new float[samples.Length];
            for (int i = 0; i < samples.Length; i++)
            {
                float need = Math.Min(1, Ceiling / Math.Max(1e-6f, Math.Abs(samples[i]) * gain));
                held = need < held ? need : 1 - (1 - held) * release;
                give[i] = Math.Min(need, held);
            }
            for (int i = samples.Length - 2; i >= 0; i--) give[i] = Math.Min(give[i], 1 - (1 - give[i + 1]) * attack);
            for (int i = 0; i < samples.Length; i++) samples[i] = Mathf.Clamp(samples[i] * gain * give[i], -1, 1);
        }
    }
}
