using System;

namespace RetubedCoop
{
    // Takes the sound of the headset's speakers and steady noise out of the microphone. It compares how loud each band is in
    // both and turns down what comes from the speakers. It works on loudness and not on the waves themselves, because a wireless
    // headset squeezes the sound twice and its delay wanders. Without an echo, for one with earphones, nothing is turned down.
    public sealed class VoiceCleaner
    {
        private const int Hop = VoicePacket.Samples / 2, Window = Hop * 2, Size = 512, Bins = Size / 2 + 1;
        private const int Bands = 32, History = 128, MostDelay = 90;
        private readonly float[] window = new float[Window], real = new float[Size], imaginary = new float[Size];
        private readonly float[] micLast = new float[Hop], farLast = new float[Hop], tail = new float[Hop];
        private readonly float[] cos = new float[Size / 2], sin = new float[Size / 2];
        private readonly int[] reversed = new int[Size], bandOf = new int[Bins];
        private readonly float[] near = new float[Bands], gain = new float[Bands], echo = new float[Bands], path = new float[Bands];
        private readonly float[] noise = new float[Bands], smooth = new float[Bands], lowest = new float[Bands], width = new float[Bands];
        private readonly float[,] far = new float[History, Bands], farShape = new float[History, Bands];
        private readonly float[] nearMean = new float[Bands], farMean = new float[Bands], shape = new float[Bands];
        private readonly float[] together = new float[MostDelay], farPower = new float[MostDelay];
        private float nearPower;
        private int at, hops, silent = MostDelay, delay = -1, better, candidate = -1;

        // How long the sound takes from the game to the microphone. -1 while no echo is known.
        public int DelayMs => delay < 0 ? -1 : delay * 10;
        // How alike the microphone and the speakers are, up to 1.
        public float Likeness { get; private set; }
        // The part of the last frame that came from the speakers, 0 to 1.
        public float Echo { get; private set; }
        // Whether the speakers played anything that could be heard.
        public bool Playing { get; private set; }

        public VoiceCleaner()
        {
            for (int i = 0; i < Window; i++) window[i] = (float)Math.Sin(Math.PI * (i + .5) / Window);
            for (int i = 0; i < Size / 2; i++) { cos[i] = (float)Math.Cos(2 * Math.PI * i / Size); sin[i] = (float)-Math.Sin(2 * Math.PI * i / Size); }
            for (int i = 0, j = 0; i < Size; i++)
            {
                reversed[i] = j;
                int bit = Size >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j |= bit;
            }
            for (int i = 0; i < Bins; i++)
            {
                // Narrow bands where speech has most of its sound, wide ones above.
                double share = Math.Log(1 + i / 24.0) / Math.Log(1 + (Bins - 1) / 24.0);
                bandOf[i] = Math.Min(Bands - 1, (int)(share * Bands));
                width[bandOf[i]]++;
            }
            for (int b = 0; b < Bands; b++) { gain[b] = 1; lowest[b] = float.MaxValue; }
        }

        // One frame of the microphone, cleaned in place. The other is what the speakers played at that time, or null.
        // The result comes 10 ms later.
        public void Clean(float[] mic, float[] speakers)
        {
            float before = 0, from = 0;
            Playing = false;
            for (int part = 0; part < 2; part++)
            {
                Turn(speakers, part * Hop, farLast);
                Remember();
                Turn(mic, part * Hop, micLast);
                Measure(near);
                // Silence tells nothing about the delay.
                if (silent < MostDelay) Compare();
                Weigh(ref before, ref from);
                Back(mic, part * Hop);
                at = (at + 1) % History;
                hops++;
            }
            Echo = before > 0 ? Math.Min(1, from / before) : 0;
        }

        private void Turn(float[] sound, int start, float[] last)
        {
            Array.Clear(real, 0, Size);
            Array.Clear(imaginary, 0, Size);
            for (int i = 0; i < Hop; i++)
            {
                float now = sound == null ? 0 : sound[start + i];
                real[i] = last[i] * window[i];
                real[Hop + i] = now * window[Hop + i];
                last[i] = now;
            }
            Transform();
        }

