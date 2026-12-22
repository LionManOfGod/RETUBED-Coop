using System;
using System.Collections.Generic;
using System.Net;
using RetubedCoop;

static partial class Program
{
    static void OutfitBurst()
    {
        // Stop at each boundary of the same loss burst. Native hand stacks
        // occupy the tail of Items, while the pistol uses a separate hand slot.
        void Trial(int stop)
        {
            var key = Guid.NewGuid();
            var bind = new IPEndPoint(IPAddress.Loopback,0);
            using var host = new PoseSession(key,20,bind) { CampaignEnabled=true };
            using var guest = new PoseSession(key,20,bind,host.LocalEndpoint) { CampaignEnabled=true };
            ulong id = guest.LocalId;
            guest.Publish(Frame(1,10));
            PumpUntil(host,20,() => host.Tracks.ContainsKey(id),"burst guest arrived");
            host.StartCampaign(501,30);
            PumpUntil(guest,40,() => guest.CampaignSeed==501,"burst campaign offered");
            host.ConfirmLayout(97);
            guest.ConfirmLayout(97);
            guest.Pump(50);
            PumpUntil(host,60,() => host.Playing,"burst host accepted layout");
            PumpUntil(guest,70,() => guest.Playing,"burst guest entered");

            var pose = Frame(2,80);
            var gun = new HeldGun(77,pose.Head,pose.Head,90);
            var gear = new Appearance { Height=1.7f, Count=3 };
            for (int i=0;i<3;i++)
            {
                gear.Items[i]=81;
                gear.Scale[i]=1;
                gear.Mounts[i]=new TrackedPose(.02f*i,0,0,0,0,0,1);
            }
            ShotRequest shot = default;
            host.ShotReceived += request => shot=request;
            for (int batch=1;batch<=stop;batch++)
            {
                uint stamp = (uint)(20+60*batch);
                bool swap = batch>1;
                gear.LeftStack=swap ? 3 : 0;
                gear.RightStack=swap ? 0 : 3;
                guest.Publish(new PoseFrame((uint)batch+1,stamp,pose.Head,pose.LeftHand,pose.RightHand,
                    swap ? default : gun,swap ? gun : default));
                PumpUntil(host,stamp+5,() => host.Tracks[id].Latest.TimeMilliseconds==stamp,"burst hands arrived");

                // Lose both outfit copies in batch 2, then lose two coins
                // and the gun in batch 3. Batch 4 can repair one coin and gun.
                long before = host.Accepted+host.Rejected;
                guest.PublishLook(gear,0,omitDirect:swap);
                int missing = batch==3 ? 2 : batch==4 ? 1 : 0;
                for (int i=0;i<3;i++)
                    guest.PublishPersonal(gear,i,(uint)(31+i),81,new ExtractedItem(101+i),omitDirect:i<missing);
                var parts = swap ? new[] {new ExtractedItem.Mount {Item=99,Seed=202}} :
                    Array.Empty<ExtractedItem.Mount>();
                guest.PublishPersonal(gear,Appearance.Capacity+(swap ? 1 : 0),90,77,
                    new ExtractedItem(201,null,new ExtractedItem.Weapon {Chamber=25,Mounts=parts}),omitDirect:batch>=3);
                guest.PublishPersonalRepair(gear);
                if (batch>=3) guest.PublishOutfitBackup(gear);
                int packets = 3-missing + (batch<3 ? 1 : 0) + 2 + (batch==2 ? 0 : 1);
                PumpUntil(host,stamp+10,() => host.Accepted+host.Rejected>=before+packets,"burst records arrived");
                Check(host.Tracks[id].LatestOutfitSequence==batch &&
                    host.Looks[id].Sequence[0]==(batch==2 ? 1 : batch),"outfit loss boundary "+batch);
                if (!swap)
                {
                    Check(guest.RequestShot(77,25,pose.Head,95,new ShotModifiers(.5f,99),token:90),"send burst shot");
                    PumpUntil(host,100,() => shot.Sequence==1,"burst shot received");
                }
                Check(host.OwnsShot(shot) && host.AwaitingShotDevices(shot,swap)==(batch!=4),
                    "only a confirmed fitted pistol resolves the waiting shot in batch "+batch);
            }

            var expected = new HashSet<uint>();
            if (stop>=3) expected.Add(33);
            if (stop==4) expected.UnionWith(new uint[] {31,32,90});
            var originals = new HashSet<uint>(expected);
            host.DropWearable = (_,_,_,_,_) => false;
            host.SpawnPersonal = (content,item,point) =>
            {
                if (content==77)
                    Check(point.Equals(pose.RightHand) && expected.Remove(90) && item.Seed==201 &&
                        item.Gun?.Chamber==25 && item.Gun.Mounts.Length==1 && item.Gun.Mounts[0].Item==99 &&
                        item.Gun.Mounts[0].Seed==202,"only repaired right pistol can transfer");
                else
                    Check(content==81 && point.Equals(pose.LeftHand) && item.Seed>=101 && item.Seed<=103 &&
                        expected.Remove((uint)(item.Seed-70)),"confirmed left stack child once");
                return true;
            };
            long deadline = host.Tracks[id].ReceivedAt+PoseSession.EquipmentGraceMs;
            host.Pump(deadline-1);
            Check(expected.SetEquals(originals),"no early burst drops");
            host.Pump(deadline);
            host.Pump(deadline+500);
            Check(expected.Count==0,"exact burst transfers at deadline "+stop);
            bool restored=false;
            guest.RestorePosition = (_,_) => restored=true;
            guest.RemoveWearable = (token,sequence) => Check(sequence==stop && originals.Remove(token),
                "retire only transferred burst tokens once");
            var parked = host.Accepted+host.Rejected;
            guest.Publish(Frame(6,(uint)deadline+600));
            PumpUntil(host,deadline+610,() => host.Accepted+host.Rejected>parked,"burst rejoin pose");
            PumpUntil(guest,deadline+620,() => restored && originals.Count==0,"exact burst receipt "+stop);
            long acknowledged=host.Accepted;
            PumpUntil(host,deadline+630,() => host.Accepted>acknowledged,"burst receipt acknowledged");
            uint now = (uint)deadline+700;
            guest.Publish(new PoseFrame(7,now,pose.Head,pose.LeftHand,pose.RightHand,rightGun:gun));
            PumpUntil(host,now+10,() => !host.Parked(id) && host.Tracks[id].Latest.Sequence==7,"burst resumed");
            Check(host.Tracks[id].Latest.RightGun.Token==90 &&
                host.OwnsShot(new ShotRequest(id,2,now,77,25,pose.Head,token:90))==(stop!=4),
                "returning shooter keeps only an untransferred pistol");
        }
        Trial(2);
        Trial(3);
        Trial(4);
        Console.WriteLine("PASS missing outfit copies, excess loss and recovered stack, shot evidence and transfer receipts");
    }
}
