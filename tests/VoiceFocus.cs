using System;
using RetubedCoop;

static partial class Program
{
    static void VoiceFocus()
    {
        var gate = new VoiceFocusGate();
        long now = 0;
        bool Talk(bool held) => gate.CanSpeak(true, true, held, now += 20);
        Check(gate.CanListen(true) && !Talk(true), "held button on scene load cannot open microphone");
        Check(!Talk(false) && Talk(true) && Talk(true), "fresh press permits ongoing speech");
        gate.SetFocused(false);
        Check(!gate.CanListen(true) && !Talk(true) && !Talk(false), "background input ignored");
        gate.SetPaused(true);
        gate.SetFocused(true);
        Check(!gate.CanListen(true) && !Talk(false), "focus cannot override pause");
        gate.SetPaused(false);
        Check(gate.CanListen(true) && !Talk(true) && !Talk(false) && Talk(true), "fresh press after pause");
        gate.SetPaused(true);
        gate.SetFocused(false);
        gate.SetPaused(false);
        Check(!gate.CanListen(true) && !Talk(false), "resume cannot override lost focus");
        gate.SetFocused(true);
        Check(!Talk(true) && !Talk(false) && Talk(true), "fresh press after lost focus");
        Check(!gate.CanSpeak(false, true, true, now) && !Talk(true), "focus polling fallback");
        Check(!Talk(false) && Talk(true) && !gate.CanSpeak(true, false, true, now) && !Talk(true),
            "held button after eligibility loss stays muted");

        Check(!Talk(false) && Talk(true) && !gate.CanListen(false) && gate.CanListen(true) &&
            !Talk(true) && !Talk(false) && Talk(true), "receive-only focus loss cancels armed microphone");
        now += VoiceFocusGate.InputTimeoutMs - 1;
        Check(gate.CanSpeak(true, true, true, now), "ordinary input delay preserves ongoing speech");
        now += VoiceFocusGate.InputTimeoutMs;
        Check(!gate.CanSpeak(true, true, true, now) && !Talk(true) && !Talk(false) && Talk(true),
            "stalled input discards held PTT until release and fresh press");
        Check(!Talk(false), "release before stalled input");
        now += VoiceFocusGate.InputTimeoutMs;
        Check(!Talk(true) && !Talk(false) && Talk(true), "old release cannot authorize speech after input gap");

        var pcm = new float[VoicePacket.Samples];
        for (int i = 0; i < pcm.Length; i++)
            pcm[i] = .2f * (float)Math.Sin(2 * Math.PI * 500 * i / VoicePacket.Rate);
        var bytes = new VoiceEncoder().Encode(pcm);
        var stream = new VoiceStream();
        stream.Insert(1, bytes, 0, 0);
        stream.Insert(2, bytes, 0, 20);
        stream.Update(60);
        Check(stream.Decoded == 1, "voice buffered at suspension");
        stream.Reset();
        stream.Update(80);
        stream.Read(pcm);
        Check(stream.Decoded == 1 && Array.TrueForAll(pcm, sample => sample == 0),
            "suspension clears queued PCM and encoded packets");
        Console.WriteLine("PASS push-to-talk focus, pause, release and playback reset");
    }
}
