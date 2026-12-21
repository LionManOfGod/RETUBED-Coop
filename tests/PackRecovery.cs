using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void PackRecovery()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,20,bind) { CampaignEnabled = true };
        using var guest = new PoseSession(key,20,bind,host.LocalEndpoint) { CampaignEnabled = true };
        void Host(long t) { Thread.Sleep(15); host.Pump(t); }
        void Guest(long t) { Thread.Sleep(15); guest.Pump(t); }
        guest.Publish(Frame(1,10));
        Host(20);
        host.StartCampaign(501,30);
        Guest(40);
        host.ConfirmLayout(97);
        guest.ConfirmLayout(97);
        guest.Pump(50);
        Host(60);
        Guest(70);
        Check(guest.Playing && host.Playing,"recovery campaign start");
        guest.Publish(Frame(2,80));
        Host(90);
        var returned = new HashSet<uint>();
        var previews = new HashSet<uint>();
        int credited = 0, clears = 0;
        host.ReservePack = (owner,item,epoch,content,now) =>
            owner == guest.LocalId && epoch == 7 && content == 123 ? new ExtractedItem(8,null) : null;
        host.FinishPack = (item,stored) => Check(stored || returned.Add(item),"original returned only once");
        host.ReleaseItem = (owner,item,hand,extract,now) =>
        {
            Check(extract && item == 1 && owner == guest.LocalId,"only completed extraction credited");
            credited++;
            return true;
        };
        guest.StorePack = (item,content,snapshot) => previews.Add(item);
        guest.ClearPrivatePack = (item,epoch,content) =>
        {
            Check(epoch == 7 && content == 123 && item != 1,"recall exact receipt");
            clears++;
            previews.Remove(item);
        };
        for (uint item=1; item<=3; item++)
        {
            long start = item*500;
            Check(guest.RequestPack(item,7,123,start),"request private item");
            Host(start+10);
            Guest(start+20);
            if (item == 3) break; // stored locally, receipt in flight
            Host(start+30);
            Guest(start+40);
            Check(!guest.Transferring && previews.Contains(item),"stored and acknowledged");
            if (item == 1)
            {
                previews.Remove(item);
                Check(guest.LeaveGrid(item,7,123,start+50,Side.None,true),"extract first item");
                Host(start+60);
                Guest(start+70);
            }
        }
        Host(30089);
        Check(guest.Transferring && returned.Count == 0 && credited == 1,"preserve temporary disconnect");
        Host(30090);
        Host(30100);
        Check(returned.SetEquals(new uint[]{2,3}) && credited == 1,"recover stored and unconfirmed without credit");
        guest.Publish(Frame(3,30200));
        Host(30210);
        Host(30365); // force a duplicate before acknowledging
        Guest(30375);
        Host(30385);
        Guest(30400);
        Host(30415);
        Guest(30580);
        Host(30600);
        Guest(30615);
        Check(!guest.Transferring && previews.Count == 0 && clears >= 3,$"rejoin clears stale previews and transfer, active={guest.Transferring}, copies={previews.Count}, clears={clears}");
        Check(guest.LeaveGrid(2,7,123,30700,Side.None,true),"submit stale extraction");
        Host(30710);
        Guest(30720);
        Check(credited == 1 && !guest.Transferring && returned.Count == 2,"late receipt cannot duplicate stash credit");
        Console.WriteLine("PASS private grid disconnect grace, recovery, duplicate recalls and stale extraction");

        int attempts = 0, rejected = 0;
        guest.ExtractionRejected = item => { Check(item == 5,"only permanent failure rejected"); rejected++; };
        host.ReleaseItem = (owner,item,hand,extract,now) =>
        {
            Check(extract && owner == guest.LocalId && hand == Side.None,"retry keeps original intent");
            attempts++;
            if (item == 5 || attempts == 1) return false;
            credited++;
            return true;
        };
        for (uint item=4; item<=5; item++)
        {
            attempts = 0;
            long start = item*10000;
            guest.Publish(Frame(item,(uint)start));
            Check(guest.RequestPack(item,7,123,start),"start save failure fixture");
            Host(start+10);
            Guest(start+20);
            Host(start+30);
            Guest(start+40);
            Check(!guest.Transferring && previews.Remove(item),"stored before failed write");
            Check(guest.LeaveGrid(item,7,123,start+50,Side.None,true),"request deposit");
            Host(start+60);
            Guest(start+220);
            Host(start+230);
            Guest(start+240);
            Check(guest.Transferring && attempts == 1 && !returned.Contains(item),"failed write withheld acknowledgment and throttled retries");
            guest.Pump(start+600);
            guest.Pump(start+760);
            Host(start+770);
            Guest(start+780);
            Check(attempts == 2 && credited == 2 && guest.Transferring == (item == 5),"retry committed once or still waiting");
            if (item == 5)
            {
                guest.Pump(start+1300);
                guest.Pump(start+1460);
                Host(start+1470);
                Guest(start+1480);
                Check(attempts == 3 && credited == 2 && rejected == 1 && !guest.Transferring &&
                    returned.Contains(item),"persistent error returns original once without credit");
            }
        }
        Console.WriteLine("PASS guest extraction save retries, duplicate suppression and permanent failure rollback");
    }
}
