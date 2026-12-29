using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void Stock()
    {
        var path = Directory.CreateTempSubdirectory();
        try
        {
            var folder = Path.Combine(path.FullName,"slot-1");
            var db = new CampaignStock(folder);
            var shelf = new TrackedPose(.1f,1.2f,-2,0,0,0,1);
            var box = new CampaignStock.Box(new ItemState.Offer(11,2,250),shelf,"aisle");
            var boxes = new[] { box,box };
            db.Save("always",CampaignStock.Restock.Always,boxes);
            db.Save("level",CampaignStock.Restock.AfterLevel,boxes);
            db.Save("sold",CampaignStock.Restock.SoldOut,boxes);
            db.Save("never",CampaignStock.Restock.Never,Array.Empty<CampaignStock.Box>());
            db = new CampaignStock(folder);
            Check(db.Read("always") == null && db.Read("never").Count == 0 && db.Read("sold").Count == 2 &&
                new CampaignStock(Path.Combine(path.FullName,"slot-2")).Read("sold") == null,"stock rules and slot isolation");
            var copy = db.Read("level")[1];
            Check(copy.Offer.Product == 11 && copy.Offer.Quantity == 2 && copy.Offer.Price == 250 &&
                copy.Shelf.Y == 1.2f && copy.Section == "aisle","inventory, price and shelf round trip");
            using (var locked = new FileStream(Path.Combine(folder,"stores.bin.new"),FileMode.Create,FileAccess.Write,FileShare.None))
            {
                bool failed = false;
                try { db.Save("sold",CampaignStock.Restock.SoldOut,new[] { box }); } catch (IOException) { failed = true; }
                Check(failed && db.Read("sold").Count == 2 && new CampaignStock(folder).Read("sold").Count == 2,
                    "failed stock write retains previous shelves");
            }
            db.CompletedLevel();
            db = new CampaignStock(folder);
            Check(db.Read("level") == null && db.Read("never").Count == 0 && db.Read("sold").Count == 2,
                "only level-based vendors reset after extraction");
            db.Save("sold",CampaignStock.Restock.SoldOut,Array.Empty<CampaignStock.Box>());
            Check(new CampaignStock(folder).Read("sold") == null,"sold out shop resets on next visit");
            File.AppendAllText(Path.Combine(folder,"stores.bin"),"bad");
            bool malformed = false;
            try { new CampaignStock(folder); } catch (InvalidDataException) { malformed = true; }
            Check(malformed,"reject trailing stock data");
        }
        finally { path.Delete(true); }
        Console.WriteLine("PASS persistent store stock, slot isolation, failed writes and restock policy");
    }

    static void PrivateRooms()
    {
        var first = IPAddress.Parse("100.64.0.1");
        var last = IPAddress.Parse("100.127.255.255");
        var a = new PrivateRoom(first, last.ToString());
        var b = new PrivateRoom(last, first.ToString());
        Check(a.Code(12345) == "000000112345" && PrivateRoom.Group(a.Code(12345)) == "0000 0011 2345" &&
            b.Resolve(a.Code(12345), out var peer, out var selector) && peer.Equals(first) && selector == 12345 &&
            a.Resolve(b.Code(99999), out peer, out selector) && peer.Equals(last) && selector == 99999,
            "private keypad and address bounds");
        foreach (string invalid in new[] { null, "", "00000011234", "0000001123456", "00000011234x",
            "000000100000", "000000212345", "999999912345", b.Code(12345) })
            Check(!b.Resolve(invalid, out _, out _), "invalid or unknown private peer");
        foreach (string invalid in new[] { "", "100.63.255.255", "100.128.0.0", "192.168.1.1", "::1", first.ToString() })
        {
            try { new PrivateRoom(first, invalid); throw new Exception("invalid peer accepted"); }
            catch (ArgumentException) { }
        }
        var loop = PrivateRoom.LoopbackTrial();
        var key = Guid.NewGuid();
        using var room = new HubDiscovery(loop.Bind, 2, 12345, key, loop);
        using var probe = new HubDiscovery(loop.Bind, 2, 12345, Guid.Empty, loop, loop.Bind);
        using var wrong = new HubDiscovery(loop.Bind, 2, 12346, Guid.Empty, loop, loop.Bind);
        using var mismatch = new HubDiscovery(loop.Bind, 3, 12345, Guid.Empty, loop, loop.Bind);
        var results = Meet(room, 2500, probe, wrong, mismatch);
        Check(results[0].Route?.Address.Equals(loop.Bind) == true && results[0].Key == key &&
            results[1].Route == null && results[1].Key == Guid.Empty, "private unicast discovery");
        Check(results[2].Route == null && results[2].Key == Guid.Empty &&
            mismatch.BuildMismatch && !wrong.BuildMismatch && !probe.BuildMismatch, "private build mismatch");
        uint build = RoomBrowser.Build("mod 1", "game 1");
        Check(build == RoomBrowser.Build("mod 1", "game 1") && mismatch.Difference.Contains("Multiplayer") &&
            RoomBrowser.Differs(build, RoomBrowser.Build("mod 2", "game 1"), false) == "Other Multiplayer version" &&
            RoomBrowser.Differs(build, RoomBrowser.Build("mod 1", "game 2"), false) == "Other RETUBED version", "says which version differs");
        // The open room list, on the same host socket.
        using (var list = new RoomBrowser(loop, 2))
        using (var other = new RoomBrowser(loop, 3))
        {
            room.Players = 2;
            RoomBrowser.OwnVersion = "0.49.4";
            RoomBrowser.OwnAbout = "Raids <b>tonight</b>,  bring ammo!";
            list.Poll(0); other.Poll(0);
            Thread.Sleep(20); room.Poll(60, out _); Thread.Sleep(20);
            list.Poll(80); other.Poll(80);
            var outfits = new OutfitList();
            string red = OutfitList.Id(new byte[] { 1, 2, 3 }), blue = OutfitList.Id(new byte[] { 1, 2, 4 });
            Check(red == OutfitList.Id(new byte[] { 1, 2, 3 }) && red != blue && OutfitList.IsId(red) && OutfitList.Code(red).Length == 9 && OutfitList.Code(red) != OutfitList.Code(blue), "the same pictures have the same outfit ID");
            Check(!outfits.See(red, "Lion", false, 1) && !outfits.Approves(red) && outfits.See(red, "Li\ton", true, 2) && outfits.Approves(red), "approves new outfits by itself only when asked to");
            outfits.Set(blue, false, null, 3);
            Check(!outfits.See(blue, "Lion", true, 4) && !outfits.Approves(blue), "a hidden outfit stays hidden");
            var again = new OutfitList();
            again.Read(outfits.Write() + "junk\n");
            Check(again.Entries.Count == 2 && again.Approves(red) && !again.Approves(blue) && again.Entries[red].From == "Li on", "remembers the outfits");
            for (int i = 0; i < OutfitList.Most + 5; i++) again.See(OutfitList.Id(new[] { (byte)i, (byte)(i >> 8) }), "", true, 10 + i);
            Check(again.Entries.Count == OutfitList.Most && again.Entries.ContainsKey(blue) && !again.Approves(red), "forgets the oldest approvals first");
            again.ForgetApproved();
            Check(again.Entries.Count == 1, "forgets what was approved");
            Check(list.Rooms.Count == 1 && list.Rooms[0].Compatible && list.Rooms[0].Selector == 12345 &&
                list.Rooms[0].Players == 2 && list.Rooms[0].Address.Equals(loop.Bind), "listed room");
            Check(other.Rooms.Count == 1 && !other.Rooms[0].Compatible && other.Rooms[0].Selector == 0,
                "another build sees no room selector");
            Check(list.Rooms[0].About == "Raids btonight/b, bring ammo!" && other.Rooms[0].About == list.Rooms[0].About && RoomAbout.Clean(new string('a', 500)).Length == RoomAbout.Max &&
                RoomAbout.Preview("Raids tonight, bring ammo", 18) == "Raids tonight..." && RoomAbout.Preview("Raids", 18) == "Raids", "tells the description");
            RoomBrowser.OwnAbout = "";
            Check(list.Rooms[0].Runs == "v0.49.4" && other.Rooms[0].Runs == "v0.49.4" && new RoomBrowser.Room().Runs == "v0.49.3 or older" &&
                RoomBrowser.Answer(new byte[RoomBrowser.RequestSize], 0, 12345, 1).Length == RoomBrowser.ReplySize && RoomBrowser.Clean("0.49.4") == "0.49.4" &&
                RoomBrowser.Clean("<b>1.2.3") == "" && RoomBrowser.Clean("1.2") == "", "says the host's version");
            list.Poll(3000);
            Check(list.Rooms.Count == 1, "room stays through a lost reply");
            list.Poll(3700);
            Check(list.Rooms.Count == 0, "closed room leaves the list");
        }
        room.Dispose();
        using (var lan = new HubDiscovery(loop.Bind, 2, 123456, key))
        using (var list = new RoomBrowser(loop, 2))
        {
            list.Poll(0); Thread.Sleep(20); lan.Poll(20, out _); Thread.Sleep(20); list.Poll(40);
            Check(list.Rooms.Count == 0, "LAN rooms are not listed");
        }
        var local = new IPEndPoint(loop.Bind, 0);
        using var host = new PoseSession(key, 2, local, null, loop);
        using var guest = new PoseSession(key, 2, local, host.LocalEndpoint, loop);
        guest.Publish(Frame(1, 10));
        Thread.Sleep(20);
        host.Pump(20);
        Check(host.Tracks.ContainsKey(guest.LocalId), "private gameplay");
        try { using var bad = new PoseSession(key, 2, local, new IPEndPoint(first, 28761), loop);
            throw new Exception("unknown gameplay destination"); }
        catch (ArgumentException) { }
        try { using var bad = new HubDiscovery(IPAddress.Any, 2, 12345, key, loop);
            throw new Exception("wildcard private bind"); }
        catch (ArgumentException) { }
        Console.WriteLine("PASS private room codes, peer restrictions, discovery and gameplay");
    }

    static void Rewards()
    {
        var directory = Directory.CreateTempSubdirectory("coop-rewards-");
        try
        {
            var ids = Enumerable.Range(0,4).Select(_ => Guid.NewGuid()).ToArray();
            var slot = directory.FullName;
            var wallets = new Wallets();
            var loot = new[] { "rolled-item-one", "rolled-item-two" };
            for (int i = 0; i < ids.Length; i++)
            {
                var account = new CampaignAccount(slot, ids[i]);
                account.Save(i * 100, "original");
                var legacy = new CampaignAccount(slot, ids[i]);
                // Simulate interruption after only two accounts received the reward.
                if (i < 2) legacy.Reward("story", 23, 3, 4, 5, 11, loot);
            }
            for (int i = 0; i < ids.Length; i++)
            {
                ulong player = (ulong)(i + 1);
                var account = new CampaignAccount(slot, ids[i]);
                wallets.Bind(player, account);
                account.Reward("story", 23, 3, 4, 5, 11, loot);
                wallets.Refresh(player);
                var saved = new CampaignAccount(slot, ids[i]);
                Check(saved.Paid("story") && saved.Stash.Skip(1).SequenceEqual(loot) &&
                    saved.Balance == i * 100 + 23 && wallets.Balance(player) == saved.Balance &&
                    saved.Meat == 3 && saved.Metal == 4 && saved.Mustard == 5 && saved.Experience == 11 &&
                    saved.RewardId != Guid.Empty, "full four-player reward and replay protection");
                saved.Remove(1);
                saved.Reward("story", 23, 3, 4, 5, 11, loot);
                Check(saved.Stash.Count == 2 && saved.Balance == account.Balance, "withdrawn reward cannot be replayed");
                bool failed = false;
                try { saved.Reward("broken", 1,2,3,4,5,new[]{""}); }
                catch (InvalidDataException) { failed = true; }
                Check(failed && !saved.Paid("broken") && saved.Meat == 3 && saved.Experience == 11 &&
                    !new CampaignAccount(slot, ids[i]).Paid("broken"), "failed payout rolls back receipt and resources");
                string path = Path.Combine(slot, ids[i].ToString("N") + ".account");
                using (var stream = File.OpenWrite(path))
                    stream.SetLength(stream.Length - (40 + 4 + "story".Length));
                failed = false;
                try { new CampaignAccount(slot, ids[i]); } catch (InvalidDataException) { failed = true; }
                Check(failed, "missing receipt block cannot be mistaken for a legacy account");
            }
        }
        finally { directory.Delete(true); }
        Console.WriteLine("PASS full four-player rewards, interrupted payout replay and failed writes");
    }

    static void HubProfileAdmission()
    {
        var room = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(room, 1, bind);
        using var original = new UdpClient(bind);
        using var replacement = new UdpClient(bind);
        using var second = new PoseSession(room, 1, bind, host.LocalEndpoint);
        using var third = new PoseSession(room, 1, bind, host.LocalEndpoint);
        host.SetProfile(Guid.NewGuid());
        int joins = 0;
        host.ProfileJoined += (_, _) => joins++;
        var account = new byte[92];
        PosePacket.WriteHeader(account, room.ToByteArray(), 1, 18, 42);
        var profile = Guid.NewGuid();
        profile.ToByteArray().CopyTo(account, 32);
        void Pose(UdpClient sender, ulong id, uint sequence)
        {
            var packet = new PosePacket(id, Frame(sequence, sequence * 10));
            var bytes = new byte[PosePacket.Maximum];
            Check(packet.Encode(bytes, room.ToByteArray(), 1), "Hub admission pose");
            sender.Send(bytes, packet.Length, host.LocalEndpoint);
        }
        void Pump(long now) { Thread.Sleep(20); host.Pump(now); }

        Pose(original, 42, 1);
        original.Send(account, account.Length, host.LocalEndpoint);
        Pump(10);
        Check(joins == 0 && !host.ProfilesReady, "empty route key cannot bind a profile");
        account[48] = 7;
        original.Send(account, account.Length, host.LocalEndpoint);
        second.Publish(Frame(1, 10));
        third.Publish(Frame(1, 10));
        // The rest of a full room.
        var rest = new System.Collections.Generic.List<PoseSession>();
        while (rest.Count < PoseSession.MaxPeers - 3) { var one = new PoseSession(room, 1, bind, host.LocalEndpoint); rest.Add(one); one.Publish(Frame(1, 10)); }
        Pump(20);
        Pose(replacement, 43, 1);
        Pump(30);
        Check(host.Tracks.Count == PoseSession.MaxPeers && !host.Tracks.ContainsKey(43) &&
            joins == 1 && host.RewardGuests().Single() == 42, "full Hub preserves original party");

        Pump(RemoteTrack.TimeoutMs + 30);
        Check(host.Tracks.Count == 0 && !host.RewardGuests().Any(), "inactive Hub profile has no live route");
        foreach (var one in rest) one.Dispose();
        account[48] = 8;
        replacement.Send(account, account.Length, host.LocalEndpoint);
        Pose(replacement, 42, 2);
        Pump(RemoteTrack.TimeoutMs + 40);
        Check(host.Tracks.Count == 0 && !host.RewardGuests().Any() && joins == 1,
            "changed endpoint cannot inherit an expired Hub account with a different key");
        account[48] = 7;
        replacement.Send(account, account.Length, host.LocalEndpoint);
        Pose(replacement, 42, 2);
        Pump(RemoteTrack.TimeoutMs + 50);
        Check(host.Tracks[42].Latest.Sequence == 2 && host.ProfilesReady && joins == 1 &&
            host.RewardGuests().Single() == 42, "matching registration restores account without another join");
        original.Send(account, account.Length, host.LocalEndpoint);
        Pose(original, 42, 3);
        Pump(RemoteTrack.TimeoutMs + 60);
        Check(host.Tracks[42].Latest.Sequence == 2, "old endpoint cannot displace an active guest");
        // A fresh stream ID with only the public profile cannot take over.
        Pump(2 * RemoteTrack.TimeoutMs + 60);
        using var restarted = new PoseSession(room, 1, bind, host.LocalEndpoint);
        restarted.SetProfile(profile);
        restarted.Publish(Frame(1, 10));
        restarted.Pump(2 * RemoteTrack.TimeoutMs + 70);
        Pump(2 * RemoteTrack.TimeoutMs + 80);
        Check(!host.ProfilesReady && joins==1 && !host.RewardGuests().Any(),
            "new stream with another key cannot claim the parked account");
        Pose(replacement, 42, 3);
        Pump(2 * RemoteTrack.TimeoutMs + 90);
        Check(host.Tracks.ContainsKey(42) && host.RewardGuests().Single()==42 && joins==1,
            "unrelated stream cannot retire the original account");

        var data = Directory.CreateTempSubdirectory();
        try
        {
            using var owner = new PoseSession(room,1,bind);
            owner.SetProfile(Guid.NewGuid());
            int joined = 0;
            owner.ProfileJoined += (_,_) => joined++;
            using var first = new PoseSession(room,1,bind,owner.LocalEndpoint);
            first.SetProfile(profile,data.FullName);
            first.Publish(Frame(1,10));
            first.Pump(20);
            PumpUntil(owner,30,() => joined==1,"first persistent profile registered");
            owner.Pump(3100);
            using var fresh = new PoseSession(room,1,bind,owner.LocalEndpoint);
            fresh.SetProfile(profile,data.FullName);
            fresh.Publish(Frame(1,10));
            fresh.Pump(3200);
            PumpUntil(owner,3210,() => joined==2,"same local guest returns after lost disconnect");
            Check(owner.ProfilesReady && owner.RewardGuests().Single()==fresh.LocalId,
                "fresh process recovers only its own timed-out account");
            first.Publish(Frame(2,3220));
            Thread.Sleep(15);
            owner.Pump(3230);
            Check(!owner.Tracks.ContainsKey(first.LocalId),"retired stream stays retired");
        }
        finally { data.Delete(true); }
        Console.WriteLine("PASS full Hub, timed-out profile ownership and valid route recovery");
    }

    static void Accounts()
    {
        HubProfileAdmission();
        Stock();
        Rewards();
        RewardJournalTests();
        PartyRewards();
        PrivateRooms();
        var key = Guid.NewGuid();
        using (var room = new HubDiscovery(IPAddress.Loopback, 91, 654321, key))
        using (var match = new HubDiscovery(IPAddress.Loopback, 91, 654321, Guid.Empty))
        using (var wrongCode = new HubDiscovery(IPAddress.Loopback, 91, 654320, Guid.Empty))
        using (var wrongBuild = new HubDiscovery(IPAddress.Loopback, 92, 654321, Guid.Empty))
        {
            var results = Meet(room, 2500, match, wrongCode, wrongBuild);
            Check(results[0].Route?.Port == 28761 && results[0].Key == key && results[1].Route == null &&
                results[2].Route == null && results[2].Key == Guid.Empty && wrongBuild.BuildMismatch &&
                !match.BuildMismatch && !wrongCode.BuildMismatch && room.Failures >= 1, "LAN room selection");
        }
        SecureRooms();
        Console.WriteLine("PASS LAN station discovery, wrong code and build mismatch");

        var path = Directory.CreateTempSubdirectory("retubed-account-");
        try
        {
            Guid profile = CampaignAccount.Profile(path.FullName);
            var slot = Path.Combine(path.FullName, "slot-1");
            var account = new CampaignAccount(slot, profile);
            var wallets = new Wallets();
            wallets.Bind(7, account);
            Check(wallets.Deposit(7, 11, 100) && !wallets.Deposit(7, 11, 100), "single deposit");
            account.Save(account.Balance, "item-one", "item-two");
            Check(!wallets.Withdraw(7, 40, () => false), "failed payout");
            Check(new CampaignAccount(slot, profile).Balance == 100, "durable refund");
            Check(wallets.Withdraw(7, 30, () => true), "successful payout");
            var reopened = new CampaignAccount(slot, CampaignAccount.Profile(path.FullName));
            var next = new Wallets();
            next.Bind(97, reopened);
            Check(next.Balance(97) == 70 && reopened.Stash.Count == 2 && reopened.Stash[1] == "item-two",
                "new session restores wallet and stash");
            Check(new CampaignAccount(slot, Guid.NewGuid()).Stash.Count == 0 &&
                new CampaignAccount(Path.Combine(path.FullName, "slot-2"), profile).Balance == 0, "slot and owner isolation");
            bool failed = false;
            try { reopened.Save(60, ""); } catch (InvalidDataException) { failed = true; }
            Check(failed && reopened.Balance == 70 && new CampaignAccount(slot, profile).Balance == 70,
                "incomplete save preserves committed state");
            var staged = Path.Combine(slot, profile.ToString("N") + ".account.new");
            using (var locked = new FileStream(staged, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            {
                failed = false;
                try { reopened.Remove(1); } catch (IOException) { failed = true; }
                Check(failed && reopened.Stash.Count == 2 && reopened.Stash[1] == "item-two" &&
                    new CampaignAccount(slot, profile).Stash.Count == 2, "debit rollback on locked save");
            }
            reopened.Remove(1);
            var reduced = new CampaignAccount(slot, profile);
            Check(reduced.Stash.Count == 1 && reduced.Stash[0] == "item-one" && reduced.Balance == 70,
                "deployed item debited without changing wallet");
            Check(!next.Reserve(97,71) && !next.Reserve(97,0) && next.Reserve(97,70) &&
                next.Balance(97) == 0 && !next.Reserve(97,1) && !next.Withdraw(97,1,() => true) &&
                new CampaignAccount(slot,profile).Balance == 70, "pending loadout leaves save intact and blocks ATM double spend");
            next.Cancel(97);
            Check(next.Balance(97) == 70 && !next.Commit(97), "cancelled campaign releases funds");
            Check(next.Reserve(97,40) && next.Deposit(97,8,5) && next.Balance(97) == 35 &&
                !next.Deposit(97,9,int.MaxValue-35) && next.Withdraw(97,15,() => true) &&
                next.Balance(97) == 20, "ATM transactions preserve held balance");
            using (var locked = new FileStream(staged,FileMode.OpenOrCreate,FileAccess.Write,FileShare.None))
            {
                failed = false;
                try { next.Commit(97); } catch (IOException) { failed = true; }
                Check(failed && next.Balance(97) == 20 && new CampaignAccount(slot,profile).Balance == 60,
                    "failed loadout charge preserves hold and disk balance");
            }
            Check(next.Commit(97) && !next.Commit(97) && next.Balance(97) == 20 &&
                new CampaignAccount(slot,profile).Balance == 20, "loadout payment commits once");
            var bridge = Path.Combine(path.FullName, "transit");
            var original = new CampaignAccount(bridge,profile);
            original.Save(17,"same");
            var transitEntries = original.StageTravel("same","mag","same");
            var reopenedTravel = new CampaignAccount(bridge,profile);
            var links = transitEntries.Select(t => reopenedTravel.BindTravel(profile,original.TravelIndex(t),t.Json)).ToArray();
            foreach (var attempt in new[] { (Guid.NewGuid(),1,"same"), (profile,-1,"same"),
                (profile,4,"same"), (profile,2,"changed") })
            {
                bool refused = false;
                try { reopenedTravel.BindTravel(attempt.Item1,attempt.Item2,attempt.Item3); }
                catch (InvalidDataException) { refused = true; }
                Check(refused,"invalid travel reference accepted");
            }
            // Hub deposits may append while a recovery waits for its original party.
            // Rebinding identical records must still address the original positions.
            reopenedTravel.Save(reopenedTravel.Balance,"later","same");
            var retryTravel = new CampaignAccount(bridge,profile);
            foreach (var record in links)
            {
                int index = reopenedTravel.TravelIndex(record);
                var retry = retryTravel.BindTravel(profile,index,record.Json);
                Check(retryTravel.TravelIndex(retry) == index,"append shifted a recovery lease");
            }
            reopenedTravel.FinishTravel(links[0]);
            reopenedTravel.FinishTravel(links[2]);
            bool staleTicket = false;
            try { reopenedTravel.FinishTravel(links[2]); } catch (InvalidOperationException) { staleTicket = true; }
            Check(staleTicket && reopenedTravel.Stash.SequenceEqual(new[]{"same","mag","later","same"}),"debit by record identity after index shift");
            reopenedTravel.FinishTravel(links[1]);
            var verified = new CampaignAccount(bridge,profile);
            Check(verified.Balance==17 && verified.Stash.SequenceEqual(new[]{"same","later","same"}),"rebind preserves preexisting duplicate gear");
            Console.WriteLine("PASS travel lease rebind, wrong owner, changed inventory and duplicate items");
            var travelSlot = Path.Combine(path.FullName, "travel");
            var travel = new CampaignAccount(travelSlot, profile);
            travel.Save(50, "pistol");
            var tickets = travel.StageTravel("pistol","rig","pistol");
            var interrupted = new CampaignAccount(travelSlot, profile);
            Check(interrupted.Stash.SequenceEqual(new[] {"pistol","pistol","rig","pistol"}) &&
                interrupted.Balance == 50, "interrupted travel restores full guest inventory");
            bool rejected = false;
            try { interrupted.FinishTravel(tickets[0]); } catch (InvalidOperationException) { rejected = true; }
            Check(rejected, "reopened account cannot use the old travel token");
            travel.FinishTravel(tickets[0]);
            travel.Save(55,"other");
            var lockedPath = Path.Combine(travelSlot,profile.ToString("N")+".account.new");
            using (var locked = new FileStream(lockedPath,FileMode.OpenOrCreate,FileAccess.Write,FileShare.None))
            {
                failed = false;
                try { travel.FinishTravel(tickets[2]); } catch (IOException) { failed = true; }
                Check(failed && travel.Stash.Count == 4, "travel debit rollback");
            }
            travel.FinishTravel(tickets[2]);
            var recovered = new CampaignAccount(travelSlot,profile);
            Check(recovered.Balance == 55 && recovered.Stash.SequenceEqual(new[] {"pistol","rig","other"}),
                "only unrestored gear remains after partial travel");
            rejected = false;
            try { travel.FinishTravel(tickets[0]); } catch (InvalidOperationException) { rejected = true; }
            Check(rejected, "repeated completion cannot debit identical gear");
            travel.FinishTravel(tickets[1]);
            Check(new CampaignAccount(travelSlot,profile).Stash.SequenceEqual(new[] {"pistol","other"}),
                "all completed travel records removed exactly once");
            Console.WriteLine("PASS interrupted travel, partial restoration, duplicate gear and debit rollback");
            var rescue = new HostExtraction(travelSlot, travel, _ => {});
            using (var locked = new FileStream(lockedPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            {
                rescue.Defer(new[] {"rig","rig"});
                rescue.Retry(0);
                Check(rescue.Count == 1 && travel.Stash.Count == 2, "failed retry keeps complete batch pending");
            }
            var journal = Directory.GetFiles(Path.Combine(travelSlot,profile.ToString("N")+".extractions"),"*.account").Single();
            var copy = File.ReadAllBytes(journal);
            travel.Save(91, "later");
            var live = new CampaignAccount(travelSlot,profile);
            rescue = new HostExtraction(travelSlot,live, _ => {});
            Check(!File.Exists(journal) && rescue.Count == 0 && live.Balance == 91 &&
                live.Stash.SequenceEqual(new[] {"pistol","other","later","rig","rig"}), "recover against latest account");
            File.WriteAllBytes(journal,copy);
            var replay = new CampaignAccount(travelSlot,profile);
            rescue = new HostExtraction(travelSlot,replay, _ => {});
            Check(!File.Exists(journal) && rescue.Count == 0 && replay.Stash.SequenceEqual(live.Stash) &&
                replay.Balance == 91, "interrupted journal cleanup cannot pay twice");
            var denied = Path.Combine(travelSlot,"denied");
            var fallback = new CampaignAccount(denied,profile);
            var warnings = 0;
            rescue = new HostExtraction(denied,fallback, _ => warnings++);
            // A regular file at the journal directory path prevents creation.
            File.WriteAllText(Path.Combine(denied,profile.ToString("N")+".extractions"),"blocked");
            using (var locked = new FileStream(Path.Combine(denied,profile.ToString("N")+".account.new"),
                FileMode.OpenOrCreate,FileAccess.Write,FileShare.None))
            {
                rescue.Defer(new[] {"pack"});
                rescue.Retry(0);
                Check(warnings > 0 && rescue.Count == 1 && fallback.Stash.Count == 0, "warn and retain in memory");
            }
            rescue.Retry(4999);
            Check(rescue.Count == 1, "avoid retrying locked files each frame");
            rescue.Retry(5000);
            Check(rescue.Count == 0 && new CampaignAccount(denied,profile).Stash.Single() == "pack",
                "memory batch recovers even while journal remains blocked");
            Console.WriteLine("PASS host extraction save retries, disk recovery and duplicate replay");
            var file = Path.Combine(slot, profile.ToString("N") + ".account");
            using (var stream = File.OpenWrite(file)) stream.SetLength(stream.Length - 1);
            failed = false;
            try { new CampaignAccount(slot, profile); } catch (InvalidDataException) { failed = true; }
            Check(failed && File.Exists(file + ".bak"), "truncation fails closed with backup");
            Console.WriteLine("PASS persistent wallets, failed payouts, stash reload, slot isolation and interrupted writes");

            var scope = CampaignAccount.UploadScope(slot);
            Check(scope != Guid.Empty && CampaignAccount.UploadScope(slot) == scope &&
                CampaignAccount.UploadScope(Path.Combine(path.FullName,"other-scope")) != scope,
                "VendOS scope is stable and slot-specific before a payout");
            var room = Guid.NewGuid();
            var bind = new IPEndPoint(IPAddress.Loopback, 0);
            using var host = new PoseSession(room, 1, bind) { CampaignEnabled = true };
            using var guest = new PoseSession(room, 1, bind, host.LocalEndpoint);
            using var rival = new PoseSession(room, 1, bind, host.LocalEndpoint);
            host.UploadScope = scope;
            host.SetProfile(Guid.NewGuid());
            int joins = 0;
            host.ProfileJoined += (player, owner) =>
            {
                Check(player == (joins == 0 ? guest.LocalId : rival.LocalId) && owner == profile, "private binding");
                joins++;
            };
            guest.Publish(Frame(1, 0));
            Thread.Sleep(20);
            host.Pump(10);
            Check(!host.ProfilesReady, "wait for account");
            guest.SetProfile(profile);
            guest.Pump(20);
            guest.Pump(400);
            Thread.Sleep(20);
            host.Pump(410);
            Check(host.ProfilesReady && joins == 1, "bind exactly once");
            var gear = new System.Collections.Generic.List<uint> { 9, 12, 13, 14, 15, 16, 17 };
            host.ReadStash = p => p == guest.LocalId ? gear.ToArray() : Array.Empty<uint>();
            int moves = 0;
            host.MoveStashItem = (p, i, item, epoch, now) =>
            {
                Check(p == guest.LocalId, "private owner");
                moves++;
                if (i < 0) gear.Add(42);
                else gear.RemoveAt(i);
                return true;
            };
            host.Pump(420);
            Thread.Sleep(20);
            guest.CampaignEnabled = true;
            guest.Pump(430);
            Check(host.StashCount == 0 && guest.StashCount == 7 && guest.Visible[0] == 9, "private pages");
            Check(guest.Choose(0, 440) && !guest.Choose(1, 440), "one pending action");
            guest.Pump(440);
            guest.Pump(600);
            Thread.Sleep(20);
            host.Pump(615);
            Thread.Sleep(20);
            guest.Pump(630);
            Check(moves == 1 && guest.Visible[0] == 12, "duplicate withdrawal applied once");
            long tick = 650;
            foreach (int action in new[] { PoseSession.Deposit, PoseSession.Next })
            {
                Check(guest.Choose(action, tick, 2, 1), "queue action");
                guest.Pump(tick);
                Thread.Sleep(20);
                host.Pump(tick + 10);
                Thread.Sleep(20);
                guest.Pump(tick + 20);
                tick += 30;
            }
            Check(moves == 2 && guest.PageStart == 6 && guest.Visible[0] == 42, "deposit and paging");
            var paidWallets = new Wallets();
            var recipient = new CampaignAccount(Path.Combine(path.FullName, "paid"), profile);
            paidWallets.Bind(guest.LocalId, recipient);
            recipient.Reward("story/tube", 23, 3, 4, 5, 11, new[] { "reward gear" });
            paidWallets.Refresh(guest.LocalId);
            gear.Add(81);
            host.RefreshStash(guest.LocalId);
            host.PublishBalances(paidWallets);
            host.PublishBalances(paidWallets);
            host.Pump(805);
            Thread.Sleep(20);
            guest.Pump(825);
            Check(guest.Visible[1] == 81 && guest.StashCount == 8 && guest.PageStart == 6 &&
                guest.UploadScope == scope && guest.RewardId == recipient.RewardId && guest.EarnedXP == 11 && guest.LocalBalance == 23 &&
                guest.Earned.Meat == 3 && guest.Earned.Metal == 4 && guest.Earned.Mustard == 5 &&
                host.RewardId == Guid.Empty, "reward ledger and live private stash refresh");
            Console.WriteLine("PASS private stash pages, withdrawal retries, deposit and paging");
            rival.Publish(Frame(1, 950));
            rival.SetProfile(profile);
            rival.Pump(960);
            Thread.Sleep(20);
            host.Pump(970);
            Check(!host.ProfilesReady && joins == 1 && host.RewardGuests().Single() == guest.LocalId, "reject duplicate profile");
            Console.WriteLine("PASS private campaign profile binding, retries and duplicate refusal");
            guest.DisconnectHub();
            guest.Publish(Frame(2, 1000));
            Thread.Sleep(20);
            host.Pump(1010);
            Check(!host.Tracks.ContainsKey(guest.LocalId), "disconnected pose ignored");
            rival.Pump(1400);
            Thread.Sleep(20);
            host.Pump(1410);
            Check(joins == 2 && host.ProfilesReady && host.RewardGuests().Single() == rival.LocalId, "same profile rejoined after disconnect");
            host.DisconnectHub();
            Thread.Sleep(20);
            rival.Pump(1420);
            Check(rival.HubClosed, "host disconnect closes room");
            Console.WriteLine("PASS Hub disconnect, stale pose, profile rejoin and host close");
        }
        finally { path.Delete(true); }
    }
}
