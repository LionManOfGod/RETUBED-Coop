using System;
using System.Collections.Generic;
using System.Net;
using RetubedCoop;

static partial class Program
{
    static void EarlyGridReturn()
    {
        // The original process still has its previews. A fresh process with
        // a ticket instead relinquishes them (covered by ExtractorRestart).
        foreach (int offset in new[] { -1, 0, 1 })
        {
            var key = Guid.NewGuid();
            var bind = new IPEndPoint(IPAddress.Loopback,0);
            using var host = new PoseSession(key,20,bind) { CampaignEnabled = true };
            using var guest = new PoseSession(key,20,bind,host.LocalEndpoint) { CampaignEnabled = true };
            ulong player = guest.LocalId;
            guest.Publish(Frame(1,10));
            PumpUntil(host,20,() => host.Tracks.ContainsKey(player),"grid guest admitted");
            host.StartCampaign(501,30);
            PumpUntil(guest,40,() => guest.CampaignSeed == 501,"grid campaign offered");
            host.ConfirmLayout(97);
            guest.ConfirmLayout(97);
            guest.Pump(50);
            PumpUntil(host,60,() => host.Playing,"grid host entered facility");
            PumpUntil(guest,70,() => guest.Playing,"grid guest entered facility");
            guest.Publish(Frame(2,80));
            PumpUntil(host,90,() => host.Tracks.TryGetValue(player,out var t) && t.Latest.Sequence == 2,
                "last live pose before storage");
            var track = host.Tracks[player];
            long deadline = track.ReceivedAt + 30000;
            var stored = new HashSet<uint>();
            var previews = new HashSet<uint>();
            var returned = new HashSet<uint>();
            var cleared = new HashSet<uint>();
            int draws = 0, rejected = 0;
            host.ReservePack = (owner,item,epoch,content,now) =>
                owner == player && epoch == 7 && content == 123 ? new ExtractedItem((int)item) : null;
            guest.StorePack = (item,content,data) => content == 123 && data.Seed == item && previews.Add(item);
            host.FinishPack = (item,accepted) =>
            {
                if (accepted) Check(stored.Add(item),"one confirmed original per item");
                else Check(stored.Remove(item) && returned.Add(item),"only an undrawn original can time out once");
            };
            host.ReleaseItem = (owner,item,hand,extract,now) =>
            {
                Check(offset < 0 && owner == player && item == 1 && !extract && hand == Side.Right &&
                    stored.Remove(item) && ++draws == 1,"only an early accepted pose permits one draw, never credit");
                return true;
            };
            guest.ClearPrivatePack = (item,epoch,content) =>
            {
                Check(epoch == 7 && content == 123 && returned.Contains(item),"recall only the expired receipt");
                cleared.Add(item);
                previews.Remove(item);
            };
            guest.ExtractionRejected = _ => rejected++;
            for (uint item=1; item<=2; item++)
            {
                long start = item*100;
                Check(guest.RequestPack(item,7,123,start),"request two independent private items");
                PumpUntil(host,start+10,() =>
                {
                    guest.Pump(start+10);
                    return stored.Contains(item) && !guest.Transferring;
                },"both the stored receipt and its acknowledgment arrived");
            }

            host.Pump(3200);
            Check(host.Parked(player),"grid owner parked");
            int restores = 0;
            guest.RestorePosition = (head,_) => { Check(head.Equals(Frame(2,80).Head),"restore frozen grid owner"); restores++; };
            guest.Publish(Frame(3,(uint)(deadline-200)));
            PumpUntil(host,deadline-190,() => track.NextResume != 0,"offer original anchor");
            PumpUntil(guest,deadline-180,() => restores == 1,"restore anchor before grace expires");
            PumpUntil(host,deadline-170,() => track.ResumedThrough == 3,"receive pre-deadline return proof");
            Check(host.Parked(player) && stored.Count == 2 && previews.Count == 2 && returned.Count == 0,
                "proof alone neither resumes the owner nor releases the grid");

            // Queue the draw behind the post-correction pose, before the
            // guest can observe an expiry recall from this host tick.
            long at = deadline + offset;
            guest.Publish(Frame(4,(uint)at));
            PumpUntil(host,at,() => !host.Parked(player) && track.Latest.Sequence == 4,
                "accept the corrected pose without advancing the guest clock");
            Check(previews.Remove(1) && guest.LeaveGrid(1,7,123,at,Side.Right,false),"queue same-tick draw");
            PumpUntil(host,at,() => !host.Parked(player) && (offset < 0 ? draws == 1 : returned.Count == 2),
                "post-correction pose decides ownership at the host deadline");
            PumpUntil(host,at+5,() =>
            {
                guest.Pump(at+5);
                return !guest.Transferring;
            },"draw or recall resolves pending transfer");
            if (offset < 0)
            {
                Check(stored.SetEquals(new uint[]{2}) && previews.SetEquals(stored) && returned.Count == 0 &&
                    cleared.Count == 0,"early return preserves the other confirmed item");
                host.Pump(at+29999);
                Check(host.Parked(player) && stored.Contains(2) && returned.Count == 0,
                    "second disconnect gets a full new grace period");
                host.Pump(at+30000);
                Check(returned.SetEquals(new uint[]{2}) && stored.Count == 0 && draws == 1,
                    "second expiry releases only the undrawn original");
                continue;
            }
            PumpUntil(host,at+10,() =>
            {
                guest.Pump(at+10);
                return cleared.Count == 2 && previews.Count == 0;
            },"post-deadline return drains both old previews without reviving the draw");
            Check(guest.LeaveGrid(2,7,123,at+20,Side.None,true),"replay expired manual send");
            PumpUntil(host,at+30,() =>
            {
                guest.Pump(at+30);
                return !guest.Transferring;
            },"host rejects stale send");
            Check(rejected == 1 && draws == 0 && returned.Count == 2 && stored.Count == 0,
                "no post-expiry draw, duplicate world item or stash credit");
        }
        Console.WriteLine("PASS confirmed grid draw at 29999 ms, expiry at 30000/30001 ms and fresh grace on second loss");
    }
}
