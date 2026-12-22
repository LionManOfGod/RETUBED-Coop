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
        int hostA = 0, hostB = 0, guestA = 0;
        host.VoiceReceived += (id, _, _, _, _) => { if (id == a.LocalId) hostA++; if (id == b.LocalId) hostB++; };
        b.VoiceReceived += (id, _, _, _, _) => { if (id == a.LocalId) guestA++; };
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
        Check(hostA == 0 && hostB == 1 && guestA == 1, "host mute preserves other voices and guest relay");
        host.ToggleVoiceMute(a.LocalId);
        b.ToggleVoiceMute(a.LocalId);
        Check(a.SendVoice(payload, 100), "transmitter unaffected by listener mute");
        Pump(100);
        Check(hostA == 1 && guestA == 1, "host unmute and guest mute are independent");
        Console.WriteLine("PASS local per-player voice mute, fresh press and relay independence");
    }
}
