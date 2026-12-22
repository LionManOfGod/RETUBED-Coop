using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void OutfitBackup()
    {
        void Pump(PoseSession peer,long now) { Thread.Sleep(15); peer.Pump(now); }

        void Trial(bool large,bool backup,bool restart=false)
        {
            string label = $"large={large} backup={backup}";
            var key = Guid.NewGuid();
            var bind = new IPEndPoint(IPAddress.Loopback,0);
            using var host = new PoseSession(key,12,bind) { CampaignEnabled=true };
            using var guest = new PoseSession(key,12,bind,host.LocalEndpoint) { CampaignEnabled=true };
            var profile = Guid.NewGuid();
            host.SetProfile(Guid.NewGuid());
            guest.SetProfile(profile);
            guest.Publish(Frame(1,10));
            guest.Pump(10);
            Pump(host,20);
            host.StartCampaign(18,30);
            Pump(guest,40);
            host.ConfirmLayout(73);
            guest.ConfirmLayout(73);
            guest.Pump(50);
            Pump(host,60);
            Pump(guest,70);

            var gear = new Appearance { Height=1.7f, Count=3, FittingCount=large ? Appearance.MaxFittings : 0 };
            var mount = new TrackedPose(.1f,-.5f,0,0,0,0,1);
            gear.Worn[0]=41; // Standalone hat must also wait for the latest outfit.
            gear.Worn[3]=42;
            gear.PocketMasks[3]=7;
            for (int i=0;i<gear.Count;i++)
            {
                gear.Items[i]=(uint)(70+i);
                gear.Mounts[i]=mount;
                gear.Scale[i]=1;
            }
            for (int i=0;i<gear.FittingCount;i++)
                gear.Fittings[i]=new Appearance.Fitting {
                    Parent=0, ParentId=gear.Items[0], Item=(uint)(200+i), Pose=mount
                };
            int size = Appearance.Header + 36*gear.Count + Appearance.FittingSize*gear.FittingCount;
            Check((size>Appearance.MaxSize)==large,"outfit page boundary "+label);

            void Publish(bool newer)
            {
                int version = newer ? 100 : 10;
                gear.WearTokens[0]=(uint)(version+4);
                gear.WearTokens[3]=(uint)(version+5);
                gear.WearSeeds[0]=-version-4;
                gear.WearSeeds[3]=-version-5;
                guest.PublishLook(gear,0,omitDirect:newer);
                guest.PublishPersonal(gear,0,(uint)(version+1),70,
                    new ExtractedItem(-version-1,null,new ExtractedItem.Weapon { Chamber=23 }),omitDirect:newer);
                guest.PublishPersonal(gear,1,(uint)(version+2),71,
                    new ExtractedItem(-version-2,new[] {(24u,false),(25u,true)}),omitDirect:newer);
                guest.PublishPersonal(gear,2,(uint)(version+3),72,new ExtractedItem(-version-3));
                guest.PublishPersonalRepair(gear);
                if (newer && backup) guest.PublishOutfitBackup(gear);
            }

            guest.Publish(Frame(2,80));
            Publish(false);
            Pump(host,90);
            Check(host.Looks[guest.LocalId].Sequence[0]==1 && host.Looks[guest.LocalId].WearTokens[3]==15,
                "older same-catalog outfit accepted "+label);
            guest.Publish(Frame(3,140));
            Pump(host,150);
            Publish(true);
            Pump(host,160);
            Check(host.Tracks[guest.LocalId].LatestOutfitSequence==2 &&
                host.Looks[guest.LocalId].Sequence[0]==(backup ? 2u : 1u),
                "host distinguishes the latest batch from the last complete outfit "+label);
            if (backup)
            {
                var seen = host.Looks[guest.LocalId];
                Check(seen.Sequence[0]==2 && seen.EquipmentStamp==140 && seen.WearTokens[3]==105 &&
                    seen.FittingCount==gear.FittingCount && (!large ||
                    seen.Fittings[gear.FittingCount-1].Item==gear.Fittings[gear.FittingCount-1].Item),
                    "backup completes the original sequence, including its last fitting "+label);
            }

            if (restart)
            {
                var ticket = guest.CaptureGuestTicket(12u ^ 0x434F4F50u,0,0,"level",124);
                guest.Dispose();
                Pump(host,4000);
                using var fresh = new PoseSession(key,12,bind,host.LocalEndpoint) { CampaignEnabled=true };
                fresh.SetProfile(profile);
                fresh.RestorePosition = (_,_) => {};
                fresh.BeginRejoin(ticket,4100);
                fresh.Pump(4100);
                Pump(host,4110);
                Pump(fresh,4120);
                fresh.CheckLoadedFacility(73,4130);
                fresh.Pump(4130);
                Pump(host,4140);
                Pump(fresh,4150);
                var pose = Frame(3,140);
                for (int t=4200;t<=5000 && host.Parked(ticket.Player);t+=200)
                {
                    fresh.TrackRejoin(t,pose.Head,pose.LeftHand,pose.RightHand);
                    Pump(host,t+10);
                    Pump(fresh,t+20);
                    Pump(host,t+30);
                }
                Check(host.PublishHealth(ticket.Player,new HealthSnapshot(4,73)),"backup restart accepted");
                Pump(fresh,5100);
                var retained = fresh.TakeRetained();
                Check(retained != null,"returned retained list");
                var expected = new HashSet<uint>();
                if (backup) expected.UnionWith(new uint[] {101,102,103,104,105});
                foreach (var item in retained)
                    if (item != null) Check(expected.Remove(item.Token) && item.Seed == -(int)item.Token,
                        "no superseded equipment on restart "+label);
                Check(expected.Count==0,"latest outfit contents retained "+label);
                var next = new Appearance { Height=1.7f };
                fresh.RestoreAppearanceCounters((parts,_) => Array.Copy(parts,next.Sequence,3));
                Check(next.Sequence[0]==2,"restart reserves the incomplete sequence "+label);
                fresh.Publish(new PoseFrame(fresh.RejoinSequence+1,fresh.PacketTime(5200),
                    pose.Head,pose.LeftHand,pose.RightHand).WithMovement(PoseFrame.MovementSample));
                fresh.PublishLook(next,0);
                Pump(host,5210);
                Check(host.Looks[ticket.Player].Sequence[0]==3,"restart publishes a fresh outfit "+label);
                return;
            }

            var dropped = new HashSet<int>();
            host.SpawnPersonal = (content,item,_) =>
            {
                Check(backup && content>=70 && content<=72 && item.Seed==-101-(int)(content-70) &&
                    dropped.Add(item.Seed),"only current item instances drop once "+label);
                if (content==70) Check(item.Gun?.Chamber==23,"repaired firearm");
                if (content==71) Check(item.Rounds.Length==2 && item.Rounds[1]==(25u,true),"repaired magazine");
                return true;
            };
            host.DropWearable = (owner,slot,content,seed,_) =>
            {
                Check(backup && owner==guest.LocalId && (slot==0 && content==41 && seed==-104 ||
                    slot==3 && content==42 && seed==-105) && dropped.Add(seed),"only current wearables drop once "+label);
                return true;
            };
            var pending = new HashSet<uint>();
            if (backup) pending.UnionWith(new uint[] {101,102,103,104,105});
            guest.RemoveWearable = (token,sequence) => Check(pending.Remove(token),"only current tokens retired once "+label);
            long deadline = 150 + PoseSession.EquipmentGraceMs;
            host.Pump(deadline-1);
            Check(host.Parked(guest.LocalId) && dropped.Count==0,"no early transfer "+label);
            host.Pump(deadline);
            Check(dropped.Count==(backup ? 5 : 0),"deadline respects latest outfit availability "+label);
            host.Pump(deadline+500);
            guest.Publish(Frame(4,(uint)deadline+600));
            Pump(host,deadline+610);
            Pump(guest,deadline+620);
            Check(pending.Count==0,"all and only confirmed transfers acknowledged "+label);
        }

        Trial(false,true);
        Trial(true,true);
        Trial(false,false);
        Trial(true,false);
        Trial(true,true,true);
        Trial(true,false,true);
        Console.WriteLine("PASS fresh guest restart after recovered or missing final outfit");
        Console.WriteLine("PASS outfit backup, two missing personal records and stale drop suppression");
    }
}
