using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using RetubedCoop;

static partial class Program
{
    // Speech for the test. The recordings when they were built, else something that sounds roughly like speech.
    private static float[] Talk(string who, int seconds, int seed)
    {
        var made = new List<float>();
        string file = Path.Combine("build", "Voices", who + ".zip");
        var random = new Random(seed);
        if (File.Exists(file))
        {
            using var zip = ZipFile.OpenRead(file);
            foreach (var entry in zip.Entries.Where(e => e.Name.EndsWith(".wav")).OrderBy(e => random.Next()))
            {
                using var memory = new MemoryStream();
                using (var open = entry.Open()) open.CopyTo(memory);
                var wave = memory.ToArray();
                int rate = BitConverter.ToInt32(wave, 24), at = 12;
                while (BitConverter.ToUInt32(wave, at) != 0x61746164) at += 8 + BitConverter.ToInt32(wave, at + 4);
                int samples = Math.Min(wave.Length - at - 8, BitConverter.ToInt32(wave, at + 4)) / 2;
                for (double i = 0; i < samples - 1; i += rate / 16000.0)
                    made.Add(BitConverter.ToInt16(wave, at + 8 + (int)i * 2) / 32768f);
                for (int i = 0; i < 3200; i++) made.Add(0);
                if (made.Count > seconds * 16000) break;
            }
        }
        double phase = 0, tone = 120 + seed * 30, low = 0;
        while (made.Count < seconds * 16000)
        {
            bool sound = random.Next(5) != 0;
            double pitch = tone * (.8 + random.NextDouble() * .5), color = 300 + random.NextDouble() * 2500;
            int length = random.Next(1200, 4000);
            for (int i = 0; i < length; i++)
            {
                phase += pitch / 16000;
                double pulse = phase % 1 < .1 ? 1 : -.1, voice = pulse * Math.Sin(2 * Math.PI * color * i / 16000) + pulse * .5;
                low += (voice - low) * .4;
                made.Add(sound ? (float)(low * .3 * Math.Sin(Math.PI * i / length)) : 0);
            }
        }
        var array = made.Take(seconds * 16000).ToArray();
        double power = Math.Sqrt(array.Average(s => (double)s * s));
        return array.Select(s => (float)(s * .08 / power)).ToArray();
    }

    // What a microphone hears of the speakers: late, dull, ringing, squeezed, and never at quite the same delay.
    private static float[] Echoes(float[] played, float loud, int delay)
    {
        var random = new Random(5);
        var ring = Enumerable.Range(0, 1600).Select(i => i == 0 ? 1 : (float)((random.NextDouble() - .5) * Math.Exp(-i / 300.0) * .35)).ToArray();
        var heard = new float[played.Length];
        float dull = 0;
        for (int i = 0; i < played.Length; i++)
        {
            int from = i - delay - (int)(80 * Math.Sin(i / 40000.0));
            float sum = 0;
            for (int k = 0; k < ring.Length && k <= from; k += k < 40 ? 1 : 3) sum += played[from - k] * ring[k];
            dull += ((float)Math.Tanh(sum * 3) / 3 - dull) * .6f;
            heard[i] = dull * loud;
        }
        return heard;
    }

    private static void CleanVoice()
    {
        const int Seconds = 60, N = VoicePacket.Samples;
        var far = Talk("timmy-1", Seconds, 1);
        var own = Talk("breaker-1", Seconds, 2);
        // The other player speaks from 0 to 40, this one from 20 to 60.
        for (int i = 0; i < own.Length; i++) { if (i < 20 * 16000) own[i] = 0; if (i > 40 * 16000) far[i] = 0; }
        var random = new Random(3);
        var fan = new float[own.Length];
        float hum = 0;
        for (int i = 0; i < fan.Length; i++) { hum += ((float)random.NextDouble() - .5f - hum) * .3f; fan[i] = hum * .012f; }

        (double Db, int Sent, double Level)[] Run(float loud, bool noisy, bool clean, out VoiceCleaner cleaner)
        {
            cleaner = new VoiceCleaner();
            var gate = new VoiceGate();
            var echo = Echoes(far, loud, 2880);
            var sums = new (double In, double Out, double Want, double Both, int Sent, int Frames)[3];
            var mic = new float[N]; var spoken = new float[N];
            for (int f = 0; (f + 1) * N <= own.Length; f++)
            {
                for (int i = 0; i < N; i++) { int k = f * N + i; mic[i] = own[k] + echo[k] + (noisy ? fan[k] : 0); spoken[i] = far[k]; }
                double input = mic.Sum(s => (double)s * s);
                if (clean) cleaner.Clean(mic, spoken);
                bool open = gate.Hear(VoiceStream.Loudness(mic), clean && VoiceStream.Loudness(spoken) > .004f, cleaner.Echo);
                int second = f / 50, part = second < 20 ? 0 : second < 40 ? 1 : 2;
                // It learns in the first five seconds.
                if (second < 5) continue;
                ref var s = ref sums[part];
                s.In += input; s.Frames++; if (open) s.Sent++;
                for (int i = 0; i < N; i++)
                {
                    int k = f * N + i - (clean ? 160 : 0);
                    s.Out += mic[i] * mic[i]; s.Want += own[k] * own[k]; s.Both += own[k] * mic[i];
                }
            }
            return sums.Select(s => (10 * Math.Log10(s.Out / s.In + 1e-9), s.Sent * 100 / s.Frames, s.Want > 0 ? s.Both / s.Want : 0)).ToArray();
        }

        foreach (var (name, loud, noisy) in new[] { ("loud echo", .5f, false), ("soft echo", .12f, false), ("loud echo and a fan", .5f, true), ("earphones", 0f, false), ("earphones and a fan", 0f, true) })
        {
            var was = Run(loud, noisy, false, out _);
            var now = Run(loud, noisy, true, out var cleaner);
            Console.WriteLine($"{name}: only the other speaks {now[0].Db:F1} dB, sent {was[0].Sent}% to {now[0].Sent}%. Both: own voice kept {now[1].Level:P0}, sent {was[1].Sent}% to {now[1].Sent}%. Alone: kept {now[2].Level:P0}, sent {was[2].Sent}% to {now[2].Sent}%. Delay {cleaner.DelayMs}, alike {cleaner.Likeness:F2}");
            if (loud > 0) Check(now[0].Db < -15 && now[0].Sent <= 5, name + ": the echo stays");
            else Check(now[1].Level > .95, name + ": takes the own voice for an echo");
            Check(now[2].Level > .85 && now[2].Sent > was[2].Sent * .85, name + ": the own voice suffers alone");
            Check(now[1].Level > (loud > .2f ? .5 : .7) && now[1].Sent > 45, name + ": the own voice is lost when both speak");
        }

        // The speakers' sound as the game writes it: 48000 a second in two channels, in blocks.
        var sound = new SpeakerSound();
        var block = new float[2048];
        for (int b = 0; b < 47; b++)
        {
            for (int i = 0; i < 1024; i++) block[i * 2] = block[i * 2 + 1] = (float)Math.Sin(2 * Math.PI * 440 * (b * 1024 + i) / 48000);
            sound.Write(block, 1024, 2, 48000);
        }
        var back = new float[N];
        Check(sound.Read(back, 4000), "the speakers' sound is there");
        int turns = 0;
        for (int i = 1; i < N; i++) if (back[i - 1] <= 0 && back[i] > 0) turns++;
        Check(turns >= 8 && turns <= 9 && back.Max() > .95f, $"the speakers' sound is wrong: {turns} {back.Max()}");
        Console.WriteLine("PASS echo and noise taken out of the microphone");
    }
}
