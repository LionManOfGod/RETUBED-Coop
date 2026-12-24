using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    // Guest: an unpaid box stays the host's, because the shop's till has to see it. While
    // this player holds one, their hand has a real box of its own here. The host's follows.
    internal sealed partial class SharedItems
    {
        private sealed class StockHold
        {
            internal uint Id;
            internal StoreBox Box;
            internal Interactable Item;
            internal Renderer[] Hidden;
        }
        private readonly StockHold[] stockHeld = new StockHold[2];
        internal static int RealBoxes;

        // A hand that holds such a box still grips the host's.
        internal bool HoldsStock(Side side)
        {
            var held = stockHeld[side == Side.Left ? 0 : 1];
            var hand = side == Side.Left ? player.LeftInteractionHand : player.RightInteractionHand;
            return held != null && held.Item && hand && hand.HoldingInteractable && hand.HoldingInteractable.Root == held.Item.Root;
        }

        internal StoreBox StockIn(Side side) => stockHeld[side == Side.Left ? 0 : 1]?.Box;

        private void UpdateStockHold()
        {
            if (!guest || !Wide) return;
            for (int i = 0; i < 2; i++)
            {
                var side = i == 0 ? Side.Left : Side.Right;
                var hand = i == 0 ? player.LeftInteractionHand : player.RightInteractionHand;
                uint id = i == 0 ? left.Id : right.Id;
                bool valid = id != 0 && views.TryGetValue(id, out var view) && view.Root && view.State.Stock.ForSale &&
                    view.State.Owner == session.LocalId && view.State.Hand == side;
                var held = stockHeld[i];
                if (held != null && (!valid || held.Id != id || !HoldsStock(side))) { PutBack(i); continue; }
                if (held != null || !valid || !hand || hand.IsHoldingSomething) continue;
                stockHeld[i] = Take(id, views[id], hand);
            }
        }

        private StockHold Take(uint id, View view, InteractionHand hand)
        {
            if (!items.TryGetValue(view.State.Content, out var def) || !items.TryGetValue(view.State.Stock.Product, out var product)) return null;
            var made = Items.SpawnItem(def, view.Root.position, view.Root.rotation);
            if (!made) return null;
            var box = made.GetComponent<StoreBox>();
            var item = made.GetComponent<Interactable>();
            if (!box || !item) { Object.Destroy(made); return null; }
            box.customPrice = view.State.Stock.Price;
            box.SetContents(product, view.State.Stock.Quantity);
            var held = new StockHold { Id = id, Box = box, Item = item, Hidden = view.Root.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToArray() };
            foreach (var part in held.Hidden) part.enabled = false;
            HeldSolid.Drop(ref view.Solid);
            hand.ForceGrab(item);
            RealBoxes++;
            Debug.Log($"[Hand] Holds the real box of {product.name} before it is paid for.");
            return held;
        }

        internal void ReleaseStock(Side side) => PutBack(side == Side.Left ? 0 : 1);

        private void PutBack(int index)
        {
            var held = stockHeld[index];
            stockHeld[index] = null;
            if (held == null) return;
            foreach (var part in held.Hidden) if (part) part.enabled = true;
            if (!held.Item) return;
            if (held.Item.Root.IsBeingHeld) held.Item.Root.ForceDrop();
            held.Item.gameObject.SetActive(false);
            Object.Destroy(held.Item.gameObject);
        }
    }
}
