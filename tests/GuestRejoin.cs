using System;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void GuestRejoinTests()
    {
        var key = Guid.NewGuid();
        var profile = Guid.NewGuid();
        const uint build = 1234, hub = build ^ 0x434F4F50u;
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(key, hub, bind) { CampaignEnabled = true };
        host.SetProfile(Guid.NewGuid());
        PoseSession Client(Guid owner)
        {
            var peer = new PoseSession(key, hub, bind, host.LocalEndpoint) { CampaignEnabled = true };
            peer.SetProfile(owner);
            return peer;
        }

        using var original = Client(profile);
        void Pump(PoseSession peer, long now) { Thread.Sleep(15); peer.Pump(now); }
        original.Publish(Frame(1,10));
        original.Pump(10);
        Pump(host,20);
        host.StartCampaign(-123,30);
        Pump(original,40);
        host.ConfirmLayout(97);
        original.ConfirmLayout(97);
        original.Pump(50);
        Pump(host,60);
        Pump(original,70);
        original.Publish(Frame(33,200));
        Pump(host,210);
        GuestTicket Ticket() => original.CaptureGuestTicket(build,0,0,"facility",123);
        var valid = Ticket();
        Check(valid != null, "active guest captured");
        using var wrong = Client(Guid.NewGuid());
        bool rejected = false;
        try { wrong.BeginRejoin(valid,220); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "different local profile rejected");

        using var guest = Client(profile);
        guest.BeginRejoin(valid,230);
        guest.Pump(230);
        Pump(host,240);
        Pump(guest,250);
        Check(!guest.RejoinConfirmed && host.Tracks.ContainsKey(valid.Player), "occupied seat unavailable");
        var invalid = new Action<GuestTicket>[] {
            t => t.Stage++, t => t.Layout++, t => t.Seed++, t => t.Options ^= 1,
            t => t.RouteKey[0] ^= 1, t => t.Leader++, t => t.Room++, t => t.Profile = Guid.NewGuid()
        };
        var altered = Array.ConvertAll(invalid, change => { var t = Ticket(); change(t); return t; });
        original.Dispose();
        Pump(host,3300);
        Check(host.Parked(valid.Player), "original process gone");
        foreach (var ticket in altered)
        {
            using var other = Client(ticket.Profile);
            other.BeginRejoin(ticket,0);
            other.Pump(0);
            Pump(host,3400);
            Pump(other,100);
            Check(!other.RejoinConfirmed && host.Parked(valid.Player), "host rejects mismatched ticket");
            other.Pump(15000);
            Check(other.TravelFailed, "unanswered probe expires");
        }
        guest.Pump(3500);
        Pump(host,3510);
        Pump(guest,3520);
        Check(guest.RejoinConfirmed && guest.LocalId == valid.Player && guest.AnchorSequence == 33 &&
            guest.AnchorTime == 200 && !guest.Playing && !guest.TravelFailed, "fresh guest receives anchor");
        guest.Publish(Frame(34,400));
        Pump(host,3600);
        Check(host.RouteChanges == 0 && host.Parked(valid.Player), "probe cannot claim the parked player");

        guest.CheckLoadedFacility(97,3700);
        guest.Pump(3700);
        Pump(host,3710);
        Pump(guest,3720);
        Check(guest.RejoinLayoutVerified && !guest.Playing && host.Parked(valid.Player), "separate post-load proof");
        using var mismatch = Client(profile);
        mismatch.BeginRejoin(valid,3800);
        mismatch.Pump(3800);
        Pump(host,3810);
        Pump(mismatch,3820);
        mismatch.CheckLoadedFacility(98,3900);
        Check(mismatch.TravelFailed && !mismatch.RejoinLayoutVerified, "wrong generated layout");
        using var late = Client(profile);
        late.BeginRejoin(valid,31000);
        late.Pump(31000);
        Pump(host,31010);
        Pump(late,31020);
        Check(late.RejoinConfirmed && host.Parked(valid.Player), "still parked after equipment grace");
        host.PullExit(32000,handle:2);
        Pump(host,32010);
        Check(host.StageNumber == 1, "host advanced");
        late.CheckLoadedFacility(97,32011);
        late.Pump(32011);
        Pump(host,32012);
        Pump(late,32013);
        late.Pump(47011);
        Check(late.TravelFailed && !late.RejoinLayoutVerified, "host advanced while guest loaded");
        using var stale = Client(profile);
        stale.BeginRejoin(valid,32020);
        stale.Pump(32020);
        Pump(host,32030);
        Pump(stale,32040);
        Check(!stale.RejoinConfirmed && !host.Parked(valid.Player), "old facility closed");
        Console.WriteLine("PASS guest rejoin probe, occupied seat, mismatched tickets, timeout and stage change");
    }
}
