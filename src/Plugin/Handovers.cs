using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Serialization;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // In a facility the real item belongs to whoever holds it. A guest who picks one
    // up receives it whole and uses the game's own controls. Letting go sends it back.
    internal sealed partial class Handovers : IDisposable
    {
        private const int PoseSize = 28, GiftAt = PoseSize + 25;
        // Pose, hand or command, velocity, spin, gift and the length of the extra state.
        internal const int HeaderSize = GiftAt + 17;
        private const long Lost = 30000;
        private const byte Tubed = 200, Wanted = 201, Swiped = 202, KeptByGuest = 203, Carries = 223, Far = 8; // More in Handovers.Native.cs.
        internal const byte OwnItem = 204;
        internal static bool Scripted;
        internal static int TrialCredits;
        private readonly PoseSession session;
        private readonly SharedItems shared;
        private readonly Player player;
        private readonly bool guest;
        // Trials of the older shared grip run after the hand-over trial.
        internal bool All;
        private readonly Action<ulong, CompoundObjectState, long> credit;
        private readonly GuestTube tube;
        private readonly Queue<(Guid Id, byte[] Data)> receipts = new Queue<(Guid, byte[])>();

        private sealed class Away
        {
            internal Interactable Item;
            internal ulong Owner;
            internal long Since;
            internal byte[] Card;
            internal HiddenItem Hidden;
            internal bool Yours;
        }
        private sealed class Mine
        {
            internal Guid Gift, Loan;
            internal List<GameObject> Sent;
            internal long LooseSince;
            internal bool Declined, Shown, Own;
            internal int Seed, TakenAt;
        }
        private readonly Dictionary<Guid, Away> away = new Dictionary<Guid, Away>();
        private readonly FacilityDoors doors;
        // Cards that guests took. A guest who is gone for good must not take the only one.
        private readonly List<(ulong Owner, uint Content, byte[] Data, TrackedPose Last)> cards = new List<(ulong, uint, byte[], TrackedPose)>();
        private readonly HashSet<Interactable> refused = new HashSet<Interactable>();
        // One failed hand-over must not leave a player with a picture of the item for the whole level.
        private readonly Dictionary<Interactable, (int Times, long Until)> failed = new Dictionary<Interactable, (int, long)>();
        private readonly Dictionary<Interactable, Mine> mine = new Dictionary<Interactable, Mine>();
        private readonly List<(Interactable Item, ulong Owner, Side Hand)> held = new List<(Interactable, ulong, Side)>();

        internal int Sent { get; private set; }
        internal int Returned { get; private set; }
        internal int Credited { get; private set; }
        internal Interactable LastItem { get; private set; }
        internal int Holding => mine.Keys.Count(i => i);

        internal Handovers(PoseSession session, SharedItems shared, Player player, bool guest, bool all,
            Action<ulong, CompoundObjectState, long> credit, FacilityDoors doors, bool wide, HubLoans loans = null)
        {
            this.doors = doors;
            this.loans = loans;
            hub = loans != null;
            All = all;
            this.credit = credit;
            if (guest)
            {
                if (!hub) tube = new GuestTube();
                shared.FarPull = Want;
                shared.RealInHub = hub;
                if (doors != null) doors.Swiped = Swipe;
            }
            this.session = session;
            this.shared = shared;
            this.player = player;
            this.guest = guest;
            if (hub && !guest) loans.Arrived = (item, from) => arrived.Add((item, from));
            this.wide = SharedItems.Wide = wide;
            if (wide) PatchNative();
        }

        public void Dispose()
        {
            DropFalling();
            tube?.Dispose();
            CloseGrip();
            UnpatchNative();
            SharedItems.Wide = false;
            shared.FarPull = null;
            if (doors != null) doors.Swiped = null;
            if (hub) CloseHub();
        }

        // The game's distance grab pointed at a shared item.
        private void Want(uint item, uint epoch, Side side) => Want(item, epoch, side, 0);
        private void Want(uint item, uint epoch, Side side, byte extra)
        {
            var data = new byte[HeaderSize + 9];
            data[PoseSize] = Wanted;
            PosePacket.Write(data, HeaderSize, item);
            PosePacket.Write(data, HeaderSize + 4, epoch);
            data[HeaderSize + 8] = (byte)((byte)side | extra);
            receipts.Enqueue((Guid.NewGuid(), data));
            if ((extra & Scoop) == 0) shared.Reel(item, side);
        }

        private void Swipe(int reader, Interactable card)
        {
            mine.Remove(card);
            var saved = Write(card, Swiped, Vector3.zero);
            if (saved == null) return;
            BitConverter.GetBytes(reader).CopyTo(saved, PoseSize + 1);
            receipts.Enqueue((Guid.NewGuid(), saved));
        }

        private uint CardId(Interactable item) => item && item.GetComponent<SecCard>() && item.TryGetComponent<SerializableObjectRoot>(out var root) &&
            shared.Catalog.TryGetId(root.ItemDef.GetAsset(), out uint id) ? id : 0;

        private void CardBack(ulong owner, Interactable item)
        {
            foreach (var part in SharedItems.Packed(item).Append(item))
            {
                uint id = CardId(part);
                int at = id == 0 ? -1 : cards.FindIndex(c => c.Owner == owner && c.Content == id);
                if (at < 0 && id != 0) at = cards.FindIndex(c => c.Content == id);
                if (at >= 0) cards.RemoveAt(at);
            }
        }

        internal int CardsOut => cards.Count;

        private void ReplaceCards()
        {
            for (int i = cards.Count - 1; i >= 0; i--)
            {
                var card = cards[i];
                if (session.Tracks.TryGetValue(card.Owner, out var track))
                {
                    var hand = track.Latest.RightHand;
                    cards[i] = (card.Owner, card.Content, card.Data, hand.IsValid ? hand : track.Latest.Head);
                    continue;
                }
                cards.RemoveAt(i);
                try
                {
                    PosePacket.WritePose(card.Data, 0, card.Last);
                    var item = Read(card.Data, null, out _, out _, out _);
                    if (!item) continue;
                    shared.Register(item, true);
                    Debug.Log($"[Hand] Player={card.Owner} left with {item.name}. Put another one down.");
                }
                catch (Exception error) { Debug.LogWarning("[Hand] Could not replace a keycard. " + error.Message); }
            }
        }

        private bool Offer(Interactable item, ulong owner, byte hand, long now, int slot = -1, ulong from = 0)
        {
            if (refused.Contains(item) || failed.TryGetValue(item, out var past) && now < past.Until) return false;
            byte[] data = null;
            // Bought by this guest, or theirs from the start: nothing to give back later.
            bool yours = hub && (shared.BoughtBy(item, owner) || loans.Owes(item, owner));
            if (yours) hand |= Yours;
            try
            {
                data = Write(item, hand, new Vector3(slot + 1, 0, 0));
                if (data != null && slot >= 0) BitConverter.GetBytes(from).CopyTo(data, SpinAt);
            }
            catch (Exception error) { Debug.LogWarning("[Hand] Could not prepare an item. " + error.Message); }
            var id = Guid.NewGuid();
            if (data == null || !session.Give(owner, id, data)) { refused.Add(item); return false; }
            HiddenItem hidden = null;
            if (hub)
            {
                shared.SetAway(item, true);
                hidden = new HiddenItem();
                hidden.Hide(item, Everything(item));
            }
            else shared.PutAway(item);
            away.Add(id, new Away { Item = item, Owner = owner, Since = now, Hidden = hidden, Yours = yours, Card = !hub && CardId(item) != 0 ? data : null });
            return true;
        }

        internal void Update(long now)
        {
            if (guest) UpdateGuest(now);
            else UpdateHost(now);
        }

        internal static byte[] TrialWrite(Interactable item) => Write(item, 0, Vector3.zero);
        internal static Interactable TrialRead(byte[] data) => Read(data, null, out _, out _, out _);
        internal static int TrialCount(byte[] data) => data == null ? 0 : OwnSaves.Unpack(data.Skip(HeaderSize + data[HeaderSize - 1]).ToArray())?.Objects.Count ?? 0;
        internal static IEnumerable<GameObject> TrialParts(Interactable item) => Everything(item);

        private static byte[] Write(Interactable item, byte hand, Vector3 velocity)
        {
            var saved = ObjectSerialization.SaveObjectState(item.gameObject);
            if (saved == null) return null;
            // What fits no pocket has no size there. The check on arrival wants one.
            saved.GridSize = Vector2Int.Max(saved.GridSize, Vector2Int.one);
            var record = OwnSaves.Pack(JsonConvert.SerializeObject(saved, SaveManager.GetJsonSettings()));
            var charge = Charge.Save(item.gameObject);
            var data = new byte[HeaderSize + charge.Length + record.Length];
            data[HeaderSize - 1] = (byte)charge.Length;
            charge.CopyTo(data, HeaderSize);
            PosePacket.WritePose(data, 0, PresencePlugin.Capture(item.transform));
            data[PoseSize] = hand;
            for (int i = 0; i < 3; i++) BitConverter.GetBytes(velocity[i]).CopyTo(data, PoseSize + 1 + i * 4);
            for (int i = 0; i < 3 && item.Rigidbody; i++) BitConverter.GetBytes(item.Rigidbody.angularVelocity[i]).CopyTo(data, SpinAt + i * 4);
            record.CopyTo(data, HeaderSize + charge.Length);
            return data;
        }

        private static Guid GiftOf(byte[] data)
        {
            var id = new byte[16];
            Array.Copy(data, GiftAt, id, 0, 16);
            return new Guid(id);
        }

        private static Interactable Read(byte[] data, Vector3? place, out Side hand, out Vector3 velocity, out Vector3 at)
        {
            hand = Side.None;
            velocity = at = Vector3.zero;
            int start = data.Length <= HeaderSize ? 0 : HeaderSize + data[HeaderSize - 1];
            if (start == 0 || data.Length <= start) return null;
            var pose = PosePacket.ReadPose(data, 0);
            hand = (Side)(data[PoseSize] & HandBits);
            if (!pose.IsValid || hand > Side.Right) return null;
            for (int i = 0; i < 3; i++) velocity[i] = BitConverter.ToSingle(data, PoseSize + 1 + i * 4);
            if (!(velocity.sqrMagnitude < 2500)) velocity = Vector3.zero;
            at = new Vector3(pose.X, pose.Y, pose.Z);
            var state = OwnSaves.Unpack(data.Skip(start).ToArray());
            if (state == null) return null;
            GameObject[] objects;
            restoring = true;
            try { objects = ObjectSerialization.RestoreObjects(state, place ?? at, new Quaternion(pose.Qx, pose.Qy, pose.Qz, pose.Qw).normalized); }
            finally { restoring = false; }
            var item = objects != null && objects.Length == state.Objects.Count && objects[0] ?
                SharedItems.Primary(objects[0].GetComponent<Interactable>()) : null;
            if (item && objects.All(o => o) && CampaignStorage.Complete(item, objects.Length))
            {
                if (start != HeaderSize) Charge.Load(item.gameObject, data.Skip(HeaderSize).Take(start - HeaderSize).ToArray());
                return item;
            }
            Remove(objects);
            return null;
        }

        private static void Remove(IEnumerable<GameObject> objects)
        {
            if (objects == null) return;
            foreach (var part in objects) if (part) { part.SetActive(false); Object.Destroy(part); }
        }

        private void UpdateHost(long now)
        {
            held.Clear();
            shared.Held(held, All, now);
            foreach (var (item, owner, hand) in held) Offer(item, owner, (byte)hand, now);
            foreach (var id in away.Keys.ToArray())
            {
                var entry = away[id];
                var state = session.Given(id);
                if (state == GiftState.Taken)
                {
                    away.Remove(id);
                    session.CloseGift(id);
                    if (hub && !entry.Yours)
                    {
                        entry.Hidden.Show();
                        if (entry.Item) PutAside(id, entry);
                        else session.Recall(entry.Owner, id);
                        Sent++;
                        Debug.Log($"[Hand] Player={entry.Owner} holds {(entry.Item ? entry.Item.name : "an item")}. {now - entry.Since} ms");
                        continue;
                    }
                    entry.Hidden?.Show();
                    if (entry.Card != null)
                    {
                        entry.Card[PoseSize] = 0;
                        cards.Add((entry.Owner, CardId(entry.Item), entry.Card, PosePacket.ReadPose(entry.Card, 0)));
                    }
                    var all = Everything(entry.Item);
                    if (entry.Item) shared.ConsumeAssembly(entry.Item);
                    Remove(all);
                    Sent++;
                    Debug.Log($"[Hand] Player={entry.Owner} has {(entry.Item ? entry.Item.name : "an item")}. {now - entry.Since} ms");
                    continue;
                }
                if (session.Tracks.TryGetValue(entry.Owner, out var track) && now - track.ReceivedAt < 1000 && state == GiftState.Sending)
                {
                    if (now - entry.Since > 5000) session.WithdrawGift(id);
                    if (now - entry.Since < Lost) continue;
                }
                else if (state == GiftState.Sending && now - entry.Since < Lost) continue;
                away.Remove(id);
                session.CloseGift(id, state == GiftState.Sending);
                if (!entry.Item) continue;
                int times = failed.TryGetValue(entry.Item, out var before) ? before.Times + 1 : 1;
                failed[entry.Item] = (times, now + 5000);
                if (times >= 3) refused.Add(entry.Item);
                if (hub) Restore(entry);
                else shared.ReturnToWorld(entry.Item, 0, Side.None, now);
                Debug.LogWarning($"[Hand] {entry.Item.name} stayed in the level. state={state}");
            }
            WatchPuts(now);
            UpdatePuts(now);
            ReplaceCards();
            UpdateBreaking(now);
            UpdateQuestions(now);
            UpdateReach(now);
            if (hub) WatchEscrows();
            while (session.NextLoan(out var id, out ulong owner, out var data))
            {
                Interactable item = null;
                int reader = -1;
                if (data.Length < HeaderSize) { session.AnswerLoan(id, LoanState.Refused); continue; }
                var gift = GiftOf(data);
                if (Reported(id, owner, data, gift, now)) continue;
                bool wished = data[PoseSize] == Near;
                if (hub && data[PoseSize] == OwnItem) { loans.Place(id, owner, data); continue; }
                if (hub && data[PoseSize] == KeptByGuest)
                {
                    session.AnswerLoan(id, LoanState.Settled);
                    if (escrows.TryGetValue(gift, out var claimed) && claimed.Owner == owner) Keep(gift, data);
                    continue;
                }
                if (data.Length > HeaderSize && data[PoseSize] == Swiped)
                {
                    reader = BitConverter.ToInt32(data, PoseSize + 1);
                    data[PoseSize] = 0;
                    Array.Clear(data, PoseSize + 1, 12);
                }
                if (!hub && data[PoseSize] == Carries)
                {
                    CarriedLoot.Told(owner, data, HeaderSize);
                    session.AnswerLoan(id, LoanState.Settled);
                    continue;
                }
                if (data.Length > HeaderSize && data[PoseSize] == Tubed)
                {
                    try
                    {
                        var record = OwnSaves.Unpack(data.Skip(HeaderSize).ToArray());
                        if (record != null) { credit?.Invoke(owner, record, now); Credited++; TrialCredits += record.Objects.Count; }
                    }
                    catch (Exception error) { Debug.LogWarning("[Hand] Could not credit an extraction. " + error.Message); }
                    session.AnswerLoan(id, LoanState.Settled);
                    continue;
                }
                if (data.Length == HeaderSize + 9 && data[PoseSize] == Wanted)
                {
                    session.AnswerLoan(id, LoanState.Settled);
                    byte hand = data[HeaderSize + 8];
                    var side = (Side)(hand & HandBits);
                    var wanted = side is Side.Left or Side.Right ? ((hand & Near) != 0 ? shared.Snatch(PosePacket.Read(data, HeaderSize), PosePacket.Read(data, HeaderSize + 4), owner, side) : null) ??
                        shared.Pulled(PosePacket.Read(data, HeaderSize), PosePacket.Read(data, HeaderSize + 4), owner, side, now) : null;
                    if (wanted) Offer(wanted, owner, (byte)((hand & Near) != 0 ? hand & HandBits : hand | Far), now);
                    continue;
                }
                try
                {
                    item = Read(data, null, out _, out var velocity, out var at);
                    if (item && session.Tracks.TryGetValue(owner, out var track) &&
                        ItemLease.DistanceSquared(PresencePlugin.Capture(item.transform), track.Latest.Head) < 15 * 15)
                    {
                        CardBack(owner, item);
                        if (reader >= 0 && doors.Swipe(reader, item, owner))
                        {
                            session.AnswerLoan(id, LoanState.Settled);
                            Debug.Log($"[Hand] Player={owner} used {item.name} in reader {reader}.");
                            continue;
                        }
                        shared.Register(item, true);
                        if (shared.RegisteredItem(item))
                        {
                            if (hub)
                            {
                                var parts = Everything(item);
                                loans.Replace(parts);
                                if (escrows.TryGetValue(gift, out var escrow) && escrow.Owner == owner) Leave(gift, new HashSet<int>(parts.Select(Seed).Where(s => s != 0)));
                            }
                            if (item.Rigidbody) { item.Rigidbody.linearVelocity = velocity; item.Rigidbody.angularVelocity = Spin(data); }
                            shared.ThrownBy(item, owner);
                            shared.Unpacked(item);
                            session.AnswerLoan(id, LoanState.Settled, shared.LooseId(item));
                            Returned++;
                            LastItem = item;
                            Debug.Log($"[Hand] Player={owner} let go of {item.name}.");
                            if (wished) Pass(item, owner, now);
                            continue;
                        }
                    }
                }
                catch (Exception error) { Debug.LogWarning("[Hand] Could not take an item back. " + error.Message); }
                if (item) Remove(Everything(item));
                session.AnswerLoan(id, LoanState.Refused);
            }
        }

        // An item with its parts and, for a pack, everything inside. The game keeps
        // packed items as separate hidden objects that outlive the pack.
        internal static List<GameObject> Everything(Interactable item, List<GameObject> found = null)
        {
            found ??= new List<GameObject>();
            if (!item || found.Contains(item.gameObject)) return found;
            found.Add(item.gameObject);
            var group = item.virtualRigidbody ? item.virtualRigidbody.parent : item.compound;
            if (group) foreach (var body in group.childBodies) if (body && !found.Contains(body.gameObject)) found.Add(body.gameObject);
            if (item.TryGetComponent<MultiGrabInstance>(out var stack))
                foreach (var child in stack.children) if (child) Everything(child.interactable, found);
            foreach (var part in SharedItems.Packed(item)) Everything(part, found);
            return found;
        }

        private void UpdateGuest(long now)
        {
            while (session.NextGift(out var id, out var data))
            {
                Interactable item = null;
                if (data.Length == HeaderSize && data[PoseSize] == Asked)
                {
                    session.AnswerGift(id, true);
                    ShowNpc((Side)data[PoseSize + 1]);
                    continue;
                }
                if (data.Length == HeaderSize + 8 && data[PoseSize] == LetGo)
                {
                    session.AnswerGift(id, true);
                    Release((Side)data[PoseSize + 1], BitConverter.ToUInt64(data, HeaderSize));
                    continue;
                }
                if (data.Length == HeaderSize + 13 && data[PoseSize] == GearOff)
                {
                    session.AnswerGift(id, true);
                    GiveGear(data);
                    continue;
                }
                if (data.Length >= StateSize && data.Length <= StateSize + MaxText && data[PoseSize] == TerminalState)
                {
                    session.AnswerGift(id, true);
                    HearTerminal(data);
                    continue;
                }
                if (data.Length == GripSize && data[PoseSize] >= GripOn && data[PoseSize] <= LoadYes)
                {
                    session.AnswerGift(id, true);
                    Read(BitConverter.ToUInt64(data, HeaderSize), data, now);
                    continue;
                }
                try
                {
                    bool far = (data[PoseSize] & Far) != 0;
                    var side = (Side)(data[PoseSize] & HandBits);
                    bool scoop = (data[PoseSize] & Scoop) != 0, yours = (data[PoseSize] & Yours) != 0;
                    // For a pocket or the backpack instead of a hand.
                    float pocket = BitConverter.ToSingle(data, PoseSize + 1);
                    bool stow = side == Side.None && pocket >= 1 && pocket <= 256;
                    byte slot = stow ? (byte)(pocket - 1) : (byte)0;
                    if (Catch(id, data, side, now)) continue;
                    var hand = side == Side.Left ? player.LeftInteractionHand : player.RightInteractionHand;
                    AvatarSource.PrepareDesktopHands(player);
                    if (!stow) shared.ReleaseStock(side);
                    float took = -1;
                    var reeled = stow || scoop ? null : shared.EndReel(side, out took);
                    item = Read(data, far && !scoop ? reeled : stow ? PlaceOf(slot) : hand.transform.position, out _, out _, out _);
                    if (item)
                    {
                        // Contents that are taken out and dropped have to come back too.
                        if (hub && yours) loans.TrialOffer(item);
                        else if (hub) Borrow(item, id);
                        else
                        {
                            foreach (var part in SharedItems.Packed(item)) if (SharedItems.Primary(part)) mine[SharedItems.Primary(part)] = new Mine();
                            mine[item] = new Mine { Gift = id };
                        }
                        if (!hub || yours) TakenItems.Home(Everything(item).Select(Seed));
                        if (stow) { if (Gifts(BitConverter.ToUInt64(data, SpinAt))) stowing.Add((item, slot, now + 60)); }
                        else if ((data[PoseSize] & Load) != 0) Insert(item, side);
                        else if (hand.IsHoldingSomething) { if (scoop) Join(hand, item); }
                        else if (far && !scoop) hand.DistanceGrab(item.Root.throwable, InteractionHand.GrabInput.Grip);
                        else Grasp(hand, item, side, now);
                        if (!scoop && !stow) { if (side == Side.Left) leftGot = now; else rightGot = now; }
                        LastItem = item;
                        Sent++;
                        Debug.Log($"[Hand] Received {item.name} in the {side} hand{(took < 0 ? "" : $", {took * 1000:F0} ms after the grab")}.");
                    }
                }
                catch (Exception error)
                {
                    Debug.LogWarning("[Hand] Could not receive an item. " + error);
                    if (item)
                    {
                        Remove(Everything(item));
                        item = null;
                    }
                }
                if (!item) Debug.LogWarning($"[Hand] Refused an item of {data.Length} bytes for the {(Side)(data[PoseSize] & HandBits)} hand.");
                session.AnswerGift(id, item);
                if (item && hub && (data[PoseSize] & Yours) != 0) HubLoans.Forget();
            }
            while (session.NextRevocation(out var id))
                foreach (var item in mine.Where(m => m.Value.Gift == id).Select(m => m.Key).ToArray())
                {
                    if (mine[item].Loan != Guid.Empty) session.CloseLoan(mine[item].Loan);
                    mine.Remove(item);
                    if (!item) continue;
                    Discard(item);
                    Debug.LogWarning("[Hand] The host put this item back into the level.");
                }
            WatchPuts(now);
            Report(now);
            Watch(player.LeftInteractionHand);
            Watch(player.RightInteractionHand);
            GatherBoth(now);
            ReachOut(now);
            UpdateGrip(now);
            foreach (var item in mine.Keys.ToArray()) if (mine.TryGetValue(item, out var entry)) Consider(item, entry, now);
            UpdateFalling(now);
        }

        // Shared work orders count what this player sent up the tube.
        private readonly List<Guid> reported = new List<Guid>();
        private long nextCarried;
        private byte[] lastCarried; // The first report always goes, so that an old one never counts.
        private void Report(long now)
        {
            while (tube != null && tube.Next(out var record))
            {
                var saved = OwnSaves.Pack(JsonConvert.SerializeObject(record, SaveManager.GetJsonSettings()));
                var data = new byte[HeaderSize + saved.Length];
                data[PoseSize] = Tubed;
                saved.CopyTo(data, HeaderSize);
                if (data.Length <= PoseSession.MaxLoan) receipts.Enqueue((Guid.NewGuid(), data));
            }
            if (tube != null && now >= nextCarried)
            {
                nextCarried = now + 1000;
                var loot = CarriedLoot.Pack(CarriedLoot.Mine(player));
                if (lastCarried == null || !loot.SequenceEqual(lastCarried))
                {
                    lastCarried = loot;
                    var data = new byte[HeaderSize + loot.Length];
                    data[PoseSize] = Carries;
                    loot.CopyTo(data, HeaderSize);
                    if (data.Length <= PoseSession.MaxLoan) receipts.Enqueue((Guid.NewGuid(), data));
                }
            }
            while (receipts.Count != 0 && session.Lend(receipts.Peek().Id, receipts.Peek().Data)) reported.Add(receipts.Dequeue().Id);
            for (int i = reported.Count - 1; i >= 0; i--)
                if (session.Lent(reported[i], out _) is not LoanState.Sending) { session.CloseLoan(reported[i]); reported.RemoveAt(i); }
        }

        // The guest's own gear is shared once it is put down, with its loose parts.
        private void Watch(InteractionHand hand)
        {
            if (hand && hand.HoldingInteractable && hand.HoldingInteractable.TryGetComponent<MultiGrabInstance>(out var stack))
            {
                foreach (var child in stack.children) if (child) Watch(child.interactable);
                return;
            }
            Watch(hand ? SharedItems.Primary(hand.HoldingInteractable) : null);
        }

        private void Watch(Interactable item)
        {
            if (!item || LevelRecycler.IsActivePreview(item) || Echo(item)) return;
            if (mine.TryGetValue(item, out var entry)) entry.Declined = false;
            else if (hub) return; // This player's own things, see HubLoans.
            else if (SharedItems.Holds(item) || All && SharedItems.Fit(item)) { mine.Add(item, new Mine()); Bring(item); }
            var group = All && !hub && item.virtualRigidbody ? item.virtualRigidbody.parent : null;
            if (!group) return;
            foreach (var body in group.childBodies)
                if (body && body.TryGetComponent<Interactable>(out var part) && !mine.ContainsKey(part) && !Echo(part) && SharedItems.Movable(part))
                {
                    mine.Add(part, new Mine());
                    if (brought.Contains(Seed(item.gameObject))) Bring(part);
                }
        }

        // Guest: what this player brought here, as opposed to what they found.
        private readonly HashSet<int> brought = new HashSet<int>();
        // The switch is for the Hub. In a run everything that is put down is there for everybody.
        private bool Keeps(ulong from) => hub && !Sharing.May(Sharing.Items, from);
        private void Bring(Interactable item) { foreach (var part in Everything(item)) brought.Add(Seed(part)); }
        private bool IsOwn(GameObject part) => part && Seed(part) != 0 && (hub ? !(part.TryGetComponent<Interactable>(out var item) && Borrowed(item)) : brought.Contains(Seed(part)));

        // Guest: these parts are about to go because the host said so. Their owner keeps a record.
        private void Record(List<GameObject> parts, Interactable root)
        {
            // Enemy players may keep what they get, so there is no way back.
            if (!guest || session.Sandbox || parts == null || session.RaidFoes) return;
            bool whole = root && IsOwn(root.gameObject);
            foreach (var part in whole ? new List<GameObject> { root.gameObject } : parts)
            {
                if (!IsOwn(part) || !hub && part.TryGetComponent<Magazine>(out var magazine) && magazine.RoundCount() == 0) continue;
                try { TakenItems.Add(ObjectSerialization.SaveObjectState(part, !whole), !hub); }
                catch (Exception error) { Debug.LogWarning("[Taken] Could not record an item. " + error.Message); }
            }
        }

        private void Consider(Interactable item, Mine entry, long now)
        {
            if (entry.Loan != Guid.Empty)
            {
                var state = session.Lent(entry.Loan, out uint there);
                if (item && item.Root.IsBeingHeld && state == LoanState.Sending && !entry.Shown) session.AskBack(entry.Loan);
                if (state == LoanState.Sending) return;
                session.CloseLoan(entry.Loan);
                entry.Loan = Guid.Empty;
                entry.LooseSince = 0;
                bool shown = entry.Shown;
                entry.Shown = false;
                if (state != LoanState.Settled && entry.Own) { mine.Remove(item); return; }
                if (state != LoanState.Settled) { entry.Declined = state == LoanState.Refused; return; }
                // Nobody can have kept what never left this hand. What this player brought stays, whatever the host says.
                if (item && item.Root.IsBeingHeld && !shown && IsOwn(item.gameObject))
                {
                    Debug.LogWarning($"[Loan] The host says {item.name} is gone, but it is in this player's hand. It stays.");
                    mine.Remove(item);
                    return;
                }
                Record(entry.Sent, item);
                if (!KeepFalling(item, entry, there, now))
                {
                    if (item && item.Root.IsBeingHeld) item.Root.ForceDrop();
                    Remove(entry.Sent);
                }
                foreach (var part in entry.Sent)
                    if (part && part.TryGetComponent<Interactable>(out var inside)) mine.Remove(inside);
                mine.Remove(item);
                if (entry.Own) HubLoans.Forget();
                Returned++;
                return;
            }
            if (hub && Taken(item)) { Claim(item, entry); return; }
            if (!item) { mine.Remove(item); return; }
            if (leaving) return;
            if (entry.Declined || !Loose(item) || hub && HubRecyclers.Stays(item)) { entry.LooseSince = 0; return; }
            // Long enough for the game to drop it into a pocket or a bag.
            bool taken = entry.TakenAt != 0 && unchecked(Environment.TickCount - entry.TakenAt) < 1500;
            bool live = taken || Charge.Live(item.gameObject);
            // Without this player's yes only a grenade that is about to go off leaves, or what they handed over.
            if (Keeps(session.HostId) && !live && IsOwn(item.gameObject)) { entry.LooseSince = 0; return; }
            if (entry.LooseSince == 0) { entry.LooseSince = now; if (!live) return; }
            if (!live && now - entry.LooseSince < (AwayFromBody(item) ? 25 : 120) || !session.CanLend) return;
            var data = Write(item, taken ? Near : (byte)0, item.Rigidbody ? item.Rigidbody.linearVelocity : Vector3.zero);
            if (data != null) entry.Gift.ToByteArray().CopyTo(data, GiftAt);
            var id = Guid.NewGuid();
            if (data == null || data.Length > PoseSession.MaxLoan) { entry.Declined = true; return; }
            if (!session.Lend(id, data)) return;
            entry.Loan = id;
            entry.TakenAt = 0;
            entry.Sent = Everything(item);
        }

        // Out of reach of every pocket, holster and bag that this player wears, so nothing can still take it.
        private bool AwayFromBody(Interactable item)
        {
            var gap = item.transform.position - player.Head.position;
            return new Vector2(gap.x, gap.z).sqrMagnitude > .45f * .45f || item.Rigidbody && item.Rigidbody.linearVelocity.sqrMagnitude > 9;
        }

        // For trials: what keeps each thing with this guest.
        internal string WhyKept() => string.Join("; ", mine.Where(m => m.Key).Select(m =>
        {
            var i = m.Key;
            var s = i.throwable ? i.throwable.Storable : null;
            var root = i.Root ? i.Root.GetComponent<Storable>() : null;
            var group = i.virtualRigidbody ? i.virtualRigidbody.parent : null;
            return $"{i.name} active={i.gameObject.activeInHierarchy} held={i.IsBeingHeldCompound}/{i.Root.IsBeingHeld} throwable={(bool)i.throwable} multi={i.throwable && i.throwable.IsMultiGrabChild} " +
                $"body={(bool)i.Rigidbody} compound={i.IsCompoundBody} stored={s && s.IsInStorage}/{root && root.IsInStorage} harnessed={s && s.IsHarnessed}/{root && root.IsHarnessed} " +
                $"group={(group ? group.name + "<" + (group.root ? group.root.name : "-") : "-")} declined={m.Value.Declined} loan={m.Value.Loan != Guid.Empty} loose={Loose(i)} own={IsOwn(i.gameObject)}";
        }));

        private static bool Loose(Interactable item)
        {
            if (!item.gameObject.activeInHierarchy || item.IsBeingHeldCompound || item.Root.IsBeingHeld || !item.throwable || item.throwable.IsMultiGrabChild ||
                !item.Rigidbody || item.IsCompoundBody || !item.throwable.Storable && !SharedItems.Fit(item)) return false;
            if (item.throwable.Storable && (item.throwable.Storable.IsInStorage || item.throwable.Storable.IsHarnessed)) return false;
            var root = item.Root.GetComponent<Storable>();
            if (root && (root.IsInStorage || root.IsHarnessed)) return false;
            // Part of something bigger, which moves as one.
            var group = item.virtualRigidbody ? item.virtualRigidbody.parent : null;
            if (group && group.root != item.virtualRigidbody) return false;
            // Somebody is still working in a pack that hangs open in the air.
            return !item.TryGetComponent<Bag>(out var bag) || !bag.IsWorldLocked;
        }
    }
}
