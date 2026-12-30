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
            foreach (var bag in Present.All<Bag>())
            {
                if (!bag.TryGetComponent<SosigWearable>(out var worn) || worn.Wearing || !bag.Interactable ||
                    bag.Storable && bag.Storable.IsInStorage) continue;
                foreach (var item in Contents(bag)) packed.Add(Primary(item));
                if (knownBags.Contains(bag) || bodies.Count >= Limit-16) continue;
                Register(bag.Interactable,true);
                if (bodies.ContainsKey(bag.Interactable)) knownBags.Add(bag);
            }
            // Weapons and hats that a fallen enemy no longer holds or wears.
            foreach (var weapon in Present.All<SosigHoldable>())
                if (!weapon.IsBeingHeld && !weapon.GetOwner() && weapon.PlayerInteractable) Drop(weapon.PlayerInteractable);
            foreach (var worn in Present.All<SosigWearable>())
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
        internal void Held(List<(Interactable Item, ulong Owner, Side Hand)> found, bool all, long now)
        {
            foreach (var entry in bodies)
            {
                var body = entry.Value;
                if (entry.Key && body.Driven && now >= body.StayUntil && !body.Suspended && !body.Lease.Stored && body.Lease.Owner != session.LocalId &&
                    (Holds(entry.Key) || all && Movable(entry.Key,body))) found.Add((entry.Key,body.Lease.Owner,body.Lease.Hand));
            }
        }

        // Older trials steer the host's copy by gesture. Normal play hands over
        // coins, capsules, explosives, bought boxes and breakable things as well.
        internal static bool Wide;

        // An unpaid box belongs to the shop, and the host's till has to see it.
        private static bool Movable(Interactable item, Body body) => !body.Stock &&
            (Wide || !body.Parcel && !body.Capsule && body.Grenade == null) && Movable(item);

        internal static bool Movable(Interactable item) => item && item.throwable &&
            !item.throwable.IsMultiGrabChild && !item.IsCompoundBody && Fit(item);

        // Fuel cells and live grenades have no place in a pocket, but in a hand.
        internal static bool Fit(Interactable item) => item && item.throwable &&
            (!item.GetComponent<KeyItem>() || item.GetComponent<SecCard>()) && !item.GetComponentInChildren<ContainerHingedLid>(true) &&
            (Wide ? (item.throwable.Storable || Charge.Explosive(item.gameObject) || item.GetComponentInChildren<SimpleDestructible>(true)) &&
                item.TryGetComponent<SerializableObjectRoot>(out _) && !(item.TryGetComponent<StoreBox>(out var box) && box.Purchasable && !box.Purchased) &&
                !item.GetComponentInChildren<LootPoint>(true) && !item.GetComponentInChildren<PneumaticContainer>(true) : Plain(item));

        private static bool Plain(Interactable item) => item.throwable.Storable &&
            !item.GetComponent<PowerupCapsule>() && !item.GetComponent<StoreBox>() && !item.GetComponentInChildren<SimpleDestructible>(true) &&
            !item.GetComponentInChildren<LootPoint>(true) && !item.GetComponentInChildren<PneumaticContainer>(true) && GrenadeGrip.For(item.gameObject) == null &&
            !(item.TryGetComponent<SerializableObjectRoot>(out var root) && root.ItemDef.GetAsset() is { } def && def.HasProperty<ItemMoneyDef>());

        // Guest: asks the host for an item the hand is pointing at.
        internal Action<uint, uint, Side> FarPull;
        internal bool RealInHub;

        // Host: a free item the player can see and that the game would let them pull.
        internal Interactable Pulled(uint id, uint epoch, ulong owner, Side side, long now)
        {
            foreach (var entry in bodies)
            {
                var item = entry.Key;
                var body = entry.Value;
                if (body.Lease.Id != id) continue;
                string why = !item ? "gone" : body.Lease.Epoch != epoch ? "changed" : body.Lease.Owner != 0 ? "held by " + body.Lease.Owner :
                    body.Suspended ? "away" : !Movable(item,body) && !(Wide && body.Stock) ? "not movable" : item.IsBeingHeldOrJointedBodyIsHeld ? "in the host's hand" : !Allowed(owner) ? "player may not" : null;
                if (why != null || !session.Tracks.TryGetValue(owner,out var track)) { Debug.Log($"[Hand] Pull of {id} refused: {why ?? "no player"}"); return null; }
                var pose = PresencePlugin.Capture(item.transform);
                pose = new TrackedPose(pose.X,pose.Y+.03f,pose.Z,0,0,0,1);
                float far = ItemLease.DistanceSquared(track.Latest.Head,pose);
                if (far > 6.5f*6.5f || !Clear(track.Latest.Head,pose) && !Seen(track.Latest.Head,item) || AcceptPickup != null && !AcceptPickup(item))
                {
                    Debug.Log($"[Hand] Pull of {item.name} refused: distance={Mathf.Sqrt(far):F1} head={Position(track.Latest.Head)} item={item.transform.position}");
                    return null;
                }
                if (body.Stock)
                {
                    // The shop keeps an unpaid box. The guest gets hold of the host's, as by touch.
                    var hand = side == Side.Left ? track.Latest.LeftHand : track.Latest.RightHand;
                    if (!hand.IsValid || !Clear(track.Latest.Head,hand)) return null;
                    var at = Position(hand) + Rotation(hand)*Vector3.forward*Mathf.Min(.12f,body.Stock.BoxSize.z*.5f);
                    item.transform.position = item.Rigidbody.position = at;
                    if (!item.Rigidbody.isKinematic) item.Rigidbody.linearVelocity = item.Rigidbody.angularVelocity = Vector3.zero;
                    body.Lease.Resume(owner,side,now);
                    nextSend = 0;
                    return null;
                }
                OrderCredit.TrackGuest(owner,EventTracker.EventType.Grab,item);
                return item;
            }
            return null;
        }

        internal static bool TrialSeen(TrackedPose head, Interactable item, out bool origin)
        {
            var pose = PresencePlugin.Capture(item.transform);
            origin = Clear(head,new TrackedPose(pose.X,pose.Y+.03f,pose.Z,0,0,0,1));
            return origin || Seen(head,item);
        }

        // Guest: free items of the same kind within reach of the hand.
        internal IEnumerable<(uint Id, uint Epoch)> Near(Vector3 point, float reach, int profile)
        {
            foreach (var view in views.Values)
                if (view.State.Owner == 0 && !view.Shaded && view.Stack != 0 && view.Stack == profile && view.Root &&
                    (view.Root.position-point).sqrMagnitude <= reach*reach) yield return (view.State.Id,view.State.Epoch);
        }

        internal DamageSource SourceOf(ulong owner)
        {
            var source = player.GetDamageSource();
            if (targets.TryGetValue(owner,out var target)) source.entity = target.Id;
            return source;
        }

        internal void ThrownBy(Interactable item, ulong owner)
        {
            // A thrown knife or hatchet earns its kill for the one who threw it.
            if (item.Rigidbody && item.Rigidbody.linearVelocity.sqrMagnitude >= .1f && bodies.TryGetValue(item,out var body) && targets.TryGetValue(owner,out var target))
                body.Thrower = target;
            if (!Charge.Live(item.gameObject)) return;
            if (item.TryGetComponent<HandGrenade>(out var grenade)) grenade.SetDamageSource(SourceOf(owner));
            else if (item.TryGetComponent<TechGrenade>(out var tech)) tech.SetDamageSource(SourceOf(owner));
        }

        // The guest keeps the host's copy in the hand for now, see Handovers.AskFor.
        internal void Stay(Interactable item, long until) { if (item && bodies.TryGetValue(item,out var body)) body.StayUntil = until; }
        internal void Show(Interactable item, ulong owner, Side side, long now)
        {
            if (!bodies.TryGetValue(item,out var body) || body.Lease.Owner != 0 || !session.Tracks.TryGetValue(owner,out var track)) return;
            var hand = side == Side.Left ? track.Latest.LeftHand : track.Latest.RightHand;
            if (hand.IsValid && (item.transform.position-Position(hand)).sqrMagnitude > .4f*.4f) item.transform.position = item.Rigidbody.position = Position(hand);
            body.Suspended = false;
            body.StayUntil = now+3000;
            body.Lease.Resume(owner,side,now);
            nextSend = 0;
        }

        internal bool BoughtBy(Interactable item, ulong owner) => item && bodies.TryGetValue(item,out var body) && body.Buyer == owner && owner != 0;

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
        internal Interactable BySeed(int seed)
        {
            foreach (var entry in bodies)
                if (entry.Key && !entry.Value.Suspended && entry.Key.TryGetComponent<SerializableObjectRoot>(out var root) && root.InstanceSeed == seed) return entry.Key;
            return null;
        }
        internal bool Hidden(Interactable item) => item && bodies.TryGetValue(item,out var body) && body.Away;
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
