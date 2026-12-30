using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    // Letting go of something at another player's holster, pouch or backpack puts it in there. It goes the usual way
    // through the host, and whoever wears it stores it in their own game. What does not fit falls to the floor.
    internal sealed partial class Handovers
    {
        private const byte PutIn = 224, Pack = 250;
        private const float PocketNear = .14f, PackNear = .12f;
        internal Func<int, Pocket> PocketAt;
        internal Func<ulong, bool> Gone;
        internal int Stowed { get; private set; }
        private readonly Interactable[] letGo = new Interactable[2];
        private readonly List<(Interactable Item, int Seed, ulong From, ulong To, byte Slot, long Until)> puts = new List<(Interactable, int, ulong, ulong, byte, long)>();
        private readonly List<(Interactable Item, ulong To, byte Slot, long Until)> placing = new List<(Interactable, ulong, byte, long)>();
        internal string TrialNear(Interactable item, Vector3 hand) => $"near={Nearest(item, hand, out ulong to, out byte slot)} to={to} slot={slot} loose={Loose(item)} echo={Echo(item)} held={item.IsBeingHeld} root={item.Root.IsBeingHeld} storable={item.throwable && item.throwable.Storable} size={(item.throwable && item.throwable.Storable ? 1 + (int)item.throwable.Storable.GetPocketSize() : 0)} hand={hand:F2} slots=" +
            string.Join(" ", session.Tracks.Values.SelectMany(t => new[] { t.Latest.LeftSlot, t.Latest.RightSlot }.Concat(t.Latest.Pockets ?? new Holster[0])).Select((p, i) => (p, i)).Where(p => p.p.Capacity != 0).Select(p => $"{p.i}:{p.p.Capacity}({p.p.Anchor.X:F2},{p.p.Anchor.Y:F2},{p.p.Anchor.Z:F2})"));
        private readonly List<(Interactable Item, byte Slot, long At)> stowing = new List<(Interactable, byte, long)>();

        private void WatchPuts(long now)
        {
            for (int i = 0; i < 2; i++)
            {
                var hand = i == 0 ? player.LeftInteractionHand : player.RightInteractionHand;
                var now1 = hand && hand.HoldingInteractable ? SharedItems.Primary(hand.HoldingInteractable) : null;
                var before = letGo[i];
                letGo[i] = now1;
                if (before && before != now1 && !Echo(before) && !LevelRecycler.IsActivePreview(before))
                {
                    bool there = Nearest(before, hand.transform.position, out ulong to, out byte slot);
                    if (there) placing.Add((before, to, slot, now + 300));
                }
            }
            // The game may need a moment until the item is really free.
            for (int i = placing.Count - 1; i >= 0; i--)
            {
                var (item, to, slot, until) = placing[i];
                if (item && now < until && !Loose(item)) continue;
                placing.RemoveAt(i);
                if (item && Loose(item)) Put(item, to, slot, now);
                else if (item) Debug.Log($"[Hand] {item.name} was not free for player={to}.");
            }
            for (int i = stowing.Count - 1; i >= 0; i--)
            {
                var (item, slot, at) = stowing[i];
                if (now < at) continue;
                stowing.RemoveAt(i);
                if (item && !item.Root.IsBeingHeld) Stow(item, slot);
            }
        }

        private bool Nearest(Interactable item, Vector3 hand, out ulong to, out byte slot)
        {
            to = 0;
            slot = 0;
            var stored = item.throwable ? item.throwable.Storable : null;
            if (!stored) return false;
            bool fits = stored.GetAllowPocket();
            int size = 1 + (int)stored.GetPocketSize();
            float best = PocketNear;
            foreach (var pair in session.Tracks)
            {
                var pose = pair.Value.Latest;
                if (Gone?.Invoke(pair.Key) == true || session.Raid && !session.Teammate(pair.Key) ||
                    (new Vector3(pose.Head.X, pose.Head.Y, pose.Head.Z) - hand).sqrMagnitude > 2 * 2) continue;
                for (int i = 0; fits && i < 2 + (pose.Pockets?.Length ?? 0); i++)
                {
                    var place = i == 0 ? pose.LeftSlot : i == 1 ? pose.RightSlot : pose.Pockets[i - 2];
                    if (place.Capacity == 0 || place.Capacity == Holster.Occupied || place.Capacity < size) continue;
                    var at = new Vector3(place.Anchor.X, place.Anchor.Y, place.Anchor.Z);
                    float far = Mathf.Min((at - hand).magnitude, (at - item.transform.position).magnitude);
                    if (far >= best) continue;
                    best = far;
                    to = pair.Key;
                    slot = (byte)i;
                }
            }
            if (to != 0 || Views == null) return to != 0;
            best = PackNear;
            foreach (var pair in Views)
            {
                if (pair.Key == 0 || !session.Tracks.ContainsKey(pair.Key) || Gone?.Invoke(pair.Key) == true || session.Raid && !session.Teammate(pair.Key)) continue;
                float far = Mathf.Min(pair.Value.PackDistance(hand), pair.Value.PackDistance(item.transform.position));
                if (far >= best) continue;
                best = far;
                to = pair.Key;
                slot = Pack;
            }
            return to != 0;
        }

        internal void TrialPut(Interactable item, ulong to, byte slot, long now) => Put(item, to, slot, now);
        private void Put(Interactable item, ulong to, byte slot, long now)
        {
            int seed = Seed(item.gameObject);
            if (seed == 0) return;
            Debug.Log($"[Hand] Puts {item.name} in {(slot == Pack ? "the backpack" : "pocket " + slot)} of player={to}.");
            if (!guest) { puts.Add((item, seed, session.LocalId, to, slot, now + 4000)); return; }
            var data = new byte[HeaderSize + 13];
            data[PoseSize] = PutIn;
            BitConverter.GetBytes(to).CopyTo(data, HeaderSize);
            data[HeaderSize + 8] = slot;
            BitConverter.GetBytes(seed).CopyTo(data, HeaderSize + 9);
            receipts.Enqueue((Guid.NewGuid(), data));
            // The player said where it goes, so it leaves at once.
            if (mine.TryGetValue(item, out var entry)) { entry.Declined = false; entry.TakenAt = Environment.TickCount; }
            else if (hub) loans.Rush(item);
        }

        private bool HearPut(ulong from, byte[] data, long now)
        {
            if (data[PoseSize] != PutIn || data.Length != HeaderSize + 13) return false;
            ulong to = BitConverter.ToUInt64(data, HeaderSize);
            int seed = BitConverter.ToInt32(data, HeaderSize + 9);
            if (to != from && seed != 0 && puts.Count < 40) puts.Add((null, seed, from, to, data[HeaderSize + 8], now + 4000));
            return true;
        }

        // Host: as soon as the item is here and free, it goes to whoever is to have it.
        private void UpdatePuts(long now)
        {
            for (int i = puts.Count - 1; i >= 0; i--)
            {
                var (known, seed, from, to, slot, until) = puts[i];
                if (now > until)
                {
                    puts.RemoveAt(i);
                    Debug.Log($"[Hand] What player={from} put in for player={to} never came.");
                    continue;
                }
                var item = known ? known : shared.BySeed(seed);
                if (!item || item.Root.IsBeingHeld || !Loose(item)) continue;
                if (!shared.RegisteredItem(item)) shared.Register(item, true);
                if (!shared.RegisteredItem(item) || shared.Hidden(item)) continue;
                puts.RemoveAt(i);
                if (to == session.LocalId) { if (Gifts(from)) stowing.Add((item, slot, now + 60)); }
                else if (session.Tracks.ContainsKey(to)) Offer(item, to, 0, now, slot, from);
            }
        }

        // The same choice as for taking things out.
        private bool Gifts(ulong from) => Robbable(from);

        private Vector3 PlaceOf(byte slot)
        {
            var pocket = slot == Pack ? null : PocketAt?.Invoke(slot);
            return pocket ? pocket.transform.position : player.Head.position - player.Head.forward * .3f - Vector3.up * .3f;
        }

        private void Stow(Interactable item, byte slot)
        {
            var stored = item.throwable ? item.throwable.Storable : null;
            if (!stored || stored.IsInStorage) return;
            bool done = false;
            if (slot != Pack && PocketAt?.Invoke(slot) is { } pocket && pocket && pocket.CanStore(stored, true)) { pocket.Store(stored, true, true); done = stored.IsInStorage; }
            else if (slot == Pack)
            {
                var worn = player.wearableSlots.backpack ? player.wearableSlots.backpack.Worn : null;
                if (worn && worn.TryGetComponent<Bag>(out var bag)) { bag.TryDump(stored, false); done = stored.IsInStorage; }
                // Some packs only have pockets.
                for (int i = 2 + Holster.Count - 1; !done && i >= 20; i--)
                    if (PocketAt?.Invoke(i) is { } side && side && !side.Occupied && side.CanStore(stored, true)) { side.Store(stored, true, true); done = stored.IsInStorage; }
            }
            if (done) Stowed++;
            Debug.Log($"[Hand] Another player put {item.name} {(done ? "in this one's " + (slot == Pack ? "backpack" : "pocket " + slot) : "here, but there was no room")}.");
        }
    }
}
