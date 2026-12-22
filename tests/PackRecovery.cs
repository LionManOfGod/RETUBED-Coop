using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void DelayedHandRecovery()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,20,bind) { CampaignEnabled = true };
        using var guest = new PoseSession(key,20,bind,host.LocalEndpoint) { CampaignEnabled = true };
        void Pump(PoseSession peer,long now) { Thread.Sleep(15); peer.Pump(now); }
        guest.Publish(Frame(1,10));
        Pump(host,20);
        host.StartCampaign(501,30);
        Pump(guest,40);
        host.ConfirmLayout(97);
        guest.ConfirmLayout(97);
        guest.Pump(50);
        Pump(host,60);
        Pump(guest,70);
        Check(host.Playing && guest.Playing,"delayed hand campaign start");
        var gear = new Appearance { Height = 1.65f };
        guest.Publish(Frame(2,80));
        // The records beat both the outfit and the corresponding hand visuals.
        gear.Sequence[0] = 1;
        for (int side=0; side<2; side++)
        {
            for (int i=0; i<=Appearance.Fingers; i++)
                gear.Hands[side][i] = new TrackedPose(0,0,0,0,0,0,1);
            gear.HeldItems[side] = 83;
            gear.HeldOffsets[side] = gear.Hands[side][0];
            guest.PublishPersonal(gear,Appearance.Capacity+side,(uint)(93+side),83,
                new ExtractedItem(123+side,new[] {(25u,false)}));
        }
        Pump(host,90);
        gear.Sequence[0] = 0;
        guest.PublishLook(gear,0);
        Pump(host,110);
        guest.Publish(Frame(3,560));
        guest.PublishLook(gear,1);
        Pump(host,590);
        guest.PublishLook(gear,2);
        Pump(host,591);
        var look = host.Looks[guest.LocalId];
        Check(look.Received[1]==590 && look.Received[2]==591,"both hand visuals arrived");
        host.DropWearable = (_,_,_,_,_) => false;
        int made = 0;
        host.SpawnPersonal = (content,item,point) =>
        {
            Check(content==83 && item.Seed==123 && point.Equals(Frame(3,560).LeftHand),
                "only the left hand arrived within the confirmation window");
            made++;
            return true;
        };
        Pump(host,30590);
        Pump(host,31590);
        Check(made==1 && look.RemovedGear==(1u<<30),"late matching right hand creates no transfer");
        Console.WriteLine("PASS reordered personal records before outfit and hand visuals at 500 and 501 ms");
    }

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
        var wear = new Appearance { Height=1.65f };
        wear.Worn[0] = 43;
        wear.WearTokens[0] = 75;
        wear.WearSeeds[0] = -456;
        wear.Worn[1] = 52;
        wear.WearTokens[1] = 76;
        wear.Count = 2;
        for (int i=0; i<2; i++)
        {
            wear.Items[i] = 77;
            wear.Scale[i] = 1;
            wear.Mounts[i] = new TrackedPose(0,-.5f,0,0,0,0,1);
        }
        guest.PublishLook(wear,0);
        var pistol = new ExtractedItem(-10,new[] {(23u,false),(24u,true)},new ExtractedItem.Weapon {
            Chamber=25,Magazine=26,MagazineSeed=-11,Mounts=new[] {new ExtractedItem.Mount {Item=27,Seed=-12}}
        });
        guest.PublishPersonal(wear,0,90,78,pistol); // Wrong visible item.
        guest.PublishPersonal(wear,0,91,77,pistol);
        guest.PublishPersonal(wear,0,92,77,pistol); // Conflicting duplicate.
        guest.PublishPersonal(wear,1,91,77,pistol); // Second view of same root.
        for (int i=0; i<=Appearance.Fingers; i++)
            wear.Hands[1][i] = new TrackedPose(0,0,0,0,0,0,1);
        wear.HeldItems[1] = 83;
        wear.HeldOffsets[1] = wear.Hands[1][0];
        // AvatarSource emits personal records before its hand updates. Stop
        // immediately after this frame so a later refresh cannot hide a loss.
        guest.PublishPersonal(wear,Appearance.Capacity+1,93,83,new ExtractedItem(123,new[] {(25u,false)}));
        Host(90);
        Check(!host.Looks[guest.LocalId].Seen[2],"magazine arrived before its hand visual");
        guest.PublishLook(wear,2);
        int guns = 0, magazines = 0;
        host.SpawnPersonal = (content,data,point) =>
        {
            if (content == 83)
            {
                Check(data.Gun == null && data.Seed == 123 && data.Rounds.Length == 1 &&
                    point.Equals(Frame(2,80).RightHand),"held magazine drops at right hand");
                magazines++;
                return true;
            }
            Check(content == 77 && data.Seed == -10 && data.Gun.Chamber == 25 && data.Gun.MagazineSeed == -11 &&
                data.Gun.Mounts[0].Seed == -12 && data.Rounds.Length == 2 && data.Rounds[1].Fired,
                "restore exact personal assembly");
            guns++;
            return true;
        };
        int drops = 0;
        host.DropWearable = (owner,slot,item,seed,head) =>
        {
            if (slot == 1) return false;
            Check(owner == guest.LocalId && slot == 0 && item == 43 && seed == -456 &&
                head.Equals(Frame(2,80).Head),"drop exact wearable at frozen pose");
            drops++;
            return true;
        };
        var originals = new HashSet<uint> {75,76,77,91,93};
        guest.RemoveWearable = (token,sequence) => originals.Remove(token);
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
        Host(3090);
        Check(host.Parked(guest.LocalId) && host.HoldEquipment(guest.LocalId,30089) &&
            !host.HoldEquipment(guest.LocalId,30090), "stationary avatar outlives equipment grace");
        Host(30089);
        Check(guns == 0 && drops == 0 && host.Looks[guest.LocalId].Worn[0] == 43,"headwear retained through grace");
        Check(guest.Transferring && returned.Count == 0 && credited == 1,"preserve temporary disconnect");
        Host(30090);
        Host(30100);
        Check(guns == 1 && magazines == 1 && host.Looks[guest.LocalId].RemovedGear == (1u | 1u << Appearance.PhysicalSlots | 1u << 31),
            "drop one pistol and the reordered hand magazine exactly once after grace");
        Check(drops == 1 && host.Looks[guest.LocalId].Worn[0] == 0 && host.Looks[guest.LocalId].Worn[1] == 52,
            "one physical drop, retain unsuccessful slot");
        Check(returned.SetEquals(new uint[]{2,3}) && credited == 1,"recover stored and unconfirmed without credit");
        int restored = 0;
        guest.RestorePosition = (pose,height) =>
        {
            Check(pose.Equals(Frame(2,80).Head) && height == 1.65f,"host supplies frozen position");
            restored++;
        };
        guest.Publish(Frame(3,30110));
        Host(30120);
        guest.Publish(Frame(4,30270));
        Host(30280);
        Guest(30290);
        Host(30300);
        Check(originals.SetEquals(new uint[]{76,77}) && drops == 1,"only committed item removed across duplicate replies");
        Console.WriteLine("PASS personal weapon state, duplicate roots, wrong content and repeated disconnect");
        Console.WriteLine("PASS parked wearable drop, failed slot and exact original cleanup");
        Check(host.Parked(guest.LocalId) && restored == 1,"repeat resume cannot teleport twice");
        guest.Publish(Frame(5,30310));
        Host(30320);
        Check(!host.Parked(guest.LocalId) && host.Tracks.ContainsKey(guest.LocalId),"fresh pose reclaims avatar");
        Host(30475); // force a duplicate before acknowledging
        Guest(30485);
        Host(30495);
        Guest(30500);
        Host(30515);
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
            long start = 31000 + (item-4)*1800;
            guest.Publish(Frame(item+2,(uint)start));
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
        guest.Publish(Frame(8,34290));
        guest.PublishLook(wear,0);
        guest.PublishPersonal(wear,0,91,77,pistol);
        Array.Copy(wear.Hands[1],wear.Hands[0],Appearance.Fingers+1);
        wear.HeldItems[0] = 83;
        wear.HeldOffsets[0] = wear.Hands[0][0];
        guest.PublishLook(wear,1);
        guest.PublishLook(wear,2);
        var mag = new ExtractedItem(123,new[] {(25u,false)});
        guest.PublishPersonal(wear,Appearance.Capacity,94,83,mag);
        guest.PublishPersonal(wear,Appearance.Capacity+1,95,83,mag);
        Host(34300);
        Check(host.Looks[guest.LocalId].Sequence[0]==wear.Sequence[0] &&
            host.Looks[guest.LocalId].Worn[0]==0 && host.Looks[guest.LocalId].WearTokens[0]==0 &&
            host.Looks[guest.LocalId].Worn[1]==52,"retired headwear cannot restore armor alongside retained gear");
        // Only the left visual stays fresh. Its last pose now holds a shared
        // object, while the right visual is too old to justify a personal drop.
        var last = Frame(9,34900);
        guest.Publish(new PoseFrame(9,34900,last.Head,last.LeftHand,last.RightHand,leftGrip:new Grip(37,1)));
        guest.PublishLook(wear,1);
        Host(34910);
        Check(host.Tracks[guest.LocalId].Latest.LeftGrip.Id == 37 &&
            host.Looks[guest.LocalId].Received[1] == 34910 && host.Looks[guest.LocalId].Received[2] == 34300,
            "shared grip and stale opposite hand confirmed before disconnect");
        Host(65000);
        Check(magazines == 1 && host.Looks[guest.LocalId].RemovedGear == 0,
            "shared grip and stale hand cannot duplicate personal magazines on timeout");
        Check(drops == 1 && guns == 1,"replayed wearable token cannot create another drop");
        Check(host.Parked(guest.LocalId),"second interruption holds the avatar");
        host.PullExit(65010,handle:7);
        host.ConfirmLayout(98);
        Host(65020);
        Check(host.Playing && host.StageNumber == 1 && !host.Parked(guest.LocalId) &&
            !host.Tracks.ContainsKey(guest.LocalId),"offline player cannot block next level");
        guest.Publish(Frame(10,65030));
        Host(65040);
        Check(host.Tracks.Count == 0,"old level pose cannot revive an expired avatar");
        Console.WriteLine("PASS disconnected avatar removal on next level and stale room rejection");
    }
}
