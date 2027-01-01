using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void GuestRejoinTests()
    {
        var key = Guid.NewGuid();
        var profile = Guid.NewGuid();
        const uint build = 1234, hub = build ^ 0x434F4F50u;
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(key, hub, bind) { CampaignEnabled = true };
        host.SetProfile(Guid.NewGuid());
        host.CaptureRoomEligibility = () => 0x0cu; // Pocket and Fashion
        PoseSession Client(Guid owner)
        {
            var peer = new PoseSession(key, hub, bind, host.LocalEndpoint) { CampaignEnabled = true };
            peer.SetProfile(owner);
            return peer;
        }

        // Queue actual game messages without pumping the loopback server.
        Socket LocalSocket(PoseSession peer) => (Socket)typeof(PoseSession).GetField("socket",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(peer);
        byte[] DelayNext(PoseSession sender, Action send)
        {
            var destination = LocalSocket(host);
            Check(destination.Available == 0,"unexpected traffic before hold");
            send();
            Check(destination.Poll(1000000,SelectMode.SelectRead),"missing delayed message");
            EndPoint from = new IPEndPoint(IPAddress.Any,0);
            var data = new byte[2048];
            int count = destination.ReceiveFrom(data,ref from);
            Check(from.Equals(sender.LocalEndpoint) && count > 0,"wrong sender");
            return data.AsSpan(0,count).ToArray();
        }

        using var original = Client(profile);
        void Pump(PoseSession peer, long now) { Thread.Sleep(15); peer.Pump(now); }
        original.Publish(Frame(1,10));
        original.Pump(10);
        Pump(host,20);
        host.StartCampaign(-123,30);
        Pump(original,40);
        host.ConfirmLayout(97);
        original.ConfirmLayout(97);
        original.Pump(50);
        Pump(host,60);
        Pump(original,70);
        original.Publish(Frame(33,200));
        int shots = 0;
        host.ShotReceived += _ => shots++;
        original.RequestShot(101,202,Frame(33,200).RightHand,200);
        var originalLook = new Appearance { Height = 1.8f, Count = 5, GridCount = 2 };
        originalLook.Worn[3] = 95;
        originalLook.WearTokens[3] = 20;
        originalLook.WearSeeds[3] = -330;
        originalLook.PocketMasks[3] = 7;
        originalLook.Worn[4] = 96;
        originalLook.WearTokens[4] = 22;
        originalLook.PocketMasks[4] = 24;
        for (int i=1; i<5; i++)
        {
            originalLook.Items[i] = 78;
            originalLook.Scale[i] = 1;
            originalLook.Mounts[i] = new TrackedPose(0,0,0,0,0,0,1);
        }
        originalLook.Items[0] = 77;
        originalLook.Scale[0] = 1;
        originalLook.Mounts[0] = new TrackedPose(0,-.4f,0,0,0,0,1);
        original.PublishLook(originalLook,0);
        original.PublishPersonal(originalLook,0,21,77,new ExtractedItem(-440,new[] {(31u,false),(32u,true)}));
        // Equal seeds across two stacks must keep their distinct tokens and carriers.
        foreach (int i in new[] {4,1,3,1,2})
            original.PublishPersonal(originalLook,i,(uint)(22+i),78,new ExtractedItem(-450));
        original.Ping(PingKind.Location,1,2,3,100);
        original.SendVoice(new byte[VoicePacket.Payload],200);
        original.SendVoice(new byte[VoicePacket.Payload],201);
        Pump(host,210);
        Check(shots == 1 && host.Looks[original.LocalId].Sequence[0] == 1,"original shot and appearance");
        Check(host.Tracks[original.LocalId].LastPing == 1 && host.Tracks[original.LocalId].Voice.Newest == 1,
            "original action counters");
        GuestTicket Ticket() => original.CaptureGuestTicket(build,0,0,"facility",123);
        var valid = Ticket();
        Check(valid != null, "active guest captured");
        var wallets = new Wallets();
        int withdrawals = 0;
        Check(wallets.Deposit(valid.Player,12,50),"fund reconnect fixture");
        host.WithdrawalRequested += (who,machine,amount,pose) =>
        {
            Check(who == valid.Player && machine == 3 && amount == 20 &&
                wallets.Withdraw(who,amount,() => true),"wrong buyer or amount");
            withdrawals++;
        };
        host.PublishBalances(wallets);
        Pump(original,215);
        Pump(host,216);
        int scans = 0;
        host.Scanned += (who,box,epoch,amount,hand) =>
        {
            Check(who == valid.Player && box == 4 && epoch == 1 && amount == 5,"wrong checkout");
            scans++;
        };
        var scanner = Frame(33,200).Head;
        var oldPose = DelayNext(original,() => original.Publish(new PoseFrame(100,850,scanner,scanner,scanner)));
        var oldPing = DelayNext(original,() => Check(original.Ping(PingKind.Danger,1,2,3,850),"queued ping"));
        var oldScan = DelayNext(original,() => Check(original.ScanOffer(4,1,5,scanner,850),"queued scan"));
        var oldShot = DelayNext(original,() => Check(original.RequestShot(101,202,Frame(100,850).RightHand,850),"queued shot"));
        var oldOutfit = DelayNext(original,() => original.PublishLook(originalLook,0));
        var oldVoice = DelayNext(original,() => Check(original.SendVoice(new byte[VoicePacket.Payload],850),"queued voice"));
        var oldPayment = DelayNext(original,() => Check(original.Withdraw(3,20,850),"queued withdrawal"));
        using var wrong = Client(Guid.NewGuid());
        wrong.WatchMenuBoard();
        bool rejected = false;
        try { wrong.BeginRejoin(valid,220); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "different local profile rejected");
        Check(wrong.WatchingMenuBoard,"invalid ticket changed menu scope");

        var moved = Ticket();
        moved.Port = moved.Port == 65535 ? 65534 : moved.Port + 1;
        using var redirected = Client(profile);
        bool changedHost = false;
        try { redirected.BeginRejoin(moved,225); }
        catch (InvalidOperationException) { changedHost = true; }
        Check(changedHost && host.Tracks[valid.Player].Latest.Sequence == 33 && host.RouteChanges == 0 &&
            shots == 1 && withdrawals == 0 && wallets.Balance(valid.Player) == 50,"changed host affected guest");
        Console.WriteLine("PASS N1.03 changed host and wrong profile refused with seat and wallet intact");
        using var guest = Client(profile);
        // Ordinary Connect arms the Hub watch before StartGuestReturn
        // switches directly into the saved facility, bypassing BeginTravel.
        guest.WatchMenuBoard();
        guest.BeginRejoin(valid,230);
        Check(!guest.WatchingMenuBoard && guest.AllowsStockGrip(Side.Left,true,null),
            "a cold guest carried a Hub shop restriction into the facility");
        guest.Pump(230);
        Pump(host,240);
        Pump(guest,250);
        var prior = host.Tracks[valid.Player];
        bool OriginalUnchanged() => prior.Latest.Sequence == 33 && prior.Shots.Newest == 1 &&
            prior.Voice.Newest == 1 && prior.LastPing == 1 && !prior.LastScan.HasValue && !prior.LastWithdrawal.HasValue &&
            host.Looks[valid.Player].Sequence[0] == 1 && host.RouteChanges == 0 && shots == 1 && scans == 0 &&
            withdrawals == 0 && wallets.Balance(valid.Player) == 50;
        Check(!guest.RejoinConfirmed && host.Tracks.Count == 1 && OriginalUnchanged(), "occupied seat unavailable");
        Console.WriteLine("PASS N1.03 occupied seat refused without changing counters");
        var invalid = new Action<GuestTicket>[] {
            t => t.Stage++, t => t.Layout++, t => t.Seed++, t => t.Options ^= 1,
            t => t.RouteKey[0] ^= 1, t => t.Leader++, t => t.Room++, t => t.Profile = Guid.NewGuid()
        };
        var altered = Array.ConvertAll(invalid, change => { var t = Ticket(); change(t); return t; });
        // Retain the silent socket to simulate a delayed old process packet.
        Pump(host,3300);
        Check(host.Parked(valid.Player), "original process silent");
        foreach (var ticket in altered)
        {
            using var other = Client(ticket.Profile);
            other.BeginRejoin(ticket,0);
            other.Pump(0);
            Pump(host,3400);
            Pump(other,100);
            Check(!other.RejoinConfirmed && host.Parked(valid.Player) && OriginalUnchanged(), "host rejects mismatched ticket");
            other.Pump(15000);
            Check(other.TravelFailed, "unanswered probe expires");
        }
        var oldJoin = DelayNext(guest,() => guest.Pump(3500));
        LocalSocket(guest).SendTo(oldJoin,host.LocalEndpoint);
        Pump(host,3510);
        Pump(guest,3520);
        Check(guest.RejoinConfirmed && guest.LocalId == valid.Player && guest.AnchorSequence == 33 &&
            guest.AnchorTime == 200 && !guest.Playing && !guest.TravelFailed, "fresh guest receives anchor");
        guest.Publish(Frame(34,400));
        Pump(host,3600);
        Check(host.RouteChanges == 0 && host.Parked(valid.Player), "probe cannot claim the parked player");

        guest.CheckLoadedFacility(97,3700);
        guest.Pump(3700);
        Pump(host,3710);
        Pump(guest,3720);
        Check(guest.RejoinLayoutVerified && !guest.Playing && host.Parked(valid.Player), "separate post-load proof");
        using var mismatch = Client(profile);
        mismatch.BeginRejoin(valid,3800);
        mismatch.Pump(3800);
        Pump(host,3810);
        Pump(mismatch,3820);
        mismatch.CheckLoadedFacility(98,3900);
        Check(mismatch.TravelFailed && !mismatch.RejoinLayoutVerified, "wrong generated layout");
        int teleports = 0;
        var anchor = Frame(33,200);
        guest.RestorePosition = (head,height) => {
            Check(head.X == anchor.Head.X && head.Z == anchor.Head.Z && height > 1, "original parked head");
            teleports++;
        };
        void Sample(long now)
        {
            var frame = teleports == 0 ? Frame(450,1) : anchor;
            guest.TrackRejoin(now,frame.Head,frame.LeftHand,frame.RightHand);
            Pump(host,now+10);
            Pump(guest,now+20);
            Pump(host,now+30);
        }
        Sample(4000);
        Check(host.RouteChanges == 1 && host.Parked(valid.Player) && !guest.Playing, "challenged new endpoint");
        Sample(4200);
        Check(teleports == 1 && host.Parked(valid.Player) && !guest.Playing, "teleport before activation");
        // Delay the first post-teleport pose at the host while old health
        // from its genuine socket arrives at the new endpoint.
        guest.TrackRejoin(4400,anchor.Head,scanner,scanner);
        var delayed = new byte[HealthSnapshot.Size];
        Check(new HealthSnapshot(8,100).Encode(delayed,key.ToByteArray(),valid.Room,valid.Player),"old health");
        var socket = (System.Net.Sockets.Socket)typeof(PoseSession).GetField("socket",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(host);
        socket.SendTo(delayed,guest.LocalEndpoint);
        Pump(guest,4405);
        Check(host.Parked(valid.Player) && !guest.Playing && guest.TakeRetained() == null &&
              !guest.LocalHealth.HasValue,"old health cannot activate a parked guest");
        Pump(host,4410);
        Pump(guest,4420);
        Check(host.Tracks[valid.Player].Latest.Head.X == anchor.Head.X && !guest.Playing &&
              guest.RejoinSequence == 36 && guest.RejoinTime > 200, "post-teleport pose before health");
        // Record two real type 10 frames, one before each confirmation. Exercise
        // the exact replay boundary and sequence wrap without a long-running session.
        var receiver = (System.Net.Sockets.Socket)typeof(PoseSession).GetField("socket",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(guest);
        typeof(PoseSession).GetField("doorSequence",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            .SetValue(host,uint.MaxValue - 2u);
        byte[] HoldDoor(uint expected, uint freed)
        {
            host.PublishDoors(new byte[] { 0 },new uint[] { 7 },new CaptiveSnapshot(12,freed));
            var bytes = new byte[2048];
            int size;
            do
            {
                Check(receiver.Poll(1000000,System.Net.Sockets.SelectMode.SelectRead),"host sent delayed door");
                size = receiver.Receive(bytes);
            } while (bytes[3] != 10);
            Check(PosePacket.Read(bytes,32) == expected,"held the expected door frame");
            Array.Resize(ref bytes,size);
            return bytes;
        }
        var olderDoor = HoldDoor(uint.MaxValue-1u,0);
        Check(host.PublishHealth(valid.Player,new HealthSnapshot(9,0,Life.Down,27000)), "send original downed state");
        // Lose the first confirmation and deliver a damaged copy from the
        // same host. A later health publication must be enough to recover.
        var datagram = new byte[2048];
        int length;
        do
        {
            Check(receiver.Poll(1000000,System.Net.Sockets.SelectMode.SelectRead),"restart confirmation sent");
            length = receiver.Receive(datagram);
        } while (datagram[3] != 56);
        const int floor = HealthSnapshot.Size + 4;
        Check(length == floor+4+32 && PosePacket.Read(datagram,floor) == uint.MaxValue-1u,
            "confirmation carries latest published door sequence");
        datagram[floor] ^= 1;
        socket.SendTo(datagram,length,System.Net.Sockets.SocketFlags.None,guest.LocalEndpoint);
        long rejectedFloor = guest.Rejected;
        Check(SpinWait.SpinUntil(() => { guest.Pump(4430); return guest.Rejected>rejectedFloor; },1000) &&
            !guest.Playing && !guest.LocalHealth.HasValue,"altered door floor cannot activate a restart");
        datagram[floor] ^= 1;
        datagram[length-1] ^= 1;
        socket.SendTo(datagram,length,System.Net.Sockets.SocketFlags.None,guest.LocalEndpoint);
        Pump(guest,4440);
        Check(!guest.Playing && guest.TakeRetained() == null,"damaged confirmation cannot unlock gear");
        var equalDoor = HoldDoor(uint.MaxValue,4);
        Check(host.PublishHealth(valid.Player,new HealthSnapshot(9,0,Life.Down,27000)), "repeat restart confirmation");
        Pump(guest,4450);
        Check(guest.Playing && guest.LocalHealth?.Phase == Life.Down && guest.LocalHealth?.Remaining == 27000 &&
            teleports == 1 && !guest.TravelFailed, "downed guest resumes without free revive");
        int doors = 0, locks = 0;
        guest.DoorsReceived += (bytes,offset,count,state) =>
        {
            Check(PosePacket.Read(bytes,32)==0 && count==1 && bytes[offset]==3 &&
                state.Known==12 && state.Freed==12 && state.Leaving==4,"only the post-restart mixed merchant update may apply");
            doors++;
        };
        guest.CoinLocksReceived += (bytes,offset,count) =>
        {
            Check(count==1 && PosePacket.Read(bytes,offset)==9,"only post-restart coin locks may apply");
            locks++;
        };
        void Delay(byte[] frame,long now)
        {
            long rejected = guest.Rejected;
            socket.SendTo(frame,guest.LocalEndpoint);
            Check(SpinWait.SpinUntil(() => { guest.Pump(now); return guest.Rejected>rejected; },1000) &&
                doors==0 && locks==0,"door frame at or below the retry floor rejected before callbacks");
        }
        Delay(olderDoor,4451);
        Delay(equalDoor,4452);
        host.PublishDoors(new byte[] { 3 },new uint[] { 9 },new CaptiveSnapshot(12,12,4));
        Check(SpinWait.SpinUntil(() => { guest.Pump(4453); return doors!=0; },1000) && doors==1 && locks==1,
            "first post-restart wrapped door and coin update delivered once");
        Console.WriteLine("PASS restart receipt rejects prior and equal door snapshots across retry and wrap");
        // Facility wrist publications intentionally have no Hub visibility.
        var facilityOrders = OrderCard.Pack(Array.Empty<OrderCard>());
        host.PublishOrders(facilityOrders);
        Check(SpinWait.SpinUntil(() =>
        {
            guest.Pump(4454);
            return guest.OrderBoard != null;
        },1000) && guest.OrderBoard.AsSpan().SequenceEqual(facilityOrders),
            "menu readiness suppressed the resumed facility wrist");
        var kept = guest.TakeRetained();
        Check(kept != null && kept[3]?.Token == 20 && kept[3].Seed == -330 &&
            kept[Appearance.PhysicalSlots]?.Carrier == 3 && kept[Appearance.PhysicalSlots].Snapshot.Seed == -440 &&
            kept[Appearance.PhysicalSlots].Snapshot.Rounds[1].Fired && guest.TakeRetained() == null,
            "pre-deadline restart returns belt and exact ammunition once");
        for (int i=1; i<5; i++)
        {
            var member = kept[Appearance.PhysicalSlots+i];
            Check(member?.Token == (uint)(22+i) && member.Snapshot.Seed == -450 && member.Content == 78 &&
                member.Carrier == (i<3 ? 3 : 4) && member.Grid == (i>=3),"stack owner before drop deadline");
        }
        Console.WriteLine("PASS pre-deadline restart preserves equal-seed belt and grid members");
        var active = host.Tracks[valid.Player];
        Check(active.PredatesResume(850) && active.Latest.TimeMilliseconds - 850 < 500,
            "old payment must be inside ordinary age window at " + active.Latest.TimeMilliseconds);
        void RejectOld(string channel,byte[] data)
        {
            foreach (var sender in new[] {original,guest})
            {
                var before = host.Rejected;
                LocalSocket(sender).SendTo(data,host.LocalEndpoint);
                Pump(host,4460);
                Check(host.Rejected == before+1 && host.Tracks.Count == 1 &&
                    ReferenceEquals(host.Tracks[valid.Player],active) && host.RouteChanges == 1 &&
                    active.Latest.Sequence == 36 && active.Shots.Newest == 1 && shots == 1 &&
                    host.Looks[valid.Player].Sequence[0] == 1 && host.Looks[valid.Player].Height == 1.8f &&
                    active.Voice.Newest == 1 && active.LastPing == 1 && active.LastWithdrawal == null && active.LastScan == null && scans == 0 &&
                    withdrawals == 0 && wallets.Balance(valid.Player) == 50,
                    "delayed " + channel + " changed a counter on " + (sender == guest ? "new route" : "old route"));
            }
            Console.WriteLine("PASS N1.03 rejected delayed " + channel + " on both endpoints with unchanged counters");
        }
        RejectOld("join",oldJoin);
        RejectOld("pose",oldPose);
        RejectOld("shot",oldShot);
        RejectOld("outfit",oldOutfit);
        RejectOld("voice",oldVoice);
        RejectOld("withdrawal",oldPayment);
        RejectOld("scan",oldScan);
        RejectOld("ping",oldPing);
        guest.Publish(Frame(37,guest.PacketTime(4480)));
        guest.RequestShot(101,202,anchor.RightHand,4480);
        var resumedLook = new Appearance { Height = 1.75f };
        guest.RestoreAppearanceCounters((parts,_) => Array.Copy(parts,resumedLook.Sequence,3));
        guest.PublishLook(resumedLook,0);
        guest.Ping(PingKind.Location,1,2,3,4480);
        guest.SendVoice(new byte[VoicePacket.Payload],4480);
        Pump(host,4500);
        Check(shots == 2 && host.Looks[valid.Player].Height == 1.75f && host.Looks[valid.Player].Sequence[0] == 2,
            "first shot and clothing update survive restart");
        Check(host.Tracks[valid.Player].LastPing == 2 && host.Tracks[valid.Player].Voice.Newest == 2,
            "rejoined voice and ping continue old counters on the corrected clock");
        Check(host.Tracks[valid.Player].Latest.Sequence == 37, "next guest pose continues sequence");
        Console.WriteLine("PASS N1.03 accepted fresh pose 37, shot 2, outfit 2, voice 2 and ping 2");
        original.Publish(Frame(100,10000));
        Pump(host,4505);
        Check(host.Tracks[valid.Player].Latest.Sequence == 37 && host.RouteChanges == 1,
            "original endpoint cannot replace the active returning guest");
        original.Dispose();
        host.PublishHealth(valid.Player,new HealthSnapshot(10,1));
        host.PublishBalances(wallets);
        Pump(guest,4510);
        Check(guest.LocalHealth?.Health == 1, "ordinary health after rejoin");
        guest.Publish(new PoseFrame(38,guest.PacketTime(4520),scanner,scanner,scanner));
        Check(guest.ScanOffer(4,1,5,scanner,4520),"fresh scanner after revival");
        Check(guest.Withdraw(3,20,4520),"fresh withdrawal after revival");
        Pump(host,4530);
        host.PublishBalances(wallets);
        Pump(guest,4630);
        Pump(host,4640);
        Check(scans == 1 && active.LastScan == 1,"fresh scanner accepted only once");
        Console.WriteLine("PASS N1.03 fresh scan 1 accepted once after return");
        Check(withdrawals == 1 && wallets.Balance(valid.Player) == 30 && guest.LocalBalance == 30 &&
            active.LastWithdrawal == 1,"fresh transaction paid once through retransmission");
        Console.WriteLine("PASS N1.03 accepted fresh withdrawal 1 once, buyer balance 50 to 30");
        Pump(host,8000);
        Check(host.Parked(valid.Player), "repeat disconnect");
        using var late = Client(profile);
        late.BeginRejoin(valid,35000);
        late.Pump(35000);
        Pump(host,35010);
        Pump(late,35020);
        Check(late.RejoinConfirmed && host.Parked(valid.Player), "still parked after equipment grace");
        Check(late.AnchorSequence == 38 && withdrawals == 1 && wallets.Balance(valid.Player) == 30,
            "fresh probe after replay must recover the latest pose");
        Console.WriteLine("PASS N1.03 fresh join accepted after second disconnect at pose 38");
        host.PullExit(36000,handle:2);
        Pump(host,36010);
        Check(host.StageNumber == 1, "host advanced");
        late.CheckLoadedFacility(97,36011);
        late.Pump(36011);
        Pump(host,36012);
        Pump(late,36013);
        late.Pump(51011);
        Check(late.TravelFailed && !late.RejoinLayoutVerified, "host advanced while guest loaded");
        using var stale = Client(profile);
        stale.BeginRejoin(valid,36020);
        stale.Pump(36020);
        Pump(host,36030);
        Pump(stale,36040);
        Check(!stale.RejoinConfirmed && !host.Parked(valid.Player), "old facility closed");
        Console.WriteLine("PASS guest rejoin probe, position and downed state, occupied seat, mismatched tickets, timeout and stage change");
    }
}
