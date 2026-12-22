using System;
using System.Linq;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void RestartTransfer()
    {
        var key = Guid.NewGuid();
        var profile = Guid.NewGuid();
        const uint build = 95, hub = build ^ 0x434F4F50u;
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,hub,bind) { CampaignEnabled=true };
        host.SetProfile(Guid.NewGuid());
        PoseSession Client()
        {
            var client = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
            client.SetProfile(profile);
            return client;
        }
        void Pump(PoseSession peer,long now) { Thread.Sleep(12); peer.Pump(now); }
        using var first = Client();
        first.Publish(Frame(1,10));
        first.Pump(10);
        Pump(host,20);
        host.StartCampaign(99,30);
        Pump(first,40);
        host.ConfirmLayout(90);
        first.ConfirmLayout(90);
        first.Pump(50);
        Pump(host,60);
        Pump(first,70);

        // Equal item and magazine seeds, distinct tokens and ammunition.
        // The highest token drops first. Both transfers use the same receipt slot.
        var pose = Frame(2,80);
        var look = new Appearance { Height=1.7f };
        var player = first.LocalId;
        int left = Appearance.Capacity;
        HeldGun Gun(uint token) => new HeldGun(77,pose.Head,pose.Head,token:token);
        ExtractedItem Pistol(uint round) => new ExtractedItem(-10,new[] {(round,false),(24u,true)},
            new ExtractedItem.Weapon { Chamber=25, Magazine=26, MagazineSeed=-11 });
        bool Loaded(ExtractedItem item,uint round) => item?.Seed == -10 && item.Gun?.MagazineSeed == -11 &&
            item.Gun.Magazine == 26 && item.Gun.Chamber == 25 && !item.Gun.Fired &&
            item.Rounds?.Length == 2 && item.Rounds[0] == (round,false) && item.Rounds[1] == (24u,true);
        first.Publish(new PoseFrame(2,80,pose.Head,pose.LeftHand,pose.RightHand,Gun(12),Gun(7)));
        first.PublishLook(look,0);
        first.PublishPersonal(look,left,12,77,Pistol(31));
        first.PublishPersonal(look,left+1,7,77,Pistol(32));
        Pump(host,90);
        int drops = 0;
        host.DropWearable = (_,_,_,_,_) => false;
        host.SpawnPersonal = (content,item,where) =>
        {
            Check(content == 77,"loaded pistol content");
            if (where.Equals(pose.RightHand))
            {
                Check(drops == 1 && Loaded(item,32),"declined right pistol keeps its own rounds");
                return false;
            }
            Check(where.Equals(pose.LeftHand) && drops < 2 && Loaded(item,(uint)(31+drops)),
                "only the current left pistol transfers with its original ammunition");
            drops++;
            return true;
        };

        RetainedGear[] Restart(PoseSession old,PoseSession fresh,long deadline,uint token,int expected)
        {
            var ticket = old.CaptureGuestTicket(build,0,0,"level",124);
            old.Dispose();
            host.Pump(deadline-1);
            Check(host.Parked(player) && drops == expected-1,"full grace before each transfer");
            host.Pump(deadline);
            Check(drops == expected,"one transfer per deadline");
            int removed = 0;
            fresh.RemoveWearable = (id,_) => { Check(id == token,"only latest receipt replayed"); removed++; };
            fresh.RestorePosition = (_,_) => {};
            fresh.BeginRejoin(ticket,deadline+100);
            fresh.Pump(deadline+100);
            Pump(host,deadline+110);
            Pump(fresh,deadline+120);
            fresh.CheckLoadedFacility(90,deadline+130);
            fresh.Pump(deadline+130);
            Pump(host,deadline+140);
            Pump(fresh,deadline+150);
            Check(fresh.RejoinLayoutVerified,"retained pages arrived");
            for (long t=deadline+200; t<=deadline+1000 && host.Parked(player); t+=200)
            {
                fresh.TrackRejoin(t,pose.Head,pose.LeftHand,pose.RightHand);
                Pump(host,t+10);
                Pump(fresh,t+20);
                Pump(host,t+30);
            }
            Check(host.PublishHealth(player,new HealthSnapshot((uint)expected+2,73)),"accept restarted pose");
            Pump(fresh,deadline+1100);
            var retained = fresh.TakeRetained();
            Check(retained != null && fresh.TakeRetained() == null && removed == 1 && drops == expected,
                "one receipt and one restoration per restart");
            uint highest = 0;
            fresh.RestoreAppearanceCounters((parts,last) => { highest = last; Array.Copy(parts,look.Sequence,3); });
            Check(highest == 12,"second receipt cannot lower the previously transferred token ceiling");
            return retained;
        }

        using var second = Client();
        var kept = Restart(first,second,30090,12,1);
        var right = kept[Appearance.PhysicalSlots+left+1];
        Check(kept.Count(x => x != null) == 1 && right?.Token == 7 && Loaded(right.Snapshot,32),
            "only the declined pistol returns");
        second.Publish(new PoseFrame(second.RejoinSequence+1,second.PacketTime(31500),
            pose.Head,pose.LeftHand,pose.RightHand,Gun(right.Token)));
        second.PublishLook(look,0);
        second.PublishPersonal(look,left,right.Token,77,right.Snapshot);
        Pump(host,31510);
        using var third = Client();
        Check(Restart(second,third,61510,7,2).All(x => x == null),"both public pistols stay in the world");

        // Try each retired token in a fresh, otherwise valid hand pose. A new
        // instance of the same weapon must still work on the same live route.
        uint sequence = third.RejoinSequence;
        long time = 63000;
        foreach (uint token in new uint[] {12,7,13})
        {
            uint stamp = third.PacketTime(time);
            third.Publish(new PoseFrame(++sequence,stamp,pose.Head,pose.LeftHand,pose.RightHand,Gun(token)));
            third.PublishLook(look,0);
            Pump(host,time+10);
            var track = host.Tracks[player];
            Check(track.Latest.LeftGun.Token == token && track.Latest.TimeMilliseconds == stamp,
                "new hand pose accepted before ownership check");
            var shot = new ShotRequest(player,1,stamp,77,25,pose.Head,token:token);
            Check(host.OwnsShot(shot) == (token == 13),"retired token cannot fire on a new route");
            long rejected = host.Rejected;
            third.PublishPersonal(look,left,token,77,Pistol(33));
            Pump(host,time+20);
            Check(host.Rejected == rejected + (token == 13 ? 0 : 1),"only a fresh instance can register again");
            time += 100;
        }
        Console.WriteLine("PASS two same-hand transfers preserve ammunition, prior token exclusions and fresh gun ownership");
    }
}
