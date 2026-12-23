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
    internal sealed class Handovers
    {
        private const int PoseSize = 28, HeaderSize = PoseSize + 13;
        private const long Lost = 30000;
        private readonly PoseSession session;
        private readonly SharedItems shared;
        private readonly Player player;
        private readonly bool guest;

        private sealed class Away
        {
            internal Interactable Item;
            internal ulong Owner;
            internal long Since;
        }
        private sealed class Mine
        {
            internal Guid Gift, Loan;
            internal List<GameObject> Sent;
            internal long LooseSince;
            internal bool Declined;
        }
        private readonly Dictionary<Guid, Away> away = new Dictionary<Guid, Away>();
        private readonly HashSet<Interactable> refused = new HashSet<Interactable>();
        private readonly Dictionary<Interactable, Mine> mine = new Dictionary<Interactable, Mine>();
        private readonly List<(Interactable Item, ulong Owner, Side Hand)> held = new List<(Interactable, ulong, Side)>();

        internal int Sent { get; private set; }
        internal int Returned { get; private set; }
        internal Interactable LastItem { get; private set; }
        internal int Holding => mine.Keys.Count(i => i);

        internal Handovers(PoseSession session, SharedItems shared, Player player, bool guest)
        {
            this.session = session;
            this.shared = shared;
            this.player = player;
            this.guest = guest;
        }

        internal void Update(long now)
        {
            if (guest) UpdateGuest(now);
            else UpdateHost(now);
        }

        private static byte[] Write(Interactable item, Side hand, Vector3 velocity)
        {
            var saved = ObjectSerialization.SaveObjectState(item.gameObject);
            if (saved == null) return null;
            var record = OwnSaves.Pack(JsonConvert.SerializeObject(saved, SaveManager.GetJsonSettings()));
            var data = new byte[HeaderSize + record.Length];
            PosePacket.WritePose(data, 0, PresencePlugin.Capture(item.transform));
            data[PoseSize] = (byte)hand;
            for (int i = 0; i < 3; i++) BitConverter.GetBytes(velocity[i]).CopyTo(data, PoseSize + 1 + i * 4);
            record.CopyTo(data, HeaderSize);
            return data;
        }

        private static Interactable Read(byte[] data, Vector3? place, out Side hand, out Vector3 velocity, out Vector3 at)
        {
            hand = Side.None;
            velocity = at = Vector3.zero;
            if (data.Length <= HeaderSize) return null;
            var pose = PosePacket.ReadPose(data, 0);
            if (!pose.IsValid || data[PoseSize] > (byte)Side.Right && data[PoseSize] != (byte)Side.None) return null;
            hand = (Side)data[PoseSize];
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
            shared.HeldPacks(held);
            foreach (var (item, owner, hand) in held)
            {
                if (refused.Contains(item)) continue;
                byte[] data = null;
                try { data = Write(item, hand, Vector3.zero); }
                catch (Exception error) { Debug.LogWarning("[Hand] Could not prepare an item. " + error.Message); }
                var id = Guid.NewGuid();
                if (data == null || !session.Give(owner, id, data)) { refused.Add(item); continue; }
                shared.PutAway(item);
                away.Add(id, new Away { Item = item, Owner = owner, Since = now });
            }
            foreach (var id in away.Keys.ToArray())
            {
                var entry = away[id];
                var state = session.Given(id);
                if (state == GiftState.Taken)
                {
                    away.Remove(id);
                    session.CloseGift(id);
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
                shared.ReturnToWorld(entry.Item, 0, Side.None, now);
                Debug.LogWarning($"[Hand] {entry.Item.name} stayed in the level. state={state}");
            }
            while (session.NextLoan(out var id, out ulong owner, out var data))
            {
                Interactable item = null;
                try
                {
                    item = Read(data, null, out _, out var velocity, out var at);
                    if (item && session.Tracks.TryGetValue(owner, out var track) &&
                        ItemLease.DistanceSquared(PresencePlugin.Capture(item.transform), track.Latest.Head) < 15 * 15)
                    {
                        shared.Register(item, true);
                        if (shared.RegisteredItem(item))
                        {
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
                    var side = (Side)data[PoseSize];
                    var hand = side == Side.Left ? player.LeftInteractionHand : player.RightInteractionHand;
                    item = Read(data, hand.transform.position, out _, out _, out _);
                    if (item)
                    {
                        // Contents that are taken out and dropped have to come back too.
                        foreach (var part in SharedItems.Packed(item)) if (SharedItems.Primary(part)) mine[SharedItems.Primary(part)] = new Mine();
                        mine[item] = new Mine { Gift = id };
                        if (!hand.IsHoldingSomething) hand.ForceGrab(item.Root, null, InteractionHand.GrabInput.Grip);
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
            Watch(player.LeftInteractionHand);
            Watch(player.RightInteractionHand);
            foreach (var item in mine.Keys.ToArray()) Consider(item, mine[item], now);
        }

        // A pack from the guest's own loadout is shared once it is put down.
        private void Watch(InteractionHand hand)
        {
            var item = hand ? SharedItems.Primary(hand.HoldingInteractable) : null;
            if (!item) return;
            if (mine.TryGetValue(item, out var entry)) entry.Declined = false;
            else if (SharedItems.Holds(item)) mine.Add(item, new Mine());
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
                mine.Remove(item);
                Returned++;
                return;
            }
            if (!item) { mine.Remove(item); return; }
            if (entry.Declined || !Loose(item)) { entry.LooseSince = 0; return; }
            // Long enough for the game to drop it into a pocket or a bag.
            if (entry.LooseSince == 0) { entry.LooseSince = now; return; }
            if (now - entry.LooseSince < 120) return;
            var data = Write(item, Side.None, item.Rigidbody ? item.Rigidbody.linearVelocity : Vector3.zero);
            var id = Guid.NewGuid();
            if (data == null || data.Length > PoseSession.MaxLoan) { entry.Declined = true; return; }
            if (!session.Lend(id, data)) return;
            entry.Loan = id;
            entry.Sent = Everything(item);
        }

        private static bool Loose(Interactable item)
        {
            if (!item.gameObject.activeInHierarchy || item.Root.IsBeingHeld || !item.throwable || item.throwable.IsMultiGrabChild ||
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
