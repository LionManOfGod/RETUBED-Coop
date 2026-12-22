using System;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void VoiceReconnect()
    {
        var room = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(room, 1, bind) { CampaignEnabled = true };
        using var guest = new PoseSession(room, 1, bind, host.LocalEndpoint) { CampaignEnabled = true };
        static void Pump(PoseSession peer, long now)
        {
            Thread.Sleep(15);
            peer.Pump(now);
        }
        var gate = host.BeginVoice();
        bool Talk(bool pressed, long now) => host.CanCaptureVoice(gate, true, true, pressed, now);
        Check(!Talk(false, 1), "no listeners cannot arm PTT");
        guest.Publish(Frame(1, 10));
        Pump(host, 20);
        host.Publish(Frame(1, 20));
        Check(!Talk(true, 21) && !Talk(false, 22) && Talk(true, 23), "fresh PTT with live peer");
        Check(Talk(true, 300) && Talk(true, 519) && Talk(true, 520) && !Talk(true, 521),
            "voice route freshness at 499, 500 and 501 ms");
        guest.Publish(Frame(2, 530));
        Pump(host, 530);
        Check(!Talk(true, 530) && !Talk(false, 531) && Talk(true, 532), "peer return requires release");
        Check(Talk(true, 900), "PTT remains live before next gap");
        guest.Publish(Frame(3, 1031));
        Pump(host, 1031);
        Check(!Talk(true, 1031) && !Talk(false, 1032) && Talk(true, 1033),
            "new pose cannot hide 501 ms tracking gap from input");
        host.AllowVoice = _ => false;
        Check(!Talk(true, 1040), "health restriction stops recording");
        host.AllowVoice = _ => true;
        Check(!Talk(true, 1041) && !Talk(false, 1042) && Talk(true, 1043), "fresh press after health recovery");

        int heard = 0;
        host.VoiceReceived += (_, _, _, _, _) => heard++;
        var audio = new byte[VoicePacket.Payload];
        Check(guest.SendVoice(audio, 1050), "initial audio enqueued");
        Pump(host, 1060);
        Check(heard == 1, "initial audio received");
        Pump(host, 4100);
        Check(!host.Tracks.ContainsKey(guest.LocalId), "speaker expired");
        guest.Publish(Frame(4, 4110));
        Pump(host, 4120);
        var track = host.Tracks[guest.LocalId];
        // Within the normal age window but before the first resumed pose.
        Check(guest.SendVoice(audio, 4109), "delayed old speech sent");
        Pump(host, 4130);
        Check(heard == 1 && track.Voice.Newest == 0, "old speech cannot advance replay window");
        Check(guest.SendVoice(audio, 4110), "first resumed speech sent");
        Pump(host, 4140);
        Check(heard == 2 && track.Voice.Newest == 2, "resume timestamp itself is allowed");

        using var other = new PoseSession(room, 1, bind, host.LocalEndpoint) { CampaignEnabled = true };
        other.Publish(Frame(1, 4150));
        Pump(host, 4160);
        host.StartSandbox(4, 4170);
        Pump(guest, 4180);
        Pump(other, 4180);
        host.ConfirmLayout(97);
        guest.ConfirmLayout(97);
        other.ConfirmLayout(97);
        guest.Pump(4190);
        other.Pump(4190);
        Pump(host, 4200);
        Pump(guest, 4210);
        Pump(other, 4210);
        Check(host.Playing && guest.Playing && other.Playing, "voice campaign started");
        guest.Publish(Frame(5, 4220));
        other.Publish(Frame(2, 4220));
        Pump(host, 4230);
        host.Publish(Frame(2, 4240));
        Pump(guest, 4250);
        var mic = guest.BeginVoice();
        bool Speak(bool pressed, long now) => guest.CanCaptureVoice(mic, true, true, pressed, now);
        Check(!Speak(false, 4251) && Speak(true, 4252) && Speak(true, 4600), "active host permits capture");
        other.Publish(Frame(3, 4750));
        Pump(host, 4760);
        Pump(guest, 4770);
        Check(guest.Tracks[other.LocalId].ReceivedAt == 4770 && !Speak(true, 4770),
            "fresh relayed guest cannot keep PTT open without host tracking");
        host.Publish(Frame(3, 4780));
        Pump(guest, 4790);
        Check(!Speak(true, 4790) && !Speak(false, 4791) && Speak(true, 4792), "host tracking recovery");
        guest.BeginVoice();
        Check(!Speak(true, 4793), "replaced microphone cannot capture");
        Console.WriteLine("PASS voice dropout, fresh PTT, host tracking and stale speech cutoff");
    }
}
