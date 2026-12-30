using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    // The Hub is different from a facility: everything in it belongs to somebody's
    // own save. While a guest holds a shared item, the host's stays here, hidden.
    // Putting it down brings it back. Storing it makes it the guest's.
    internal sealed partial class Handovers
    {
        private readonly bool hub;
        private readonly HubLoans loans;
        private bool leaving;

        // Host: what a guest has, by gift. One gun can come back in pieces.
        private sealed class Escrow
        {
            internal ulong Owner;
            internal readonly List<Interactable> Pieces = new List<Interactable>();
            internal readonly HiddenItem Hidden = new HiddenItem();
        }
        private readonly Dictionary<Guid, Escrow> escrows = new Dictionary<Guid, Escrow>();
        internal int Lent => escrows.Count;
        internal int Kept { get; private set; }

        private static int Seed(GameObject part) => part && part.TryGetComponent<SerializableObjectRoot>(out var root) ? root.InstanceSeed : 0;

        // Guest: whether the host still counts on getting this back.
        internal bool Borrowed(Interactable item) => hub && item && mine.TryGetValue(item, out var entry) && entry.Gift != Guid.Empty;

        // Guest: this goes back to the host as soon as it lies somewhere.
        internal bool Returning(Interactable item) => hub && item && mine.TryGetValue(item, out var entry) && entry.Gift != Guid.Empty && !entry.Declined && !HubRecyclers.Stays(item);

        private void PutAside(Guid id, Away entry)
        {
            var escrow = new Escrow { Owner = entry.Owner };
            escrows.Add(id, escrow);
            Aside(escrow, entry.Item);
        }

        private void Aside(Escrow escrow, Interactable item)
        {
            shared.SetAway(item, true);
            escrow.Hidden.Hide(item, Everything(item));
            if (!escrow.Pieces.Contains(item)) escrow.Pieces.Add(item);
        }

        // The guest is gone or the host needs it now. It was here all along.
        private void Restore(Escrow escrow)
        {
            escrow.Hidden.Show();
            foreach (var piece in escrow.Pieces) if (piece) shared.SetAway(piece, false);
        }

        private bool Separate(GameObject part)
        {
            if (!part || !part.TryGetComponent<Interactable>(out var item)) return false;
            if (part.TryGetComponent<Storable>(out var stored) && stored.IsInStorage) { stored.inStorage.Remove(stored); return !stored.IsInStorage; }
            var body = item.virtualRigidbody;
            var group = body ? body.parent : null;
            if (!group || group.root == body) return true;
            if (part.TryGetComponent<Attachment>(out var attachment)) return attachment.Detach(false);
            if (!part.TryGetComponent<Magazine>(out var magazine) || !group.root.TryGetComponent<FirearmBase>(out var gun)) return false;
            foreach (var well in gun.GetMagazineWells())
                if (well && well.CurrentMagazine == magazine) return well.RemoveMagazine();
            return false;
        }

        // These parts left the hidden item for good, because the guest gave them
        // back or stored them. The rest is still with the guest.
        private void Leave(Guid id, HashSet<int> seeds)
        {
            if (!escrows.TryGetValue(id, out var escrow)) return;
            foreach (var piece in escrow.Pieces.ToArray())
            {
                if (!piece) { escrow.Pieces.Remove(piece); continue; }
                var all = Everything(piece);
                var gone = all.Where(p => seeds.Contains(Seed(p))).ToList();
                if (gone.Count == 0) continue;
                if (gone.Contains(piece.gameObject))
                {
                    foreach (var part in all.Except(gone).ToArray())
                    {
                        if (!Separate(part)) { gone.Add(part); continue; }
                        shared.Register(part.GetComponent<Interactable>(), true);
                        Aside(escrow, part.GetComponent<Interactable>());
                    }
                    escrow.Pieces.Remove(piece);
                    if (shared.RegisteredItem(piece)) shared.ConsumeAssembly(piece);
                }
                else foreach (var part in gone) if (!Separate(part)) Debug.LogWarning($"[Hand] {part.name} would not come off {piece.name}.");
                foreach (var part in gone)
                    if (part && part.activeSelf && part.TryGetComponent<Interactable>(out var item) && shared.RegisteredItem(item)) shared.ConsumeAssembly(item);
                Remove(gone);
            }
            if (escrow.Pieces.Count == 0) escrows.Remove(id);
        }

        private void WatchEscrows()
        {
            foreach (var id in escrows.Keys.ToArray())
            {
                var escrow = escrows[id];
                if (session.Tracks.ContainsKey(escrow.Owner)) continue;
                escrows.Remove(id);
                session.Recall(escrow.Owner, id);
                Restore(escrow);
                Debug.Log("[Hand] A guest left. What they held is back.");
            }
        }

        // Host: another guest wants their own item back while this one holds it.
        internal void Recall(Interactable item)
        {
            foreach (var id in escrows.Keys.ToArray())
            {
                var escrow = escrows[id];
                if (!escrow.Pieces.Contains(item)) continue;
                escrows.Remove(id);
                session.Recall(escrow.Owner, id);
                Restore(escrow);
            }
        }

        private static HashSet<int> Seeds(byte[] data, int start)
        {
            var seeds = new HashSet<int>();
            for (int at = start; at + 4 <= data.Length; at += 4) seeds.Add(BitConverter.ToInt32(data, at));
            seeds.Remove(0);
            return seeds;
        }

        // What a guest stored is theirs, and must not come back after a crash.
        private void Keep(Guid gift, byte[] data)
        {
            Leave(gift, Seeds(data, HeaderSize));
            HubLoans.Forget();
            Kept++;
            Debug.Log("[Hand] A guest kept a shared item.");
        }

        // Host, on the way out: a guest leaves with what is in their hands. The
        // ranges start with nothing carried, so there it all stays here.
        internal void Depart()
        {
            if (!hub || guest) return;
            foreach (var entry in away.Values) if (entry.Item) Restore(entry);
            away.Clear();
            foreach (var id in escrows.Keys.ToArray())
            {
                var escrow = escrows[id];
                if (session.Sandbox) { Restore(escrow); continue; }
                foreach (var piece in escrow.Pieces.ToArray())
                {
                    if (!piece) continue;
                    var all = Everything(piece);
                    if (shared.RegisteredItem(piece)) shared.ConsumeAssembly(piece);
                    Remove(all);
                }
            }
            escrows.Clear();
        }

        private void Restore(Away entry)
        {
            entry.Hidden?.Show();
            shared.SetAway(entry.Item, false);
        }

        // Guest: every part is on loan, also the ones still inside a pack.
        private void Borrow(Interactable item, Guid gift)
        {
            foreach (var part in Everything(item))
            {
                DoNotAutoStore.AddTo(part);
                part.GetComponent<DoNotAutoStore>().DeleteOnGrab = false;
                if (part.TryGetComponent<Interactable>(out var own)) mine[own] = new Mine { Gift = gift, Seed = Seed(part) };
            }
        }

        private static void Own(Interactable item)
        {
            if (!item) return;
            foreach (var part in Everything(item))
                if (part && part.TryGetComponent<DoNotAutoStore>(out var mark)) UnityEngine.Object.Destroy(mark);
        }

        // In this player's own storage, or fixed to something that is theirs.
        private bool Taken(Interactable item)
        {
            if (!item) return true;
            // One of a stack in the hand is not fixed to anything.
            if (item.throwable && item.throwable.parentMultiGrab is { } stack && stack)
                return stack.TryGetComponent<Storable>(out var pile) && pile.IsInStorage;
            var group = item.virtualRigidbody ? item.virtualRigidbody.parent : null;
            var whole = group && group.root && group.root.TryGetComponent<Interactable>(out var root) ? root : item;
            if (whole != item) return !mine.ContainsKey(whole);
            if (!item.TryGetComponent<Storable>(out var stored) || !stored.IsInStorage) return false;
            foreach (var bag in mine.Keys)
                if (bag && bag != item && bag.TryGetComponent<Bag>(out _) && SharedItems.Packed(bag).Contains(item)) return false;
            return true;
        }

        private void Claim(Interactable item, Mine entry)
        {
            var seeds = new HashSet<int> { entry.Seed };
            if (item) foreach (var part in Everything(item)) if (part.TryGetComponent<Interactable>(out var own) && Borrowed(own)) seeds.Add(mine[own].Seed);
            var data = new byte[HeaderSize + seeds.Count * 4];
            data[PoseSize] = KeptByGuest;
            entry.Gift.ToByteArray().CopyTo(data, GiftAt);
            int at = HeaderSize;
            foreach (int seed in seeds) { BitConverter.GetBytes(seed).CopyTo(data, at); at += 4; }
            receipts.Enqueue((Guid.NewGuid(), data));
            foreach (var own in mine.Where(m => m.Value.Gift == entry.Gift && seeds.Contains(m.Value.Seed)).Select(m => m.Key).ToArray())
            {
                mine.Remove(own);
                Own(own);
            }
            TakenItems.Home(seeds);
            HubLoans.Forget();
            if (!item) return;
            Kept++;
            Debug.Log($"[Hand] {item.name} is this player's now.");
        }

        // Guest, on the way out: wait for the answers that are still under way.
        // Then what is left here goes along, and the host lets go of it.
        internal bool HoldTravel(long now)
        {
            if (!hub || !guest) return false;
            if (leftAt == 0) leftAt = now;
            leaving = true;
            Report(now);
            bool waiting = receipts.Count != 0 || reported.Count != 0;
            foreach (var item in mine.Keys.ToArray())
            {
                var entry = mine[item];
                if (entry.Loan == Guid.Empty) continue;
                session.AskBack(entry.Loan);
                Consider(item, entry, now);
                waiting |= mine.TryGetValue(item, out var left) && left.Loan != Guid.Empty;
            }
            if (waiting && now - leftAt < 4000) return true;
            foreach (var item in mine.Keys.ToArray())
            {
                if (mine[item].Loan != Guid.Empty) session.CloseLoan(mine[item].Loan);
                if (mine[item].Own) continue;
                if (session.Sandbox) Discard(item);
                else Own(item);
            }
            mine.Clear();
            DropFalling();
            return false;
        }
        private long leftAt;

        // The host's item goes. What this player had put in it or on it is recorded first.
        private void Discard(Interactable item)
        {
            if (!item) return;
            var all = Everything(item);
            int before = TakenItems.Added;
            Record(all, null);
            if (item.Root.IsBeingHeld) item.Root.ForceDrop();
            Remove(all);
            if (hub && TakenItems.Added != before) HubLoans.Forget();
        }

        // Co-op ends here in the Hub, so both sides go back to what is theirs.
        private void CloseHub()
        {
            foreach (var entry in away.Values) if (entry.Item) Restore(entry);
            foreach (var escrow in escrows.Values) Restore(escrow);
            foreach (var item in mine.Keys.ToArray())
            {
                if (mine[item].Loan != Guid.Empty) session.CloseLoan(mine[item].Loan);
                if (!mine[item].Own) Discard(item);
            }
            away.Clear();
            escrows.Clear();
            mine.Clear();
        }
    }
}
