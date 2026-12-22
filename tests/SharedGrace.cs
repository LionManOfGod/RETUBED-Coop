using System;
using System.Net;
using RetubedCoop;

static partial class Program
{
    static void SharedGrace()
    {
        // The private inventory is empty. No drop receipt forces a second
        // acknowledgment when the post-teleport pose crosses the deadline.
        foreach (int offset in new[] { -1, 0, 1, 2 })
        {
            var key = Guid.NewGuid();
            var bind = new IPEndPoint(IPAddress.Loopback,0);
            using var host = new PoseSession(key,20,bind) { CampaignEnabled=true };
            using var guest = new PoseSession(key,20,bind,host.LocalEndpoint) { CampaignEnabled=true };
            ulong player = guest.LocalId;
            guest.Publish(Frame(1,10));
            PumpUntil(host,20,()=>host.Tracks.ContainsKey(player),"shared guest admitted");
            host.StartCampaign(501,30);
            PumpUntil(guest,40,()=>guest.CampaignSeed==501,"shared campaign offered");
            host.ConfirmLayout(97);
            guest.ConfirmLayout(97);
            guest.Pump(50);
            PumpUntil(host,60,()=>host.Playing,"shared campaign started");
            PumpUntil(guest,70,()=>guest.Playing,"shared guest entered");

            var head = new TrackedPose(0,1.7f,0,0,0,0,1);
            var hip = ItemLease.Hip(head,Side.LeftHip);
            var right = new TrackedPose(.2f,1.3f,.3f,0,0,0,1);
            var gun = new ItemLease(7);
            void Pose(uint sequence,long now,Grip grip=default) =>
                guest.Publish(new PoseFrame(sequence,(uint)now,head,hip,right,leftGrip:grip));
            void Resolve(long now)
            {
                if (!host.HoldEquipment(player,now))
                    gun.Resolve(host.Tracks,now,hip,_=>true,(_,_)=>true);
            }
            int callbacks = 0;
            host.SharedGraceExpired += owner =>
            {
                Check(owner==player && ++callbacks==1,"one shared expiry for the returning owner");
                if (gun.Owner==owner) gun.Release();
            };
            Pose(2,80);
            PumpUntil(host,90,()=>host.Tracks.TryGetValue(player,out var t) && t.Latest.Sequence==2,
                "original hip pose received");
            var track = host.Tracks[player];
            long deadline = track.ReceivedAt+30000;
            gun.Resume(player,Side.LeftHip,track.ReceivedAt);
            Resolve(90);
            uint epoch = gun.Epoch;
            var stale = new Grip(gun.Id,epoch,255);
            host.Pump(3200);
            Resolve(3200);
            Check(host.Parked(player) && gun.Owner==player && gun.Stored,"parked hip remains reserved");
            int restores = 0;
            guest.RestorePosition = (point,_)=>{ Check(point.Equals(head),"restore frozen hip owner"); restores++; };
            Pose(3,deadline-200);
            PumpUntil(host,deadline-190,()=>track.NextResume!=0,"offer shared owner anchor");
            PumpUntil(guest,deadline-180,()=>restores==1,"teleport before grace expires");
            PumpUntil(host,deadline-170,()=>track.ResumedThrough==3,"acknowledge anchor while parked");
            Resolve(deadline-1);
            Check(host.Parked(player) && callbacks==0 && gun.Owner==player && gun.Stored && gun.Epoch==epoch,
                "early acknowledgment alone leaves the original lease intact");

            if (offset==2)
            {
                // An ordinary parked update already released this lease.
                host.Pump(deadline);
                Resolve(deadline);
                Check(gun.Owner==0 && gun.Epoch==epoch+1,"parked expiry releases once");
            }
            long at = deadline+offset;
            Pose(4,at,stale);
            PumpUntil(host,at,()=>host.Tracks.ContainsKey(player) && track.Latest.Sequence==4,
                "accept post-teleport pose on the chosen tick");
            Check(track.Latest.LeftGrip.Epoch==epoch && restores==1,"old grip really arrived");
            Resolve(at);
            if (offset<0)
            {
                Check(callbacks==0 && gun.Epoch==epoch && gun.Hand==Side.Left &&
                    gun.ConfirmedHolder(host.Tracks,at)==player,"draw at 29999 ms keeps the original lease");
                continue;
            }
            Check((offset==2 || callbacks==1) && gun.Owner==0 && gun.Hand==Side.None && gun.Epoch==epoch+1 &&
                gun.ConfirmedHolder(host.Tracks,at)==0,"expired grip cannot draw or authorize a transaction");
            Pose(5,at+33,new Grip(gun.Id,epoch+1));
            PumpUntil(host,at+33,()=>track.Latest.Sequence==5,"fresh grip with released epoch");
            Resolve(at+33);
            host.Pump(at+34);
            Resolve(at+34);
            Check(gun.Epoch==epoch+1 && gun.Hand==Side.Left && gun.ConfirmedHolder(host.Tracks,at+34)==player,
                "legitimate pickup survives subsequent updates without a second release");
        }
        Console.WriteLine("PASS shared hip draw at 29999 ms, same-tick expiry at 30000/30001 ms and fresh lease pickup");
    }
}
