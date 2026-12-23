using System.Collections.Generic;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        private readonly HashSet<Interactable> packed = new HashSet<Interactable>();
        private readonly HashSet<Bag> knownBags = new HashSet<Bag>();
        private long nextBags;
        internal int BagsShared => knownBags.Count;

        // Enemy packs fall loose when they die. Until then the pack belongs to its wearer.
        private void ShareBags(long now)
        {
            if (!session.Playing || session.Sandbox || now < nextBags) return;
            nextBags = now+500;
            foreach (var bag in Object.FindObjectsByType<Bag>(FindObjectsSortMode.None))
            {
                if (!bag.TryGetComponent<SosigWearable>(out var worn) || worn.Wearing || !bag.Interactable ||
                    bag.Storable && bag.Storable.IsInStorage) continue;
                foreach (var item in Contents(bag)) packed.Add(Primary(item));
                if (knownBags.Contains(bag) || bodies.Count >= Limit-16) continue;
                Register(bag.Interactable,true);
                if (bodies.ContainsKey(bag.Interactable)) knownBags.Add(bag);
            }
            // Weapons and hats that a fallen enemy no longer holds or wears.
            foreach (var weapon in Object.FindObjectsByType<SosigHoldable>(FindObjectsSortMode.None))
                if (!weapon.IsBeingHeld && !weapon.GetOwner() && weapon.PlayerInteractable) Drop(weapon.PlayerInteractable);
            foreach (var worn in Object.FindObjectsByType<SosigWearable>(FindObjectsSortMode.None))
                if (!worn.Wearing && !worn.GetComponent<Bag>() && worn.TryGetComponent<Interactable>(out var hat)) Drop(hat);
            knownBags.RemoveWhere(b => !b);
            packed.RemoveWhere(i => !i);
        }

        private void Drop(Interactable item)
        {
            item = Primary(item);
            if (!item || bodies.ContainsKey(item) || bodies.Count >= Limit-64 || !item.gameObject.activeInHierarchy ||
                item.TryGetComponent<Storable>(out var stored) && stored.IsInStorage) return;
            Register(item,true);
        }

        private static IEnumerable<Interactable> Contents(Bag bag) => bag.storageGrids.Where(g => g?.grid)
            .SelectMany(g => g.grid.GetStored()).Where(s => s).Select(s => s.GetComponent<Interactable>()).Where(i => i);

        internal static bool Holds(Interactable item) => item.TryGetComponent<Bag>(out _);

        // Packs in a guest's hand. The guest gets the real one, see Handovers.
        internal void HeldPacks(List<(Interactable Item, ulong Owner, Side Hand)> found)
        {
            foreach (var entry in bodies)
            {
                var body = entry.Value;
                if (entry.Key && body.Driven && !body.Suspended && !body.Lease.Stored && body.Lease.Owner != session.LocalId &&
                    Holds(entry.Key)) found.Add((entry.Key,body.Lease.Owner,body.Lease.Hand));
            }
        }

        // Out of the room, but not gone until the guest confirms it.
        internal void PutAway(Interactable item)
        {
            var body = bodies[item];
            Restore(item,body,false);
            body.Suspended = true;
            body.Lease.Invalidate();
            item.Root.gameObject.SetActive(false);
        }

        // What a returned pack holds is shared when somebody takes it out.
        internal void Unpacked(Interactable item)
        {
            if (!item.TryGetComponent<Bag>(out var bag)) return;
            foreach (var part in Contents(bag)) packed.Add(Primary(part));
        }

        internal static Interactable[] Packed(Interactable item) =>
            item.TryGetComponent<Bag>(out var bag) ? Contents(bag).ToArray() : new Interactable[0];
    }
}
