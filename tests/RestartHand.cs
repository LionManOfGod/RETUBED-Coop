using System;
using System.Net;
using RetubedCoop;

static partial class Program
{
    static void RestartHand()
    {
        // The bare teleport pose has no grip. It is not a deliberate release.
        foreach (int gap in new[] { 30000, 30001, 29999 })
        {
            const uint build = 97, hub = build ^ 0x434F4F50u;
            var key = Guid.NewGuid();
            var profile = Guid.NewGuid();
            var bind = new IPEndPoint(IPAddress.Loopback,0);
            using var host = new PoseSession(key,hub,bind) { CampaignEnabled=true };
            using var first = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
            using var fresh = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
            using var buyer = new PoseSession(key,hub,bind,host.LocalEndpoint) { CampaignEnabled=true };
            host.SetProfile(Guid.NewGuid());
            first.SetProfile(profile);
            fresh.SetProfile(profile);
            ulong id = first.LocalId;
            buyer.SetProfile(Guid.NewGuid());
            var guests = gap>=30000 ? new[] { first,buyer } : new[] { first };
            foreach (var guest in guests)
            {
                guest.Publish(Frame(1,10));
                guest.Pump(10);
            }
            PumpUntil(host,20,()=>host.Tracks.Count==guests.Length && host.ProfilesReady,"hand party admitted");
            host.StartCampaign(501,30);
            host.ConfirmLayout(97);
            foreach (var guest in guests)
            {
                PumpUntil(guest,40,()=>guest.CampaignSeed==501,"hand campaign offered");
                guest.ConfirmLayout(97);
                guest.Pump(50);
            }
            PumpUntil(host,60,()=>host.Playing,"hand campaign started");
            foreach (var guest in guests) PumpUntil(guest,70,()=>guest.Playing,"hand party playing");

            var head = new TrackedPose(0,1.7f,0,0,0,0,1);
            var left = new TrackedPose(-.2f,1.4f,.4f,0,0,0,1);
            var right = new TrackedPose(.2f,1.4f,.4f,0,0,0,1);
            var gun = new ItemLease(7);
            uint epoch = gun.Epoch;
            var grip = new Grip(gun.Id,epoch);
            int releases = 0;
            host.SharedGraceExpired += owner =>
            {
                Check(owner==id && ++releases==1,"one expiry for the original hand owner");
                if (gun.Owner==owner) gun.Release();
            };
            void BuyerPose(long now,Grip claim=default)
            {
                buyer.Publish(new PoseFrame((uint)now,buyer.PacketTime(now),head,left,right,rightGrip:claim));
                PumpUntil(host,now,()=>host.Tracks.TryGetValue(buyer.LocalId,out var other) &&
                    other.Latest.Sequence==now,"second player's right hand tracked");
                buyer.Pump(now);
            }
            void Drive(long now)
            {
                // Match the host guard for an already driven body before Resolve.
                if (gun.Owner!=0 && (host.HoldEquipment(gun.Owner,now,gun) ||
                    host.HoldRestartLease(gun,now))) return;
                gun.Resolve(host.Tracks,now,right,_=>true,(_,_)=>true,(_,_)=>true);
            }
            foreach (uint stamp in new uint[] { 100, 1100 })
            {
                first.Publish(new PoseFrame(stamp,stamp,head,left,right,rightGrip:grip));
                PumpUntil(host,stamp,()=>host.Tracks.TryGetValue(id,out var old) && old.Latest.Sequence==stamp,
                    "original right grip");
                Drive(stamp);
                Check(gun.ConfirmedHolder(host.Tracks,stamp)==id,"live shared hand");
            }
            var track = host.Tracks[id];
            long accepted = track.ReceivedAt+gap;
            var ticket = first.CaptureGuestTicket(build,0,0,"level",124);
            first.Dispose();
            if (gap>=30000)
            {
                BuyerPose(2000);
                BuyerPose(4000);
                BuyerPose(6000);
            }
            host.Pump(6100);
            Drive(6100);
            Check(host.Parked(id) && gun.Owner==id && gun.Hand==Side.Right,"parked hand remains reserved");
            bool restored = false;
            fresh.RestorePosition = (pose,_)=>restored=pose.Equals(head);
            long t = accepted-310;
            if (gap>=30000)
                for (long tick=8000; tick<t; tick+=2000) BuyerPose(tick);
            fresh.BeginRejoin(ticket,t);
            fresh.Pump(t);
            PumpUntil(host,t+10,()=>{ fresh.Pump(t+20); return fresh.RejoinConfirmed; },"hand restart confirmed");
            fresh.CheckLoadedFacility(97,t+30);
            fresh.Pump(t+30);
            PumpUntil(host,t+40,()=>{ fresh.Pump(t+50); return fresh.RejoinLayoutVerified; },"hand layout verified");
            fresh.TrackRejoin(t+100,head,left,right);
            PumpUntil(host,t+110,()=>{ fresh.Pump(t+120); return host.RouteChanges==1; },"hand route authenticated");
            fresh.TrackRejoin(t+200,head,left,right);
            PumpUntil(host,t+210,()=>track.NextResume!=0,"hand anchor offered");
            PumpUntil(fresh,t+220,()=>restored,"hand owner teleported");
            PumpUntil(host,t+230,()=>track.ResumedThrough==fresh.RejoinSequence,"hand anchor acknowledged");
            fresh.TrackRejoin(t+300,head,left,right);
            PumpUntil(host,accepted,()=>host.Tracks.ContainsKey(id),"first post-teleport hand pose accepted");
            Check(track.Latest.RightGrip.Id==0 && track.RestartReceipt!=null && !fresh.Playing,
                "bare pose before signed health confirmation");
            if (gap>=30000)
            {
                Check(releases==1 && gun.Owner==0 && gun.Hand==Side.None && gun.Epoch==epoch+1,
                    "deadline releases hand before Drive at " + gap);
                Drive(accepted);
                host.Pump(accepted+1);
                Drive(accepted+1);
                Check(releases==1 && gun.Owner==0 && gun.Epoch==epoch+1,"deadline releases only once");
                Check(host.PublishHealth(id,new HealthSnapshot(3,73)),"confirm late hand restart");
                PumpUntil(fresh,accepted+10,()=>fresh.Playing,"late hand owner resumed");
                void LateGrip(uint sequence,long now)
                {
                    fresh.Publish(new PoseFrame(sequence,fresh.PacketTime(now),head,left,right,
                        rightGrip:grip.WithTrigger(255)));
                    PumpUntil(host,now,()=>track.Latest.Sequence==sequence,"old epoch grip delivered");
                    Check(track.Latest.RightGrip.Id==gun.Id && track.Latest.RightGrip.Epoch==epoch &&
                        track.Latest.RightGrip.Trigger==255,"stale squeeze really reached the host");
                    Drive(now);
                }
                LateGrip(fresh.RejoinSequence+1,accepted+40);
                Check(gun.Owner==0 && gun.Epoch==epoch+1 && !SharedGunInput.Confirmed(gun,host.Tracks,accepted+40),
                    "stale hand cannot reacquire a loose gun");
                BuyerPose(accepted+60,new Grip(gun.Id,epoch+1));
                Drive(accepted+60);
                Check(gun.ConfirmedHolder(host.Tracks,accepted+60)==buyer.LocalId,"live hand takes released gun");
                LateGrip(fresh.RejoinSequence+2,accepted+90);
                host.Pump(accepted+91);
                Drive(accepted+91);
                Check(releases==1 && gun.Owner==buyer.LocalId && gun.Hand==Side.Right && gun.Epoch==epoch+1 &&
                    gun.ConfirmedHolder(host.Tracks,accepted+91)==buyer.LocalId &&
                    SharedGunInput.Confirmed(gun,host.Tracks,accepted+91) &&
                    host.Tracks[buyer.LocalId].Latest.RightGrip.Trigger==0,
                    "late original squeeze cannot steal control from the new hand at " + gap);
                continue;
            }
            Check(releases==0 && gun.Owner==id && gun.Epoch==epoch,"early hand survived Pump");
            Drive(accepted);
            Drive(accepted+250);
            Check(gun.Owner==id && gun.Hand==Side.Right && gun.Epoch==epoch &&
                gun.ConfirmedHolder(host.Tracks,accepted+250)==0,"bare restart anchor must reserve the hand without grip authority");
            Check(track.Accept(new PoseFrame(track.Latest.Sequence+1,track.Latest.TimeMilliseconds+1,
                head,left,right,movement:PoseFrame.MovementSample),accepted+251),"first empty live sample");
            Drive(accepted+1000);
            Check(gun.Owner==id && host.HoldEquipment(id,accepted+1000,gun),
                "tracking interrupted while the restart grip can still be confirmed");
            Check(host.HoldEquipment(id,accepted+1001) && !host.HoldEquipment(id,accepted+1001,gun),
                "another tracking gap cannot extend this unconfirmed hand");
            Drive(accepted+1001);
            Check(gun.Owner==0 && gun.Epoch==epoch+1,"release the expired hand during tracking loss");
        }
        Console.WriteLine("PASS hand expiry at 30000 and 30001 ms with stale grip before and after takeover");
        RestartHandChecks();
        Console.WriteLine("PASS shared right hand frozen during restart confirmation only before expiry");
    }
}
