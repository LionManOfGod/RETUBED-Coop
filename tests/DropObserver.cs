using System;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void DropObserver()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,12,bind) { CampaignEnabled=true };
        using var guest = new PoseSession(key,12,bind,host.LocalEndpoint) { CampaignEnabled=true };
        using var viewer = new PoseSession(key,12,bind,host.LocalEndpoint) { CampaignEnabled=true };
        void Pump(long now)
        {
            Thread.Sleep(15);
            host.Pump(now);
            Thread.Sleep(15);
            guest.Pump(now+1);
            viewer.Pump(now+1);
        }
        viewer.Publish(Frame(1,10));
        guest.Publish(Frame(1,10));
        Pump(20);
        host.StartCampaign(18,30);
        Pump(40);
        foreach (var peer in new[]{host,guest,viewer}) peer.ConfirmLayout(73);
        guest.Pump(50);
        viewer.Pump(50);
        Pump(60);
        Check(host.Playing && viewer.Playing && guest.Playing,"drop observer ready");
        viewer.Publish(Frame(2,70));
        Pump(80);
        var gear = new Appearance {Height=1.65f,Count=1};
        gear.Mounts[0] = new TrackedPose(.2f,-.5f,0,0,0,0,1);
        gear.Scale[0] = 1;
        gear.Items[0] = 78;
        gear.Worn[3] = 91;
        gear.WearTokens[3] = 3;
        gear.PocketMasks[3] = 1;
        var malformed = new byte[Appearance.MaxSnapshot];
        var parsed = new Appearance();
        gear.PocketMasks[2] = 1;
        gear.Worn[2] = 92;
        gear.WearTokens[2] = 4;
        int size = gear.Encode(malformed,key.ToByteArray(),12,guest.LocalId,0,90);
        Check(!parsed.Accept(malformed,size,0,90),"two rigs cannot claim the same pocket");
        gear.PocketMasks[2] = 2;
        size = gear.Encode(malformed,key.ToByteArray(),12,guest.LocalId,0,90);
        Check(!parsed.Accept(malformed,size,0,90),"missing pocket cannot be claimed");
        gear.PocketMasks[2] = gear.WearTokens[2] = gear.Worn[2] = 0;
        gear.GridCount = 1;
        size = gear.Encode(malformed,key.ToByteArray(),12,guest.LocalId,0,90);
        Check(!parsed.Accept(malformed,size,0,90),"belt pocket cannot masquerade as hidden backpack content");
        gear.Count = 3;
        gear.GridCount = 2;
        gear.Items[2] = 81;
        gear.Scale[2] = 1;
        gear.Mounts[2] = new TrackedPose(0,0,0,0,0,0,1);
        gear.Items[1] = 80;
        gear.Scale[1] = 1;
        gear.Mounts[1] = new TrackedPose(0,0,0,0,0,0,1);
        gear.PocketMasks[4] = 6;
        gear.Worn[4] = 93;
        gear.WearTokens[4] = 6;
        var mag = new ExtractedItem(42,new[] {(12u,false)});
        guest.Publish(Frame(2,90));
        guest.PublishLook(gear,0);
        guest.PublishPersonal(gear,0,2,78,mag);
        guest.PublishPersonal(gear,1,7,80,mag);
        guest.PublishPersonal(gear,2,9,81,new ExtractedItem(-719));
        guest.PublishPersonal(gear,2,10,81,new ExtractedItem(-720));
        Pump(100);
        int made = 0, belts = 0, packs = 0;
        host.DropWearable = (_,slot,_,_,_) => { Check(made==3 && (slot==3 || slot==4),"carriers wait for contents"); if (slot==3) belts++; else packs++; return true; };
        int loot = 0;
        host.SpawnPersonal = (content,item,_) =>
        {
            if (content==81)
            {
                Check(item.Seed==-719 && item.Gun==null && item.Rounds==null,"preserve original simple loot identity");
                loot++;
            }
            made++;
            return true;
        };
        string cleared = "";
        guest.RemoveWearable = token => cleared += token.ToString();
        for (uint t=2000;t<=30000;t+=2000)
        {
            viewer.Publish(Frame(t,t));
            Pump(t);
        }
        var visible = viewer.Looks[guest.LocalId];
        Check(viewer.Parked(guest.LocalId) && visible.RemovedGear==0 && made==0,"observer sees original for grace period");
        Check(visible.Count==3 && visible.VisibleCount==1 && visible.GridCount==2,"hidden magazine stays inside the pack");
        Pump(30100);
        Pump(30600);
        Check(visible.RemovedGear==((7u<<Appearance.PhysicalSlots) | 24u) && made==3 && belts==1 && packs==1,"observer clears one pocket on repeated drop notice");
        guest.Publish(Frame(3,30700));
        Pump(30700);
        guest.Publish(Frame(4,30800));
        Check(cleared=="97263" && loot==1,"clear pocket before removing rig");
        gear.Items[0] = 79;
        gear.WearTokens[3] = 5;
        gear.WearTokens[4] = 8;
        guest.PublishLook(gear,0);
        guest.PublishPersonal(gear,1,11,80,mag);
        guest.PublishPersonal(gear,2,12,81,new ExtractedItem(54));
        int rejected = 0;
        host.SpawnPersonal = (content,item,_) =>
        {
            if (content==80 && item.Seed==42) { made++; return true; }
            Check(content==81 && item.Seed==54,"only current loot reaches the host validator");
            rejected++;
            return false;
        };
        Pump(30800);
        Check(!viewer.Parked(guest.LocalId) && visible.RemovedGear==0 && visible.Items[0]==79,
            "returning guest can fill the cleared pocket with another item");
        Pump(61000);
        Check(made==4 && rejected==1 && belts==1 && packs==1,"failed restore keeps replacement pack private");
        guest.Publish(Frame(5,61100));
        Pump(61100);
        guest.Publish(Frame(6,61200));
        Pump(61200);
        Check(cleared=="9726311","remove only the successfully transferred magazine on partial failure");
        gear.Count = gear.GridCount = 0;
        gear.PocketMasks[4] = gear.WearTokens[4] = gear.Worn[4] = 0;
        gear.Worn[2] = 92;
        gear.WearTokens[2] = 13;
        gear.PocketMasks[2] = gear.PocketMasks[3] = 1u << Appearance.Capacity;
        size = gear.Encode(malformed,key.ToByteArray(),12,guest.LocalId,0,61300);
        Check(!parsed.Accept(malformed,size,0,61300),"two carriers cannot depend on the same hand");
        gear.PocketMasks[3] = 1u << (Appearance.Capacity+2);
        size = gear.Encode(malformed,key.ToByteArray(),12,guest.LocalId,0,61300);
        Check(!parsed.Accept(malformed,size,0,61300),"reject bits above the right hand");
        gear.PocketMasks[3] = 1u << (Appearance.Capacity+1);
        guest.Publish(Frame(7,61400));
        guest.PublishLook(gear,0);
        for (int i=0; i<=Appearance.Fingers; i++)
            gear.Hands[1][i] = new TrackedPose(0,0,0,0,0,0,1);
        gear.HeldItems[1] = 83;
        gear.HeldOffsets[1] = gear.Hands[1][0];
        guest.PublishLook(gear,2);
        guest.PublishPersonal(gear,Appearance.Capacity+1,14,83,mag);
        Pump(61410);
        host.SpawnPersonal = (content,item,point) =>
        {
            Check(content==83 && item.Seed==42 && point.Equals(Frame(7,61400).RightHand),"right hand drop");
            made++;
            return true;
        };
        host.DropWearable = (_,slot,_,_,_) =>
        {
            Check(made==5 && slot==3,"missing left hand keeps chest rig private");
            belts++;
            return true;
        };
        Pump(91410);
        Pump(91920);
        Check(made==5 && belts==2,"one held drop and its belt");
        guest.Publish(Frame(8,92000));
        // Delay the guest's receive pump so two anchor packets for the
        // same transfer arrive together. Both need acknowledgements.
        Thread.Sleep(15);
        host.Pump(92000);
        guest.Publish(Frame(9,92200));
        Thread.Sleep(15);
        host.Pump(92200);
        Thread.Sleep(15);
        guest.Pump(92210);
        guest.Publish(Frame(10,92300));
        Pump(92300);
        Check(!host.Parked(guest.LocalId),"replayed equipment receipt still acknowledges the anchor");
        Check(cleared=="9726311145","release right hand before belt, retain unresolved left tether");
        // Same catalog ID and seed are legal for distinct instances. Reorder
        // snapshots, repeat one, then reject the last child at spawn time.
        Array.Clear(gear.PocketMasks);
        Array.Clear(gear.WearTokens);
        Array.Clear(gear.Worn);
        gear.Count = gear.GridCount = 3;
        gear.Worn[4] = 93;
        gear.WearTokens[4] = 15;
        gear.PocketMasks[4] = 7;
        for (int i=0; i<3; i++) gear.Items[i] = 81;
        guest.Publish(Frame(11,92500));
        guest.PublishLook(gear,0);
        foreach (int i in new[] { 2, 0, 0, 1 })
            guest.PublishPersonal(gear,i,(uint)(16+i),81,new ExtractedItem(i==2 ? 222 : 111));
        Pump(92510);
        int copies = 0, declined = 0;
        host.SpawnPersonal = (content,item,_) =>
        {
            Check(content==81 && item.Gun==null && item.Rounds==null,"simple stacked loot");
            if (item.Seed==222) { declined++; return false; }
            Check(item.Seed==111,"unexpected stack member");
            copies++;
            return true;
        };
        host.DropWearable = (_,_,_,_,_) => throw new Exception("pack escaped incomplete stack");
        Pump(122510);
        Pump(123020);
        cleared = "";
        guest.Publish(Frame(12,123100));
        Pump(123100);
        guest.Publish(Frame(13,123200));
        Pump(123200);
        Check(copies==2 && declined==1 && cleared=="1716" && !host.Parked(guest.LocalId),
            "only successful stack members clear on rejoin");
        Array.Clear(gear.PocketMasks);
        Array.Clear(gear.WearTokens);
        Array.Clear(gear.Worn);
        gear.Count = 2;
        gear.GridCount = 0;
        gear.Worn[2] = 92;
        gear.WearTokens[2] = 19;
        gear.PocketMasks[2] = 3;
        guest.Publish(Frame(14,123500));
        guest.PublishLook(gear,0);
        foreach (int i in new[] { 1, 1, 0 })
            guest.PublishPersonal(gear,i,(uint)(20+i),81,new ExtractedItem(111));
        Pump(123510);
        int rigs = 0;
        host.DropWearable = (_,slot,_,_,_) =>
        {
            Check(slot==2 && copies==4,"rig waits for both visible members");
            rigs++;
            return true;
        };
        Pump(153510);
        Pump(154020);
        cleared = "";
        guest.Publish(Frame(15,154100));
        Pump(154100);
        guest.Publish(Frame(16,154200));
        Pump(154200);
        Check(copies==4 && rigs==1 && cleared=="212019" && !host.Parked(guest.LocalId),
            "visible stack members clear once before the rig");
        Console.WriteLine("PASS visible pocket stack with duplicate member delivery");
        Console.WriteLine("PASS equal-seed stack members, duplicate delivery and partial drop recovery");
        Console.WriteLine("PASS replayed drop receipts acknowledge without repeated item removal");
        Console.WriteLine("PASS drawn tether drop order, missing hand and overlapping carrier protection");
        Console.WriteLine("PASS declined loot keeps backpack and unconfirmed contents private");
        Console.WriteLine("PASS mixed backpack loot seed and duplicate snapshot rejection");
        Console.WriteLine("PASS hidden backpack slots, ordered cleanup and incomplete pack protection");
        Console.WriteLine("PASS loaded carrier drop, incomplete update and overlapping pocket rejection");
        Console.WriteLine("PASS third peer sees personal gear release and replacement after reconnect");
    }
}
