using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        internal bool Busy(Side side) => side == Side.Left ? left.Id != 0 : right.Id != 0;

        // The game's own call can leave the second hand on a long gun.
        internal static void DropWhole(Player player, Interactable item)
        {
            var root = item.Root;
            foreach (var hand in new[] { player.LeftInteractionHand, player.RightInteractionHand })
                if (hand && hand.HoldingInteractable == root) hand.ForceDrop();
            if (root && root.IsBeingHeld) root.ForceDrop();
        }

        // Host: takes an item out of this player's hands so that somebody else can have it.
        internal bool LetGo(Interactable item)
        {
            DropWhole(player, item);
            Register(item, true);
            if (!bodies.TryGetValue(item, out var body)) return false;
            body.Lease.Release();
            return true;
        }

        internal void RestHand(Side side, GrabPoint point, Transform template, Vector3 offset, Quaternion rotation) =>
            hands.Hold(side, point, template, offset, rotation, 0);

        // A hand whose item was taken must open before it can pick anything up again.
        internal void OpenHand(Side side)
        {
            if (side == Side.Left) { waitLeft = true; left = default; } else { waitRight = true; right = default; }
        }

        // Guest: the nearest loose item, measured to its surface.
        internal float Reach(Vector3 point, float within, out uint id, out uint epoch)
        {
            id = epoch = 0;
            float best = float.MaxValue;
            foreach (var view in views.Values)
            {
                var state = view.State;
                if (state.Owner != 0 || view.Shaded || !view.Root || Unwrapping(state.Content) || state.Stock.ForSale ||
                    (view.Root.position - point).sqrMagnitude > 1.2f * 1.2f) continue;
                float distance = HeldSolid.Distance(view.Root, point);
                if (distance >= within || distance >= best) continue;
                best = distance;
                id = state.Id;
                epoch = state.Epoch;
            }
            return best;
        }

        // Guest: what the host or another guest holds can be touched and taken.
        private void Harden(View view)
        {
            var state = view.State;
            bool held = (session.Playing || RealInHub) && state.Owner != 0 && state.Owner != session.LocalId &&
                state.Hand is Side.Left or Side.Right && !state.Stock.ForSale && view.Root;
            if (!held) { HeldSolid.Drop(ref view.Solid); return; }
            if (!view.Solid) view.Solid = HeldSolid.Add(view.Root, view.Asset.Object.transform, state.Owner, state.Hand);
            view.Solid.Owner = state.Owner;
            view.Solid.Side = state.Hand;
            view.Solid.Item = state.Id;
            view.Solid.Epoch = state.Epoch;
        }

        // Host: a guest takes an item out of the host's own hand.
        internal Interactable Snatch(uint id, uint epoch, ulong owner, Side side)
        {
            foreach (var entry in bodies)
            {
                var item = entry.Key;
                var body = entry.Value;
                if (body.Lease.Id != id) continue;
                if (!item || body.Lease.Owner != session.LocalId || body.Lease.Epoch != epoch || !item.Root.IsBeingHeld ||
                    !Movable(item, body) || !session.Tracks.TryGetValue(owner, out var track)) return null;
                var hand = side == Side.Left ? track.Latest.LeftHand : track.Latest.RightHand;
                if (!hand.IsValid || (Position(hand) - item.transform.position).sqrMagnitude > 1.5f * 1.5f || !Clear(track.Latest.Head, hand)) return null;
                DropWhole(player, item);
                body.Lease.Release();
                return item;
            }
            return null;
        }
    }
}