        private void Transform()
        {
            for (int i = 0; i < Size; i++)
            {
                int j = reversed[i];
                if (j <= i) continue;
                (real[i], real[j]) = (real[j], real[i]);
                (imaginary[i], imaginary[j]) = (imaginary[j], imaginary[i]);
            }
            for (int half = 1; half < Size; half <<= 1)
                for (int start = 0; start < Size; start += half * 2)
                    for (int k = 0, step = Size / (half * 2); k < half; k++)
                    {
                        int a = start + k, b = a + half;
                        float c = cos[k * step], s = sin[k * step];
                        float r = real[b] * c - imaginary[b] * s, m = real[b] * s + imaginary[b] * c;
                        real[b] = real[a] - r; imaginary[b] = imaginary[a] - m;
                        real[a] += r; imaginary[a] += m;
                    }
        }

        private void Measure(float[] bands)
        {
            Array.Clear(bands, 0, Bands);
            for (int i = 0; i < Bins; i++) bands[bandOf[i]] += real[i] * real[i] + imaginary[i] * imaginary[i];
            for (int b = 0; b < Bands; b++) bands[b] /= width[b];
        }

        // The shape is how far each band is above its usual loudness. It is the same in both, however the speakers sound.
        private static float Above(float power, ref float mean)
        {
            float level = (float)Math.Log(power + 1e-6f);
            mean += (level - mean) * .02f;
            return level - mean;
        }

        private void Remember()
        {
            Measure(shape);
            float all = 0;
            for (int b = 0; b < Bands; b++)
            {
                far[at, b] = shape[b];
                all += shape[b] * width[b];
                farShape[at, b] = Above(shape[b], ref farMean[b]);
            }
            if (all > .02f) { Playing = true; silent = 0; } else silent++;
        }

        // Finds the delay at which the microphone follows the speakers best.
        private void Compare()
        {
            const float Keep = .985f;
            float mine = 0;
            for (int b = 2; b < Bands; b++) { shape[b] = Above(near[b], ref nearMean[b]); mine += shape[b] * shape[b]; }
            nearPower = nearPower * Keep + mine;
            int best = 0;
            float most = -1;
            for (int d = 0; d < MostDelay; d++)
            {
                int then = (at - d + History) % History;
                float both = 0, theirs = 0;
                for (int b = 2; b < Bands; b++) { float f = farShape[then, b]; both += f * shape[b]; theirs += f * f; }
                together[d] = together[d] * Keep + both;
                farPower[d] = farPower[d] * Keep + theirs;
                float alike = Alike(d);
                if (alike > most) { most = alike; best = d; }
            }
            Likeness = delay < 0 ? most : Alike(delay);
            if (hops < 60) return;
            if (delay >= 0 && Math.Abs(best - delay) <= 1) { better = 0; if (best != delay && most > Likeness + .01f) delay = best; return; }
            // A new delay has to stay the best one for a while.
            // Two unrelated voices can share a rhythm across many delays. Require a distinct peak
            // before learning an echo path, or it can suppress the local speaker through headphones.
            if (delay < 0)
                for (int d = 0; d < MostDelay; d++)
                    if (Math.Abs(d - best) > 3 && Alike(d) > most - .10f) { better = 0; return; }
            if (most < .5f || delay >= 0 && most < Likeness + .08f) { better = 0; return; }
            if (Math.Abs(best - candidate) > 1) better = 0;
            candidate = best;
            // Very long delays are more likely to line up unrelated syllables.
            if (++better < (delay < 0 && best >= 35 ? 75 : 25)) return;
            better = 0;
            if (delay < 0) Array.Clear(path, 0, Bands);
            delay = best;
        }

        private float Alike(int d) => (float)(together[d] / Math.Sqrt((double)nearPower * farPower[d] + 1e-3));

