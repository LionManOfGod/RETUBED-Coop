using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedStores
    {
        private HubNpc.GuestShops guestShops;
        internal bool GuestShopsReady { get; private set; }
        private readonly Dictionary<StoreBox,Store> guestOwners = new();

        // Call from RestoreSolo before reactivating an original native box.
        private bool RestoreGuestBox(StoreBox box)
        {
            if (!box || !box.store) return false;
            if (!guestOwners.TryGetValue(box,out var shop)) return true;
            return shop && box.store == shop && !box.Purchased && box.Purchasable &&
                ((List<StoreBox>)inventory.GetValue(shop)).Contains(box) &&
                box.TryGetComponent<Interactable>(out var item) &&
                !item.IsBeingHeldOrJointedBodyIsHeld && !item.IsCompoundBody;
        }

        // Invoke only after native Start, before introducing a different root state.
        internal HubNpc.GuestShops BindGuestShops(HubManager hub)
        {
            if (!guest || !HubShopRuntime.Authorized(session,false) || guestShops != null || active != this)
                throw new InvalidOperationException("Invalid Hub projection binding.");
            IncludeAllNativeTills(hub);
            var view = new HubNpc.GuestShops(session,hub);
            foreach (var b in UnityEngine.Object.FindObjectsByType<StoreBox>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            {
                if (!b || b.gameObject.scene != hub.gameObject.scene || !b.Purchasable || b.Purchased) continue;
                if (!b.store || (view.Owns(b.store) && (!b.store.isActiveAndEnabled ||
                    !((List<StoreBox>)inventory.GetValue(b.store)).Contains(b))))
                    throw new InvalidOperationException("Unbound guest shop stock before projection.");
            }
            if (!GuestShopLifetime.Bind(view,hub.gameObject.scene.handle))
                throw new InvalidOperationException("Previous guest store teardown is incomplete.");
            guestShops = view;
            GuestShopsReady = HideGuestShopStock();
            return view;
        }

        private void IncludeAllNativeTills(HubManager hub)
        {
            tills = UnityEngine.Object.FindObjectsByType<StoreCheckOut>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                .Where(t => t && t.gameObject.scene == hub.gameObject.scene).ToArray();
            if (tills.Any(t => !GuestShopLifetime.Idle(t)))
                throw new InvalidOperationException("Cannot join with a pending checkout or held scanner.");
        }

        // Slot roots can be inactive, while native stock boxes are scene roots.
        // Poll even after hiding a slot because native async restock spans frames.
        internal bool HideGuestShopStock()
        {
            if (guestShops == null) return true;
            if (active != this || !HubShopRuntime.Projecting(session,false) || !HubShopRuntime.IsBound(guestShops))
                throw new InvalidOperationException("Guest shop owner or projection lost.");
            bool ready = true;
            foreach (var shop in guestShops.Originals)
            {
                if (!GuestShopLifetime.Ready(shop)) return false;
                var native = (List<StoreBox>)inventory.GetValue(shop);
                foreach (var box in native)
                {
                    if (!box || box.store != shop || !box.Purchasable || box.Purchased ||
                        !box.isActiveAndEnabled || !box.gameObject.activeSelf) continue;
                    if (!box.TryGetComponent<Interactable>(out var item) ||
                        item.IsBeingHeldOrJointedBodyIsHeld || item.IsCompoundBody)
                    {
                        ready = false;
                        continue;
                    }
                    // Never disable purchased items or host BoxDisplay meshes.
                    guestOwners[box] = shop;
                    hidden.Add(box);
                    box.gameObject.SetActive(false);
                }
            }
            return ready;
        }

        // Before RestoreSolo, include tills hidden since the last scan, so
        // stale overlaps are removed even while shop roots are inactive.
        internal void IncludeGuestShopTills()
        {
            if (guestShops == null) return;
            tills = tills.Concat(guestShops.Originals.SelectMany(s =>
                s.GetComponentsInChildren<StoreCheckOut>(true))).Where(t => t).Distinct().ToArray();
        }
    }
}
