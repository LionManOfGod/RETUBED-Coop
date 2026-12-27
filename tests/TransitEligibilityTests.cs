using System;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void TransitEligibilityTests()
    {
        bool Valid(int version,bool? rescue,uint? rooms) =>
            TransitEligibility.Valid(version,rescue,rooms,false,null);
        bool Guest(int version,bool? rescue,uint? rooms,uint? host) =>
            TransitEligibility.Valid(version,rescue,rooms,true,host);

        foreach (int version in new[]{1,2})
        {
            Check(Valid(version,null,null) && Guest(version,null,null,0x1f),"legacy checkpoint without decisions");
            Check(!Valid(version,false,null) && !Valid(version,null,0) && !Valid(version,true,1),
                "legacy checkpoint cannot claim newer decisions");
        }
        Check(!Valid(0,null,null) && !Valid(5,true,31),"invalid checkpoint version");
        Check(!Valid(3,null,null) && !Valid(3,true,1) && !Valid(3,null,0),"v3 requires only the rescue flag");
        Check(!Valid(4,null,null) && !Valid(4,false,null) && !Valid(4,null,0),"v4 requires both fields");
        Check(!Guest(3,true,null,null) && !Guest(4,false,0,null),"missing host decision");
        foreach (uint invalid in new[]{32u,0x80000001u,uint.MaxValue})
        {
            bool bit = (invalid & 1u) != 0;
            Check(!Valid(4,bit,invalid) && !Guest(3,bit,null,invalid) &&
                !Guest(4,bit,invalid,invalid),"unknown eligibility bit");
        }

        for (uint mask=0;mask<=31;mask++)
        {
            bool bit = (mask & 1u) != 0;
            Check(Valid(3,bit,null) && Guest(3,bit,null,mask) && !Guest(3,!bit,null,mask),
                "v3 checks only bit zero");
            Check(Valid(4,bit,mask) && !Valid(4,!bit,mask) && !Guest(4,!bit,mask,mask),
                "v4 must retain the matching v3 decision");
            for (uint host=0;host<=31;host++)
                Check(Guest(4,bit,mask,host)==(mask==host),"exact v4 guest and host agreement");
        }

        // Bits five and up hold the host's level size in steps of ten percent.
        for (int percent=0;percent<=310;percent+=10)
        {
            uint word = PoseSession.WithLevelSize(0x15,percent);
            bool good = percent == 0 || (percent >= 50 && percent <= 300);
            Check(PoseSession.LevelSizeOf(word)==percent && (word & PoseSession.RoomEligibilityMask)==0x15 &&
                PoseSession.ValidStageValue(word)==good && Valid(4,true,word)==good &&
                Guest(4,true,word,word)==good && Guest(3,true,null,word)==good,"level size range");
        }
        for (int off=0;off<64;off++)
        {
            uint word = PoseSession.WithLevelOptions(PoseSession.WithLevelSize(0x15,150),off);
            Check(PoseSession.LevelOptionsOf(word)==off && PoseSession.LevelSizeOf(word)==150 &&
                (word & PoseSession.RoomEligibilityMask)==0x15 && Valid(4,true,word) && Guest(4,true,word,word) &&
                (off==0 || !Guest(4,true,word,PoseSession.WithLevelSize(0x15,150))),"level options range");
        }
        for (int on=0;on<4;on++)
        {
            uint word = PoseSession.WithLevelExtras(PoseSession.WithLevelOptions(PoseSession.WithLevelSize(0x15,150),63),on);
            Check(PoseSession.LevelExtrasOf(word)==on && PoseSession.LevelOptionsOf(word)==63 && Valid(4,true,word) &&
                (on==0 || !PoseSession.ValidStageValue(word|1u<<16|1u<<17)),"level extras range");
        }
        Check(!PoseSession.ValidStageValue(1u<<23),"no third level extra");
        Check(!PoseSession.ValidStageValue(1u<<16) && !PoseSession.ValidStageValue(uint.MaxValue),"unknown stage bits");
        Check(!new CaptiveSnapshot(32,0).Valid(PoseSession.WithLevelOptions(0,63)),"level options are not captives");
        Check(!Guest(4,true,PoseSession.WithLevelSize(1,150),PoseSession.WithLevelSize(1,100)),"guest checkpoint size must match host");
        Check(!new CaptiveSnapshot(32,0).Valid(PoseSession.WithLevelSize(0,50)),"level size is not a captive");

        void Recover(int version,bool? rescue,uint? rooms,uint live,uint expected)
        {
            Check(Valid(version,rescue,rooms),"valid host recovery");
            int reads = 0;
            uint ReadFlags() { reads++; return live; }
            var session = Guid.NewGuid();
            var transition = Guid.NewGuid();
            var local = new IPEndPoint(IPAddress.Loopback,0);
            const uint hub = 1234u ^ 0x434F4F50u;
            using var host = new PoseSession(session,hub,local) {
                CampaignEnabled=true,
                CaptureRoomEligibility=()=>TransitEligibility.Restore(rescue,rooms,ReadFlags)
            };
            using var guest = new PoseSession(session,hub,local,host.LocalEndpoint) {
                CampaignEnabled=true,
                CaptureRoomEligibility=()=>throw new Exception("guest sampled flags during recovery")
            };
            host.SetProfile(Guid.NewGuid());
            guest.SetProfile(Guid.NewGuid());
            guest.Publish(Frame(1,10));
            guest.Pump(10);
            Check(SpinWait.SpinUntil(() => {
                host.Pump(20);
                return host.Tracks.ContainsKey(guest.LocalId) && host.ProfilesReady;
            },1000),"checkpoint peers registered");

            host.StartCampaign(777,30,CampaignRoute.Shuffled | 1u,transition,2);
            Check(SpinWait.SpinUntil(() => { guest.Pump(40); return guest.CampaignSeed.HasValue; },1000),
                "checkpoint Load received");
            Check(reads==(version==4 ? 0 : 1) && host.RoomEligibility==expected &&
                guest.RecoveryKey==transition && guest.StageNumber==2 && guest.RoomEligibility==expected &&
                Guest(version,rescue,rooms,guest.RoomEligibility),"recovered decision before generation");
        }
        Recover(1,null,null,0x12,0x12);
        Recover(2,null,null,0x0d,0x0d);
        Recover(3,false,null,0x1f,0x1e);
        Recover(3,true,null,0x14,0x15);
        Recover(4,false,0,0x1f,0);
        Recover(4,true,0x19,0x06,0x19);
        // Freeze the size before the first Load, then repeat it after a retry.
        Recover(4,true,PoseSession.WithLevelSize(0x15,150),0,PoseSession.WithLevelSize(0x15,150));
        Console.WriteLine("PASS v1-v4 transit eligibility, legacy capture and exact guest Load agreement");
    }
}