        private void Weigh(ref float before, ref float from)
        {
            bool sure = delay >= 0 && Likeness > .4f;
            for (int b = 0; b < Bands; b++)
            {
                // Rooms ring a little, and the delay is never exact.
                float loud = 0;
                if (delay >= 0) for (int d = Math.Max(0, delay - 1); d <= delay + 2; d++) loud = Math.Max(loud, far[(at - d + History) % History, b]);
                float comes = loud * path[b];
                echo[b] = Math.Max(comes, echo[b] * .75f);
                if (loud > .002f)
                {
                    // How much of the speakers reaches the microphone. Down at once, and up only while the two are alike,
                    // so that this player's own voice is not taken for an echo.
                    float share = Math.Max(0, near[b] - noise[b]) / loud;
                    if (path[b] == 0) { if (sure) path[b] = share * .5f; }
                    else if (share > path[b]) { if (sure) path[b] *= share > path[b] * 30 ? 1.01f : 1 + .09f * Math.Min(1, Likeness); }
                    else path[b] *= .955f;
                    path[b] = Math.Min(path[b], 100);
                }

                // Steady noise is what stays when nobody speaks.
                smooth[b] += (near[b] - smooth[b]) * .15f;
                lowest[b] = Math.Min(lowest[b], smooth[b]);
                if (hops < 30) noise[b] = lowest[b];
                else noise[b] = smooth[b] < noise[b] ? noise[b] + (smooth[b] - noise[b]) * .3f : Math.Min(smooth[b], noise[b] * 1.004f + 1e-9f);

                float power = near[b] + 1e-9f;
                float quiet = Math.Max(.25f, 1 - 2.2f * noise[b] / power);
                float own = Math.Max(.004f, 1 - 5 * echo[b] / power);
                float wish = (float)Math.Sqrt(quiet * own);
                gain[b] += (wish - gain[b]) * (wish < gain[b] ? .7f : .5f);
                // The low hum below speech says nothing about who speaks.
                if (b < 2) continue;
                before += power * width[b];
                from += Math.Min(power, echo[b] * 1.6f) * width[b];
            }
        }

        private void Back(float[] sound, int start)
        {
            for (int i = 0; i < Bins; i++)
            {
                int b = bandOf[i];
                float g = b > 0 && b < Bands - 1 ? (gain[b - 1] + gain[b] * 2 + gain[b + 1]) / 4 : gain[b];
                g = Math.Min(g, gain[b] * 1.5f);
                real[i] *= g;
                imaginary[i] *= -g;
                if (i == 0 || i == Size / 2) continue;
                real[Size - i] = real[i];
                imaginary[Size - i] = -imaginary[i];
            }
            Transform();
            for (int i = 0; i < Hop; i++)
            {
                sound[start + i] = tail[i] + real[i] * window[i] / Size;
                tail[i] = real[Hop + i] * window[Hop + i] / Size;
            }
        }
    }

    // The newest seconds of what the speakers play, as one channel at the microphone's rate. The sound engine writes it on its own thread.
    public sealed class SpeakerSound
    {
        private const int Length = VoicePacket.Rate * 2;
        private readonly float[] ring = new float[Length];
        private long written;
        private double share;
        private float sum;
        private int count, wroteAt;
        private double place;
        private bool known;

        public void Write(float[] sound, int samples, int channels, int rate)
        {
            if (channels < 1 || rate < 1) return;
            lock (ring)
            {
                wroteAt = Environment.TickCount;
                double step = VoicePacket.Rate / (double)rate;
                int heard = Math.Min(2, channels);
                for (int i = 0; i < samples; i++)
                {
                    for (int c = 0; c < heard; c++) sum += sound[i * channels + c] / heard;
                    count++;
                    share += step;
                    while (share >= 1)
                    {
                        ring[written++ % Length] = count > 0 ? sum / count : 0;
                        if (share < 2) { sum = 0; count = 0; }
                        share--;
                    }
                }
            }
        }

        // What played when the microphone recorded a frame that began this many samples ago. False when nothing is known about it.
        public bool Read(float[] frame, int ago)
        {
            lock (ring)
            {
                // The sound engine rests while nothing plays.
                if (unchecked(Environment.TickCount - wroteAt) > 150) { known = false; return false; }
                double wanted = written - ago;
                // The game reads the microphone in steps, so the place moves on evenly and only leans towards what is measured.
                double next = place + frame.Length;
                place = known && Math.Abs(wanted - next) < VoicePacket.Rate * .06 ? next + (wanted - next) * .02 : wanted;
                known = true;
                long from = (long)place;
                // Sound that is not there yet is found with the delay, so it counts as silence.
                bool some = false;
                for (int i = 0; i < frame.Length; i++)
                {
                    long at = from + i;
                    bool there = at >= 0 && at < written && at >= written - Length;
                    frame[i] = there ? ring[at % Length] : 0;
                    some |= there;
                }
                return some;
            }
        }
    }
}
