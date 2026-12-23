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

        // A guest cannot reach into the host's grids. Pulling the trigger on a
        // held pack empties it, and what falls out is shared like other loot.
        private void OpenHeldBags(long now)
        {
            foreach (var entry in bodies)
            {
                var body = entry.Value;
                if (!body.Driven || body.Suspended || body.Lease.Stored || !entry.Key ||
                    !entry.Key.TryGetComponent<Bag>(out var bag) ||
                    !session.Tracks.TryGetValue(body.Lease.Owner,out var track)) continue;
                var grip = body.Lease.Hand == Side.Left ? track.Latest.LeftGrip : track.Latest.RightGrip;
                if (grip.Id != body.Lease.Id || !SharedGunInput.Confirmed(body.Lease,session.Tracks,now)) { body.BagReady = false; continue; }
                if (grip.Trigger <= 10) body.BagReady = true;
                if (!body.BagReady || grip.Trigger < 180) continue;
                body.BagReady = false;
                Empty(bag,body.Lease.Id);
                return;
            }
        }

        private void Empty(Bag bag, uint id)
        {
            bag.SetOpen(true,true);
            var items = Contents(bag).ToArray();
            int moved = 0;
            var from = bag.transform.position+Vector3.up*.08f;
            foreach (var item in items)
            {
                var stored = item.GetComponent<Storable>();
                var grid = bag.storageGrids.First(g => g?.grid && g.grid.GetStored().Contains(stored)).grid;
                grid.Remove(stored);
                float turn = moved*2.4f;
                var to = from+new Vector3(Mathf.Cos(turn),0,Mathf.Sin(turn))*(.18f+.03f*(moved%4));
                if (Physics.Linecast(from,to,out var wall,Singleton<AIManager>.I.environmentLayerMask,QueryTriggerInteraction.Ignore))
                    to = Vector3.Lerp(from,wall.point,.7f);
                var root = item.Root.transform;
                root.position = to;
                if (item.Rigidbody) { item.Rigidbody.position = to; item.Rigidbody.linearVelocity = Vector3.zero; }
                Register(item,true);
                if (bodies.ContainsKey(Primary(item))) moved++;
                else Debug.LogWarning($"[Bag] {item.name} fell out but could not be shared.");
            }
            nextSend = 0;
            Debug.Log($"[Bag] Guest emptied bag={id} items={items.Length} shared={moved}");
        }
    }
}
