using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.PCG;
using Footlong.Content;
using Footlong.Serialization;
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
            foreach (var bag in UnityEngine.Object.FindObjectsByType<Bag>(FindObjectsSortMode.None))
            {
                if (!bag.TryGetComponent<SosigWearable>(out var worn) || worn.Wearing || !bag.Interactable ||
                    bag.Storable && bag.Storable.IsInStorage) continue;
                foreach (var item in Contents(bag)) packed.Add(Primary(item));
                if (knownBags.Contains(bag) || bodies.Count >= Limit-16) continue;
                Register(bag.Interactable,true);
                if (bodies.ContainsKey(bag.Interactable)) knownBags.Add(bag);
            }
            // Weapons and hats that a fallen enemy no longer holds or wears.
            foreach (var weapon in UnityEngine.Object.FindObjectsByType<SosigHoldable>(FindObjectsSortMode.None))
                if (!weapon.IsBeingHeld && !weapon.GetOwner() && weapon.PlayerInteractable) Drop(weapon.PlayerInteractable);
            foreach (var worn in UnityEngine.Object.FindObjectsByType<SosigWearable>(FindObjectsSortMode.None))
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

        // Items in a guest's hand that the guest should get for real, see Handovers.
        internal void Held(List<(Interactable Item, ulong Owner, Side Hand)> found, bool all)
        {
            foreach (var entry in bodies)
            {
                var body = entry.Value;
                if (entry.Key && body.Driven && !body.Suspended && !body.Lease.Stored && body.Lease.Owner != session.LocalId &&
                    (Holds(entry.Key) || all && Movable(entry.Key,body))) found.Add((entry.Key,body.Lease.Owner,body.Lease.Hand));
            }
        }

        // Coins, capsules, live explosives and shop boxes act on the host's
        // level while a guest holds them. They stay shared.
        private static bool Movable(Interactable item, Body body) => !body.Stock && !body.Parcel && !body.Capsule &&
            body.Grenade == null && Movable(item);

        internal static bool Movable(Interactable item) => item && item.throwable && item.throwable.Storable &&
            !item.throwable.IsMultiGrabChild && !item.IsCompoundBody && (!item.GetComponent<KeyItem>() || item.GetComponent<SecCard>()) &&
            !item.GetComponent<PowerupCapsule>() && !item.GetComponent<StoreBox>() &&
            !item.GetComponentInChildren<SimpleDestructible>(true) && !item.GetComponentInChildren<ContainerHingedLid>(true) &&
            !item.GetComponentInChildren<LootPoint>(true) && !item.GetComponentInChildren<PneumaticContainer>(true) && GrenadeGrip.For(item.gameObject) == null &&
            !(item.TryGetComponent<SerializableObjectRoot>(out var root) && root.ItemDef.GetAsset() is { } def && def.HasProperty<ItemMoneyDef>());

        // Guest: asks the host for an item the hand is pointing at.
        internal Action<uint, uint, Side> FarPull;
        internal bool RealInHub;

        // Host: a free item the player can see and that the game would let them pull.
        internal Interactable Pulled(uint id, uint epoch, ulong owner)
        {
            foreach (var entry in bodies)
            {
                var item = entry.Key;
                var body = entry.Value;
                if (body.Lease.Id != id) continue;
                string why = !item ? "gone" : body.Lease.Epoch != epoch ? "changed" : body.Lease.Owner != 0 ? "held by " + body.Lease.Owner :
                    body.Suspended ? "away" : !Movable(item,body) ? "not movable" : item.IsBeingHeldOrJointedBodyIsHeld ? "in the host's hand" : !Allowed(owner) ? "player may not" : null;
                if (why != null || !session.Tracks.TryGetValue(owner,out var track)) { Debug.Log($"[Hand] Pull of {id} refused: {why ?? "no player"}"); return null; }
                var pose = PresencePlugin.Capture(item.transform);
                pose = new TrackedPose(pose.X,pose.Y+.03f,pose.Z,0,0,0,1);
                float far = ItemLease.DistanceSquared(track.Latest.Head,pose);
                if (far > 6.5f*6.5f || !Clear(track.Latest.Head,pose) || AcceptPickup != null && !AcceptPickup(item))
                {
                    Debug.Log($"[Hand] Pull of {item.name} refused: distance={Mathf.Sqrt(far):F1} head={Position(track.Latest.Head)} item={item.transform.position}");
                    return null;
                }
                OrderCredit.TrackGuest(owner,EventTracker.EventType.Grab,item);
                return item;
            }
            return null;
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

        // In the Hub the host keeps its own item, hidden, while a guest has the real one.
        internal void SetAway(Interactable item, bool away)
        {
            if (!item || !bodies.TryGetValue(item,out var body)) return;
            if (away)
            {
                Restore(item,body,false);
                body.Lease.Invalidate();
            }
            body.Suspended = body.Away = away;
        }

        // What a returned pack holds is shared when somebody takes it out.
        internal void Unpacked(Interactable item)
        {
            foreach (var part in Packed(item)) packed.Add(Primary(part));
        }

        internal static Interactable[] Packed(Interactable item) =>
            item.GetComponentsInChildren<GridStorage>(true).SelectMany(g => g.GetStored()).Where(s => s)
                .Select(s => s.GetComponent<Interactable>()).Where(i => i && i != item).Distinct().ToArray();
    }
}
