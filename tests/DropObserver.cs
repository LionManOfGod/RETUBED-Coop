using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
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
        gear.WearTokens[4] = 6;
        size = gear.Encode(malformed,key.ToByteArray(),12,guest.LocalId,0,90);
        Check(!parsed.Accept(malformed,size,0,90) && new Appearance().Accept(malformed,size,0,90,true),
            "only a host relay may hide a transferred pack with a valid grid mask");
        foreach (uint invalid in new uint[]{0,1025})
        {
            gear.WearTokens[4] = invalid;
            size = gear.Encode(malformed,key.ToByteArray(),12,guest.LocalId,0,90);
            Check(!parsed.Accept(malformed,size,0,90) && !parsed.Accept(malformed,size,0,90,true),
                "a hidden grid still needs its bounded carrier token");
        }
        gear.WearTokens[4] = 6;
        gear.PocketMasks[4] = 7;
        size = gear.Encode(malformed,key.ToByteArray(),12,guest.LocalId,0,90);
        Check(!parsed.Accept(malformed,size,0,90,true),"suppression cannot bypass overlapping carrier validation");
        gear.PocketMasks[4] = 6;
        gear.Worn[4] = 93;
        gear.WearTokens[0] = 1;
        size = gear.Encode(malformed,key.ToByteArray(),12,guest.LocalId,0,90);
        Check(!parsed.Accept(malformed,size,0,90) && !parsed.Accept(malformed,size,0,90,true),
            "an empty unmasked slot cannot claim a token");
        gear.WearTokens[0] = 0;
        gear.Worn[0] = 94;
        size = gear.Encode(malformed,key.ToByteArray(),12,guest.LocalId,0,90);
        Check(new Appearance().Accept(malformed,size,0,90),"unsupported visual-only headwear remains valid");
        gear.Worn[0] = 0;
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
        guest.RemoveWearable = (token,sequence) => cleared += token.ToString();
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
        foreach (bool paged in new[]{false,true})
        {
            gear.FittingCount = paged ? Appearance.MaxFittings : 0;
            for (int i=0;i<gear.FittingCount;i++)
                gear.Fittings[i]=new Appearance.Fitting { Parent=0,ParentId=79,Item=82,Pose=gear.Mounts[0] };
            guest.PublishLook(gear,0);
            Pump(paged ? 30840 : 30800);
            foreach (var filtered in new[]{host.Looks[guest.LocalId],visible})
                Check(filtered.Sequence[0]==gear.Sequence[0] && filtered.Worn[3]==0 && filtered.Worn[4]==0 &&
                    filtered.GridCount==2 && filtered.PocketMasks[3]==1 && filtered.PocketMasks[4]==6 &&
                    filtered.Items[0]==79 && filtered.FittingCount==gear.FittingCount,
                    "host and observer suppress retired carriers without changing pocket indices");
        }
        gear.FittingCount = 0;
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
        Pump(30880);
        Check(!viewer.Parked(guest.LocalId) && visible.RemovedGear==0 && visible.Items[0]==79 &&
            visible.Worn[3]==91 && visible.Worn[4]==93 && host.Looks[guest.LocalId].Worn[3]==91 &&
            host.Looks[guest.LocalId].Worn[4]==93,"same-model carrier replacements retain their new tokens");
        Console.WriteLine("PASS stale belt and backpack suppression, valid relay masks and same-model replacements");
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
        int probes = 0;
        bool CheckBatch(uint token,uint sequence)
        {
            uint other = token == 16 ? 17u : 16u;
            Check(guest.TransferredTogether(token,sequence,other) == true &&
                guest.TransferredTogether(token,sequence,18) == false &&
                guest.TransferredTogether(token,sequence,15) == false &&
                guest.TransferredTogether(token,sequence,7) == null &&
                guest.TransferredTogether(other,sequence,token) == null &&
                guest.TransferredTogether(token,unchecked(sequence+1u),other) == null,
                "batch includes both accepted peers, excludes rejected items and refuses stale identity");
            return true;
        }
        guest.CanRemoveWearable = (token,sequence) => { probes++; return CheckBatch(token,sequence); };
        var removeStack = guest.RemoveWearable;
        guest.RemoveWearable = (token,sequence) =>
        {
            CheckBatch(token,sequence);
            removeStack(token,sequence);
        };
        guest.Publish(Frame(12,123100));
        Pump(123100);
        guest.Publish(Frame(13,123200));
        Pump(123200);
        Check(copies==2 && declined==1 && cleared=="1716" && !host.Parked(guest.LocalId),
            "only successful stack members clear on rejoin");
        Check(probes == 2 && guest.TransferredTogether(16,gear.Sequence[0],17) == null,
            "membership is scoped to native preflight and removal");
        guest.CanRemoveWearable = null;
        guest.RemoveWearable = removeStack;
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
        gear.LeftStack = 2;
        size = gear.Encode(malformed,key.ToByteArray(),12,guest.LocalId,0,154250);
        Check(!parsed.Accept(malformed,size,0,154250),"carrier cannot claim a handheld stack");
        Array.Clear(gear.PocketMasks);
        Array.Clear(gear.WearTokens);
        Array.Clear(gear.Worn);
        gear.RightStack = 1;
        gear.Count = 3;
        size = gear.Encode(malformed,key.ToByteArray(),12,guest.LocalId,0,154300);
        Check(!parsed.Accept(malformed,size,0,154300),"one item cannot form a stack");
        gear.RightStack = 2;
        gear.Count = 4;
        gear.Items[3] = 81;
        gear.Mounts[3] = gear.Mounts[2];
        gear.Scale[3] = 1;
        size = gear.Encode(malformed,key.ToByteArray(),12,guest.LocalId,0,154350);
        Check(parsed.Accept(malformed,size,0,154350) && parsed.StackSide(0)==0 &&
            parsed.StackSide(1)==0 && parsed.StackSide(2)==1 && parsed.StackSide(3)==1,
            "dual stack side round trip");
        guest.Publish(Frame(17,154500));
        guest.PublishLook(gear,0);
        foreach (int i in new[]{3,1,0,2,3})
            guest.PublishPersonal(gear,i,(uint)(22+i),81,new ExtractedItem(300+i));
        Pump(154510);
        int hands = 0;
        host.SpawnPersonal = (content,item,point) =>
        {
            Check(content==81 && point.X==(item.Seed<302 ? -1 : 1),"drop at matching hand");
            hands++;
            return true;
        };
        Pump(184510);
        Pump(185020);
        cleared = "";
        guest.Publish(Frame(18,185100));
        Pump(185100);
        guest.Publish(Frame(19,185200));
        Pump(185200);
        Check(hands==4 && cleared=="25242322" && !host.Parked(guest.LocalId),"dual stack transfer");
        guest.Publish(Frame(20,185500));
        guest.PublishLook(gear,0);
        for (int i=0; i<4; i++)
            guest.PublishPersonal(gear,i,(uint)(26+i),81,new ExtractedItem(300+i));
        Pump(185510);
        var changed = Frame(21,185550);
        guest.Publish(new PoseFrame(changed.Sequence,changed.TimeMilliseconds,changed.Head,
            changed.LeftHand,changed.RightHand,leftGrip:new Grip(7,1)));
        Pump(185560);
        Pump(215560);
        Pump(216070);
        cleared = "";
        guest.Publish(Frame(22,216150));
        Pump(216150);
        guest.Publish(Frame(23,216250));
        Pump(216250);
        Check(hands==6 && cleared=="2928" && !host.Parked(guest.LocalId),
            "a newer shared grip supersedes only the left stack");
        // A busy native slot must defer the whole receipt, including the
        // already removable pocket item and the position correction.
        gear.LeftStack = gear.RightStack = 0;
        gear.Count = 2;
        gear.Worn[3] = 91;
        gear.WearTokens[3] = 30;
        gear.PocketMasks[3] = 3;
        var anchor = Frame(24,216500);
        guest.Publish(anchor);
        guest.PublishLook(gear,0);
        guest.PublishPersonal(gear,0,31,81,new ExtractedItem(401));
        guest.PublishPersonal(gear,1,32,81,new ExtractedItem(402));
        Pump(216510);
        int spawned = 0, refused = 0, restored = 0;
        bool busy = true;
        cleared = "";
        host.SpawnPersonal = (_,_,_) => { spawned++; return true; };
        host.DropWearable = (_,slot,_,_,_) =>
        {
            Check(slot==3 && spawned==2,"both items transfer before the belt");
            spawned++;
            return true;
        };
        int warnings = 0;
        guest.GearBlocked = _ => warnings++;
        guest.CanRemoveWearable = (token,sequence) =>
        {
            Check(sequence==gear.Sequence[0] && token>=30 && token<=32,"preflight only the current receipt");
            if (!busy || token!=31) return true;
            refused++;
            return false;
        };
        guest.RestorePosition = (head,_) =>
        {
            Check(!busy && head.Equals(anchor.Head),"teleport only to the approved anchor");
            restored++;
        };
        // Delay an actual pre-deadline response until the host has already
        // sent the final receipt for the same frozen pose.
        var socketField = typeof(PoseSession).GetField("socket",BindingFlags.Instance | BindingFlags.NonPublic);
        var client = (Socket)socketField.GetValue(guest);
        var server = (Socket)socketField.GetValue(host);
        byte[] CaptureOffer(uint sequence,uint time)
        {
            guest.Publish(Frame(sequence,time));
            var buffer = new byte[1200];
            int length = 0;
            PumpUntil(host,time,() =>
            {
                while (client.Poll(0,SelectMode.SelectRead))
                {
                    length = client.Receive(buffer);
                    if (length>=4 && buffer[3]==46) return true;
                }
                return false;
            },"missing resume response for pose "+sequence);
            Array.Resize(ref buffer,length);
            return buffer;
        }
        var empty = CaptureOffer(25,245900);
        Check(PosePacket.Read(empty,32)==anchor.Sequence && PosePacket.Read(empty,68+Appearance.DropSlots*4)==0 &&
            spawned==0,"pre-deadline response has no transfers");
        Pump(246510);
        server.SendTo(CaptureOffer(26,246600),guest.LocalEndpoint);
        PumpUntil(guest,246601,() => warnings==1,"blocked receipt arrived");
        guest.Publish(Frame(27,246700));
        Pump(246700);
        Check(warnings==1 && refused==1 && cleared=="" && restored==0 && spawned==3 && host.Parked(guest.LocalId),
            "one blocked pocket prevents partial removal, teleport and acknowledgement");
        long beforeReplay = guest.Rejected;
        server.SendTo(empty,guest.LocalEndpoint);
        PosePacket.Write(empty,32,anchor.Sequence-1);
        server.SendTo(empty,guest.LocalEndpoint);
        PumpUntil(guest,246750,() => guest.Rejected>=beforeReplay+2,"both stale offers arrived");
        Check(guest.Rejected==beforeReplay+2 && warnings==1 && restored==0 && cleared=="",
            "neither a shrinking receipt nor an earlier anchor can bypass blocked preflight");
        busy = false;
        int attempts = 0;
        guest.RemoveWearable = (token,sequence) =>
        {
            Check(sequence==gear.Sequence[0],"retry retains the original outfit sequence");
            if (token==31 && ++attempts==1) throw new NativeGearPendingException("Native release is still busy.");
            cleared += token.ToString();
        };
        server.SendTo(CaptureOffer(28,246800),guest.LocalEndpoint);
        PumpUntil(guest,246801,() => attempts==1,"first native cleanup attempted");
        Check(attempts==1 && restored==1 && cleared=="32" && host.Parked(guest.LocalId),
            "mid-apply refusal leaves the dependent belt untouched");
        // Queue two retries before either acknowledgement reaches the host.
        var firstRetry = CaptureOffer(29,247000);
        var secondRetry = CaptureOffer(30,247200);
        long guestAccepted = guest.Accepted, hostAccepted = host.Accepted;
        server.SendTo(firstRetry,guest.LocalEndpoint);
        server.SendTo(secondRetry,guest.LocalEndpoint);
        PumpUntil(guest,247210,() => guest.Accepted>=guestAccepted+2,"both cleanup retries arrived");
        PumpUntil(host,247220,() => host.Accepted>=hostAccepted+2,"both cleanup acknowledgements arrived");
        Check(host.Parked(guest.LocalId) && attempts==2 && restored==1 && cleared=="323130",
            "retries retire both items and belt once but still require a corrected pose");
        guest.Publish(Frame(30,247200));
        long beforeStalePose = host.Rejected;
        PumpUntil(host,247250,() => host.Rejected>beforeStalePose || !host.Parked(guest.LocalId),"stale pose arrived");
        Check(host.Parked(guest.LocalId),"replayed pose from unresolved cleanup cannot reactivate the guest");
        guest.Publish(Frame(31,247300));
        PumpUntil(host,247300,() => !host.Parked(guest.LocalId),"corrected pose arrived");
        Check(!host.Parked(guest.LocalId) && spawned==3 && restored==1 && cleared=="323130",
            "fresh pose resumes after successful removal with no duplicate drops");
        Console.WriteLine("PASS blocked preflight, delayed empty response and interrupted native cleanup retry");
        Console.WriteLine("PASS dual handheld stack drop positions and carrier conflict checks");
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
