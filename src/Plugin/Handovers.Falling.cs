using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    // Guest: what this player lets go of keeps its own motion here until it lies still,
    // although the host has it already. A hand that catches it keeps the same object.
    internal sealed partial class Handovers
    {
        private const long CatchLimit = 2000;

        private sealed class Falling
        {
            internal Interactable Item;
            internal List<GameObject> Parts;
            internal uint Id;
            internal long Since, Rest, AskedAt;
            internal Side Side;
        }
        private readonly List<Falling> falling = new List<Falling>();
        // These copies must not hit, sell or count for anything. The host's does.
        private static readonly HashSet<Interactable> echoes = new HashSet<Interactable>();
        internal int StillFalling => falling.Count;
        internal int Caught { get; private set; }
        internal int Settled { get; private set; }

        internal static bool Echo(Interactable item) => item && echoes.Contains(item);
        internal static bool Echo(Component part) => echoes.Count != 0 && part && Echo(part.GetComponentInParent<Interactable>());

        private static bool KeepsFalling(Interactable item)
        {
            if (!item || !item.gameObject.activeInHierarchy || !item.Rigidbody || item.IsCompoundBody || item.GetComponent<Bag>() ||
                item.throwable && (item.throwable.IsMultiGrabChild || item.throwable.Storable && item.throwable.Storable.IsInStorage)) return false;
            return item.GetComponent<FirearmBase>() || item.GetComponent<Magazine>() || item.GetComponent<Attachment>() ||
                item.TryGetComponent<SerializableObjectRoot>(out var root) && root.ItemDef.GetAsset() is { } def && def && def.HasProperty<ItemMeleeWeaponDef>();
        }

        private bool KeepFalling(Interactable item, Mine entry, uint id, long now)
        {
            if (id == 0 || leaving || entry.Own || !KeepsFalling(item)) return false;
            falling.Add(new Falling { Item = item, Parts = entry.Sent, Id = id, Since = now });
            foreach (var part in entry.Sent)
                if (part && part.TryGetComponent<Interactable>(out var inside)) echoes.Add(inside);
            return true;
        }

        private void UpdateFalling(long now)
        {
            for (int i = falling.Count - 1; i >= 0; i--)
            {
                var fall = falling[i];
                var item = fall.Item;
                if (!item) { Land(fall); continue; }
                bool held = item.Root.IsBeingHeld;
                if (fall.AskedAt != 0)
                {
                    if (now - fall.AskedAt < CatchLimit) continue;
                    // Somebody else was faster.
                    if (held) SharedItems.DropWhole(player, item);
                    Debug.Log($"[Hand] The host kept {item.name}.");
                    Land(fall);
                    continue;
                }
                if (held)
                {
                    var side = SharedItems.Primary(player.LeftInteractionHand.HoldingInteractable) == item ? Side.Left : Side.Right;
                    if (shared.Shade(fall.Id, out uint epoch))
                    {
                        fall.AskedAt = now;
                        fall.Side = side;
                        Want(fall.Id, epoch, side, Near);
                    }
                    else if (now - fall.Since > CatchLimit) { Debug.Log($"[Hand] {item.name} never came back."); SharedItems.DropWhole(player, item); Land(fall); }
                    continue;
                }
                if (shared.Trail(fall.Id, item, fall.Since, ref fall.Rest, now)) continue;
                Settled++;
                Land(fall);
            }
        }

        // From here on the host's copy is the one to see.
        private void Land(Falling fall)
        {
            falling.Remove(fall);
            shared.Unshade(fall.Id);
            Forget(fall);
            Remove(fall.Parts);
        }

        private static void Forget(Falling fall)
        {
            foreach (var part in fall.Parts)
                if (part && part.TryGetComponent<Interactable>(out var inside)) echoes.Remove(inside);
            echoes.RemoveWhere(e => !e);
        }

        // The host lets this player have it back. It never left the hand.
        private bool Catch(Guid id, byte[] data, Side side, long now)
        {
            var fall = falling.Find(f => f.AskedAt != 0 && f.Side == side && f.Item);
            if (fall == null || (data[PoseSize] & (Far | Scoop | Load)) != 0) return false;
            int start = HeaderSize + data[HeaderSize - 1];
            var state = data.Length > start ? OwnSaves.Unpack(data.Skip(start).ToArray()) : null;
            int seed = Seed(fall.Item.gameObject);
            if (state == null || seed == 0 || !state.Objects.Any(o => o.InstanceSeed == seed)) return false;
            falling.Remove(fall);
            Forget(fall);
            var item = fall.Item;
            bool yours = (data[PoseSize] & Yours) != 0;
            if (hub && yours) Own(item);
            else if (hub) Borrow(item, id);
            else mine[item] = new Mine { Gift = id };
            LastItem = item;
            Sent++;
            Caught++;
            session.AnswerGift(id, true);
            if (!hub || yours) TakenItems.Home(Everything(item).Select(Seed));
            if (hub && yours) HubLoans.Forget();
            Debug.Log($"[Hand] Kept hold of {item.name}. {now - fall.AskedAt} ms");
            return true;
        }

        private void DropFalling()
        {
            foreach (var fall in falling.ToArray())
            {
                if (fall.Item && fall.Item.Root.IsBeingHeld) SharedItems.DropWhole(player, fall.Item);
                Land(fall);
            }
        }

        // How fast it spins, which the host's copy goes on with.
        private const int SpinAt = PoseSize + 13;
        private static Vector3 Spin(byte[] data)
        {
            Vector3 spin = default;
            for (int i = 0; i < 3; i++) spin[i] = BitConverter.ToSingle(data, SpinAt + i * 4);
            return spin.sqrMagnitude < 2500 ? spin : Vector3.zero;
        }
    }
}
