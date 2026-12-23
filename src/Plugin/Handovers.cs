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
        private const int PoseSize = 28, GiftAt = PoseSize + 13;
        // Pose, hand or command, velocity, gift and the length of the extra state.
        internal const int HeaderSize = GiftAt + 17;
        private const long Lost = 30000;
        private const byte Tubed = 200, Wanted = 201, Swiped = 202, KeptByGuest = 203, Far = 8;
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
        }
        private sealed class Mine
        {
            internal Guid Gift, Loan;
            internal List<GameObject> Sent;
            internal long LooseSince;
            internal bool Declined;
            internal int Seed;
        }
        private readonly Dictionary<Guid, Away> away = new Dictionary<Guid, Away>();
        private readonly FacilityDoors doors;
        // Cards that guests took. A guest who is gone for good must not take the only one.
        private readonly List<(ulong Owner, uint Content, byte[] Data, TrackedPose Last)> cards = new List<(ulong, uint, byte[], TrackedPose)>();
        private readonly HashSet<Interactable> refused = new HashSet<Interactable>();
        private readonly Dictionary<Interactable, Mine> mine = new Dictionary<Interactable, Mine>();
        private readonly List<(Interactable Item, ulong Owner, Side Hand)> held = new List<(Interactable, ulong, Side)>();

        internal int Sent { get; private set; }
        internal int Returned { get; private set; }
        internal int Credited { get; private set; }
        internal Interactable LastItem { get; private set; }
        internal int Holding => mine.Keys.Count(i => i);

        internal Handovers(PoseSession session, SharedItems shared, Player player, bool guest, bool all,
            Action<ulong, CompoundObjectState, long> credit, FacilityDoors doors, HubLoans loans = null)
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
        }

        public void Dispose()
        {
            tube?.Dispose();
            shared.FarPull = null;
            if (doors != null) doors.Swiped = null;
            if (hub) CloseHub();
        }

        // The game's distance grab pointed at a shared item.
        private void Want(uint item, uint epoch, Side side)
        {
            var data = new byte[HeaderSize + 9];
            data[PoseSize] = Wanted;
            PosePacket.Write(data, HeaderSize, item);
            PosePacket.Write(data, HeaderSize + 4, epoch);
            data[HeaderSize + 8] = (byte)side;
            receipts.Enqueue((Guid.NewGuid(), data));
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

        private bool Offer(Interactable item, ulong owner, byte hand, long now)
        {
            if (refused.Contains(item)) return false;
            byte[] data = null;
            try { data = Write(item, hand, Vector3.zero); }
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
            away.Add(id, new Away { Item = item, Owner = owner, Since = now, Hidden = hidden, Card = !hub && CardId(item) != 0 ? data : null });
            return true;
        }

        internal void Update(long now)
        {
            if (guest) UpdateGuest(now);
            else UpdateHost(now);
        }

        private static byte[] Write(Interactable item, byte hand, Vector3 velocity)
        {
            var saved = ObjectSerialization.SaveObjectState(item.gameObject);
            if (saved == null) return null;
            var record = OwnSaves.Pack(JsonConvert.SerializeObject(saved, SaveManager.GetJsonSettings()));
            var data = new byte[HeaderSize + record.Length];
            PosePacket.WritePose(data, 0, PresencePlugin.Capture(item.transform));
            data[PoseSize] = hand;
            for (int i = 0; i < 3; i++) BitConverter.GetBytes(velocity[i]).CopyTo(data, PoseSize + 1 + i * 4);
            record.CopyTo(data, HeaderSize);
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
            if (data.Length <= HeaderSize) return null;
            var pose = PosePacket.ReadPose(data, 0);
            hand = (Side)(data[PoseSize] & ~Far);
            if (!pose.IsValid || hand > Side.Right) return null;
            for (int i = 0; i < 3; i++) velocity[i] = BitConverter.ToSingle(data, PoseSize + 1 + i * 4);
            if (!(velocity.sqrMagnitude < 2500)) velocity = Vector3.zero;
            at = new Vector3(pose.X, pose.Y, pose.Z);
            var state = OwnSaves.Unpack(data.Skip(HeaderSize).ToArray());
            if (state == null) return null;
            var objects = ObjectSerialization.RestoreObjects(state, place ?? at, new Quaternion(pose.Qx, pose.Qy, pose.Qz, pose.Qw).normalized);
            var item = objects != null && objects.Length == state.Objects.Count && objects[0] ?
                SharedItems.Primary(objects[0].GetComponent<Interactable>()) : null;
            if (item && objects.All(o => o) && CampaignStorage.Complete(item, objects.Length)) return item;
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
            shared.Held(held, All);
            foreach (var (item, owner, hand) in held) Offer(item, owner, (byte)hand, now);
            foreach (var id in away.Keys.ToArray())
            {
                var entry = away[id];
                var state = session.Given(id);
                if (state == GiftState.Taken)
                {
                    away.Remove(id);
                    session.CloseGift(id);
                    if (hub)
                    {
                        entry.Hidden.Show();
                        if (entry.Item) PutAside(id, entry);
                        else session.Recall(entry.Owner, id);
                        Sent++;
                        Debug.Log($"[Hand] Player={entry.Owner} holds {(entry.Item ? entry.Item.name : "an item")}. {now - entry.Since} ms");
                        continue;
                    }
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
                refused.Add(entry.Item);
                if (hub) Restore(entry);
                else shared.ReturnToWorld(entry.Item, 0, Side.None, now);
                Debug.LogWarning($"[Hand] {entry.Item.name} stayed in the level. state={state}");
            }
            ReplaceCards();
            if (hub) WatchEscrows();
            while (session.NextLoan(out var id, out ulong owner, out var data))
            {
                Interactable item = null;
                int reader = -1;
                if (data.Length < HeaderSize) { session.AnswerLoan(id, LoanState.Refused); continue; }
                var gift = GiftOf(data);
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
                    var wanted = hand is (byte)Side.Left or (byte)Side.Right ?
                        shared.Pulled(PosePacket.Read(data, HeaderSize), PosePacket.Read(data, HeaderSize + 4), owner) : null;
                    if (wanted) Offer(wanted, owner, (byte)(hand | Far), now);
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
                            if (item.Rigidbody) item.Rigidbody.linearVelocity = velocity;
                            shared.Unpacked(item);
                            session.AnswerLoan(id, LoanState.Settled);
                            Returned++;
                            LastItem = item;
                            Debug.Log($"[Hand] Player={owner} let go of {item.name}.");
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
        private static List<GameObject> Everything(Interactable item, List<GameObject> found = null)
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
                try
                {
                    bool far = (data[PoseSize] & Far) != 0;
                    var side = (Side)(data[PoseSize] & ~Far);
                    var hand = side == Side.Left ? player.LeftInteractionHand : player.RightInteractionHand;
                    AvatarSource.PrepareDesktopHands(player);
                    item = Read(data, far ? null : hand.transform.position, out _, out _, out _);
                    if (item)
                    {
                        // Contents that are taken out and dropped have to come back too.
                        if (hub) Borrow(item, id);
                        else
                        {
                            foreach (var part in SharedItems.Packed(item)) if (SharedItems.Primary(part)) mine[SharedItems.Primary(part)] = new Mine();
                            mine[item] = new Mine { Gift = id };
                        }
                        if (far && !hand.IsHoldingSomething) hand.DistanceGrab(item.Root.throwable, InteractionHand.GrabInput.Grip);
                        else if (!hand.IsHoldingSomething) hand.ForceGrab(item.Root, null, InteractionHand.GrabInput.Grip);
                        LastItem = item;
                        Sent++;
                        Debug.Log($"[Hand] Received {item.name} in the {side} hand.");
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
                session.AnswerGift(id, item);
            }
            while (session.NextRevocation(out var id))
                foreach (var item in mine.Where(m => m.Value.Gift == id).Select(m => m.Key).ToArray())
                {
                    if (mine[item].Loan != Guid.Empty) session.CloseLoan(mine[item].Loan);
                    mine.Remove(item);
                    if (!item) continue;
                    if (item.Root.IsBeingHeld) item.Root.ForceDrop();
                    Remove(Everything(item));
                    Debug.LogWarning("[Hand] The host put this item back into the level.");
                }
            Report();
            Watch(player.LeftInteractionHand);
            Watch(player.RightInteractionHand);
            foreach (var item in mine.Keys.ToArray()) if (mine.TryGetValue(item, out var entry)) Consider(item, entry, now);
        }

        // Shared work orders count what this player sent up the tube.
        private readonly List<Guid> reported = new List<Guid>();
        private void Report()
        {
            while (tube != null && tube.Next(out var record))
            {
                var saved = OwnSaves.Pack(JsonConvert.SerializeObject(record, SaveManager.GetJsonSettings()));
                var data = new byte[HeaderSize + saved.Length];
                data[PoseSize] = Tubed;
                saved.CopyTo(data, HeaderSize);
                if (data.Length <= PoseSession.MaxLoan) receipts.Enqueue((Guid.NewGuid(), data));
            }
            while (receipts.Count != 0 && session.Lend(receipts.Peek().Id, receipts.Peek().Data)) reported.Add(receipts.Dequeue().Id);
            for (int i = reported.Count - 1; i >= 0; i--)
                if (session.Lent(reported[i], out _) is not LoanState.Sending) { session.CloseLoan(reported[i]); reported.RemoveAt(i); }
        }

        // The guest's own gear is shared once it is put down, with its loose parts.
        private void Watch(InteractionHand hand)
        {
            var item = hand ? SharedItems.Primary(hand.HoldingInteractable) : null;
            if (!item || LevelRecycler.IsActivePreview(item)) return;
            if (mine.TryGetValue(item, out var entry)) entry.Declined = false;
            else if (hub) return; // This player's own things, see HubLoans.
            else if (SharedItems.Holds(item) || All && SharedItems.Movable(item)) mine.Add(item, new Mine());
            var group = All && !hub && item.virtualRigidbody ? item.virtualRigidbody.parent : null;
            if (!group) return;
            foreach (var body in group.childBodies)
                if (body && body.TryGetComponent<Interactable>(out var part) && !mine.ContainsKey(part) && SharedItems.Movable(part))
                    mine.Add(part, new Mine());
        }

        private void Consider(Interactable item, Mine entry, long now)
        {
            if (entry.Loan != Guid.Empty)
            {
                var state = session.Lent(entry.Loan, out _);
                if (item && item.Root.IsBeingHeld && state == LoanState.Sending) session.AskBack(entry.Loan);
                if (state == LoanState.Sending) return;
                session.CloseLoan(entry.Loan);
                entry.Loan = Guid.Empty;
                entry.LooseSince = 0;
                if (state != LoanState.Settled) { entry.Declined = state == LoanState.Refused; return; }
                if (item && item.Root.IsBeingHeld) item.Root.ForceDrop();
                Remove(entry.Sent);
                foreach (var part in entry.Sent)
                    if (part && part.TryGetComponent<Interactable>(out var inside)) mine.Remove(inside);
                mine.Remove(item);
                Returned++;
                return;
            }
            if (hub && Taken(item)) { Claim(item, entry); return; }
            if (!item) { mine.Remove(item); return; }
            if (leaving) return;
            if (entry.Declined || !Loose(item)) { entry.LooseSince = 0; return; }
            // Long enough for the game to drop it into a pocket or a bag.
            if (entry.LooseSince == 0) { entry.LooseSince = now; return; }
            if (now - entry.LooseSince < 120 || !session.CanLend) return;
            var data = Write(item, 0, item.Rigidbody ? item.Rigidbody.linearVelocity : Vector3.zero);
            if (data != null) entry.Gift.ToByteArray().CopyTo(data, GiftAt);
            var id = Guid.NewGuid();
            if (data == null || data.Length > PoseSession.MaxLoan) { entry.Declined = true; return; }
            if (!session.Lend(id, data)) return;
            entry.Loan = id;
            entry.Sent = Everything(item);
        }

        private static bool Loose(Interactable item)
        {
            if (!item.gameObject.activeInHierarchy || item.IsBeingHeldCompound || item.Root.IsBeingHeld || !item.throwable || item.throwable.IsMultiGrabChild ||
                !item.Rigidbody || item.IsCompoundBody || !item.throwable.Storable || item.throwable.Storable.IsInStorage ||
                item.throwable.Storable.IsHarnessed) return false;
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
