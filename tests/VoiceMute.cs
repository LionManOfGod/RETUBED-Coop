using System;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void VoiceMute()
    {
        var press = new VoiceMutePress();
        Check(!press.Toggle(1, true) && !press.Toggle(1, false) && press.Toggle(1, true) &&
            !press.Toggle(1, true), "mute requires a fresh press and toggles once");
        Check(!press.Toggle(1, false) && !press.Toggle(2, true), "changing target cancels mute press");
        Check(!press.Toggle(2, false) && !press.Toggle(0, false) && !press.Toggle(2, true),
            "focus loss or moving hand away cancels mute press");

        var room = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(room, 1, bind);
        using var a = new PoseSession(room, 1, bind, host.LocalEndpoint);
        using var b = new PoseSession(room, 1, bind, host.LocalEndpoint);
        var head = new TrackedPose(0, 1, 0, 0, 0, 0, 1);
        void Pump(long now)
        {
            Thread.Sleep(15);
            host.Pump(now);
            Thread.Sleep(15);
            a.Pump(now);
            b.Pump(now);
        }
        for (uint i = 1; i <= 3; i++)
        {
            var frame = new PoseFrame(i, i * 20, head, head, head);
            host.Publish(frame);
            a.Publish(frame);
            b.Publish(frame);
            Pump(i * 20);
        }
        // A muted voice still arrives for the talking animation, at zero gain.
        int hostA = 0, hostB = 0, guestA = 0, seenByHost = 0;
        host.VoiceReceived += (id, _, _, _, _) =>
        {
            if (id == a.LocalId) seenByHost++;
            if (host.VoiceGain(id) == 0) return;
            if (id == a.LocalId) hostA++; if (id == b.LocalId) hostB++;
        };
        b.VoiceReceived += (id, _, _, _, _) => { if (id == a.LocalId && b.VoiceGain(id) > 0) guestA++; };
        var payload = new byte[VoicePacket.Payload];
        var original = host.BeginVoice();
        Check(!original.CanSpeak(true,true,false,60) && original.CanSpeak(true,true,true,61),
            "initial microphone armed");
        host.ToggleVoiceMute(a.LocalId);
        var replacement = host.BeginVoice();
        Check(!replacement.CanSpeak(true,true,true,62), "audio recreation forgets held PTT");
        replacement.SetPaused(true);
        replacement.SetFocused(false);
        var resumed = host.BeginVoice();
        replacement.SetFocused(true);
        replacement.SetPaused(false);
        Check(!resumed.CanListen(true), "callbacks to old audio instance cannot unpause replacement");
        resumed.SetFocused(true);
        Check(!resumed.CanListen(true) && !resumed.CanSpeak(true,true,false,63),
            "replacement stays paused after regaining focus");
        resumed.SetPaused(false);
        Check(resumed.CanListen(true) && !resumed.CanSpeak(true,true,true,64) &&
            !resumed.CanSpeak(true,true,false,65) && resumed.CanSpeak(true,true,true,66),
            "replacement requires a fresh press after resume");
        resumed.SetFocused(false);
        var background = host.BeginVoice();
        Check(!background.CanListen(true), "focus loss alone survives audio recreation");
        background.SetFocused(true);
        Check(host.IsVoiceMuted(a.LocalId) && !b.IsVoiceMuted(a.LocalId), "mute stays local across audio recreation");
        Check(a.SendVoice(payload, 80) && b.SendVoice(payload, 80), "two active speakers");
        Pump(80);
        Check(seenByHost == 1, "muted speech still reaches the talking animation");
        Check(hostA == 0 && hostB == 1 && guestA == 1, "host mute preserves other voices and guest relay");
        host.ToggleVoiceMute(a.LocalId);
        b.ToggleVoiceMute(a.LocalId);
        Check(a.SendVoice(payload, 100), "transmitter unaffected by listener mute");
        Pump(100);
        Check(hostA == 1 && guestA == 1, "host unmute and guest mute are independent");
        host.StepVoiceVolume(a.LocalId, 1);
        Check(host.VoiceVolume(a.LocalId) == 125 && host.VoiceGain(a.LocalId) == 1.25f && host.VoiceVolume(b.LocalId) == 100 &&
            a.VoiceVolume(b.LocalId) == 100, "volume belongs to one listener and one speaker");
        host.StepVoiceVolume(a.LocalId, 9);
        Check(host.VoiceVolume(a.LocalId) == 200, "volume stops at 200");
        host.StepVoiceVolume(a.LocalId, -20);
        Check(host.VoiceVolume(a.LocalId) == 0 && host.VoiceGain(a.LocalId) == 0, "volume stops at zero");

        var encoder = new VoiceEncoder();
        var tone = new float[VoicePacket.Samples];
        for (int i = 0; i < tone.Length; i++) tone[i] = .2f * (float)Math.Sin(2 * Math.PI * 400 * i / VoicePacket.Rate);
        float Peak(float gain, out float level)
        {
            var stream = new VoiceStream { Gain = gain };
            var heard = new float[VoicePacket.Samples];
            for (uint i = 0; i < 12; i++) { stream.Insert(i, encoder.Encode(tone), 0, i * 20); stream.Update(i * 20); if (i < 11) stream.Read(heard); }
            level = stream.Level;
            float peak = 0;
            foreach (float sample in heard) peak = Math.Max(peak, sample);
            return peak;
        }
        float full = Peak(1, out float open), half = Peak(.5f, out _), none = Peak(0, out float shut);
        Check(full > .1f && Math.Abs(half / full - .5f) < .1f && none == 0, "gain scales playback " + full + " " + half);
        float twice = Peak(VoiceStream.Boost, out _), most = Peak(VoiceStream.Boost * 4, out _);
        Check(Math.Abs(twice / full - 2) < .2f && most > .5f && most < .7f, "voices are boosted and never cut off " + twice + " " + most);
        var gate = new VoiceGate();
        for (int i = 0; i < 100; i++) gate.Hear(.0005f);
        Check(gate.Hear(.004f), "quiet speech opens a quiet microphone");
        int still = 0;
        for (int i = 0; i < 1000; i++) if (gate.Hear(i % 25 < 20 ? .02f : .001f)) still++;
        Check(still == 800, "a long sentence stays open " + still);
        for (int i = 0; i < 1500; i++) gate.Hear(.004f);
        Check(!gate.Hear(.004f) && gate.Hear(.012f), "a fan does not keep it open " + gate.Threshold);
        Check(open > .08f && Math.Abs(open - shut) < .03f, "a muted voice keeps its loudness " + open + " " + shut);
        Console.WriteLine("PASS local per-player voice mute, fresh press and relay independence");
    }
}
