using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void ExtractorRestart()
    {
        foreach (string interruption in new[] { "reserved", "stored", "save failed", "revoked", "committed", "drawn" })
        {
            var key = Guid.NewGuid();
            var profile = Guid.NewGuid();
            const uint build = 91, hub = build ^ 0x434F4F50u;
            var bind = new IPEndPoint(IPAddress.Loopback,0);
            using var host = new PoseSession(key,hub,bind) { CampaignEnabled = true };
            using var old = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled = true };
            using var fresh = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled = true };
            host.SetProfile(Guid.NewGuid());
            old.SetProfile(profile);
            fresh.SetProfile(profile);
            void Pump(PoseSession peer,long time) { Thread.Sleep(12); peer.Pump(time); }
            old.Publish(Frame(1,10));
            old.Pump(10);
            Pump(host,20);
            host.StartCampaign(99,30);
            Pump(old,40);
            host.ConfirmLayout(22);
            old.ConfirmLayout(22);
            old.Pump(50);
            Pump(host,60);
            Pump(old,70);
            var pose = Frame(2,80);
            old.Publish(pose);
            Pump(host,90);
            var ticket = old.CaptureGuestTicket(build,0,0,"facility",99);
            var reserved = new HashSet<uint>();
            var world = new HashSet<uint>();
            var stash = new HashSet<uint>();
            int attempts = 0, recalls = 0;
            host.ReservePack = (owner,item,epoch,content,now) => {
                Check(owner == ticket.Player && reserved.Add(item),"one original per reservation");
                return new ExtractedItem((int)item);
            };
            host.FinishPack = (item,stored) => {
                if (stored) return;
                Check(reserved.Remove(item) && world.Add(item),"return exactly one original");
            };
            host.ReleaseItem = (owner,item,hand,extract,now) => {
                attempts++;
                if (interruption == "save failed" || (interruption == "revoked" && attempts == 1)) return false;
                Check(reserved.Remove(item) && (extract ? stash : world).Add(item),"single release");
                return true;
            };
            old.StorePack = fresh.StorePack = (_,_,_) => true;
            fresh.ClearPrivatePack = (_,_,_) => recalls++;
            void Store(PoseSession guest,uint id,long start)
            {
                Check(guest.RequestPack(id,1,89,start),"open transfer");
                Pump(host,start+10);
                Pump(guest,start+20);
                Pump(host,start+30);
                Pump(guest,start+40);
                Check(!guest.Transferring && reserved.Contains(id),"private preview");
            }
            Store(old,1,100);
            if (interruption == "reserved")
            {
                old.RequestPack(2,1,89,150);
                Pump(host,160);
            }
            else
            {
                Store(old,2,150);
                if (interruption != "stored")
                {
                    bool extract = interruption != "drawn";
                    Check(old.LeaveGrid(2,1,89,200,Side.Left,extract),"private exit request");
                    Pump(host,210);
                    if (interruption == "revoked")
                    {
                        Check(attempts == 1 && reserved.Contains(2),"first write failed while standing");
                        host.AllowInteraction = id => id != ticket.Player;
                        old.Pump(720);
                        old.Pump(880); // queue a duplicate before the rejection arrives
                        PumpUntil(host,890,() => world.Contains(2) || stash.Contains(2),"retry received");
                        Check(attempts == 1 && world.SetEquals(new uint[]{2}) && stash.Count == 0,
                            "lost permission returns the original once without retrying the save");
                        host.AllowInteraction = null;
                    }
                }
            }
            old.Dispose();
            Pump(host,3200);
            fresh.BeginRejoin(ticket,3210);
            fresh.Pump(3210);
            Pump(host,3220);
            Pump(fresh,3230);
            fresh.CheckLoadedFacility(22,3240);
            fresh.Pump(3240);
            Pump(host,3250);
            Pump(fresh,3260);
            fresh.RestorePosition = (_,_) => {};
            void Sample(long time)
            {
                fresh.TrackRejoin(time,pose.Head,pose.LeftHand,pose.RightHand);
                Pump(host,time+10);
                Pump(fresh,time+20);
                Pump(host,time+30);
            }
            Sample(3300);
            Sample(3500);
            Check(host.Parked(ticket.Player) && reserved.Contains(1),"proof alone cannot recall a preview");
            Sample(3700);
            Check(host.PublishHealth(ticket.Player,new HealthSnapshot(4,73)),"recovered route");
            Pump(fresh,3750);
            Check(fresh.Playing && reserved.Count == 0 && world.Contains(1) &&
                (interruption == "committed" ? stash.SetEquals(new uint[]{2}) && world.Count == 1 :
                stash.Count == 0 && world.SetEquals(new uint[]{1,2})), "restart reconciled "+interruption);
            Check(attempts == (interruption == "reserved" || interruption == "stored" ? 0 : 1),
                "no second charge or save on restart");
            Store(fresh,3,3800);
            Check(recalls == 0 && reserved.SetEquals(new uint[]{3}),"fresh transfer sequence after "+interruption);
        }
        Console.WriteLine("PASS guest restart during extractor reservation, private storage, failed save, revoked retry, committed save and draw");
    }
}
