using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedStores
    {
        private static readonly System.Reflection.FieldInfo scanVolume = AccessTools.Field(typeof(StoreCheckOut),"scanVolume");

        private static void BeforeTrigger(bool ___waitingForTriggerRelease,out bool __state) =>
            __state = ___waitingForTriggerRelease;

        private static void AfterTrigger(StoreCheckOut __instance,bool ___waitingForTriggerRelease,bool __state)
        {
            var shop = active;
            if (shop == null || !shop.guest || __state || !___waitingForTriggerRelease ||
                !__instance.GetComponent<Interactable>().IsBeingHeld) return;
            shop.RequestScan(__instance,PresencePlugin.Capture(__instance.transform));
        }

        private bool RequestScan(StoreCheckOut scanner,TrackedPose pose)
        {
            foreach (var s in shared.States())
            {
                if (!s.Stock.ForSale || s.Owner != 0 && s.Owner != session.LocalId ||
                    !Inside(scanner,shared.DisplayedBox(s.Id),pose)) continue;
                return session.ScanOffer(s.Id,s.Epoch,s.Stock.Price,pose,now);
            }
            return false;
        }

        // Transform the guest barcode into the host scanner's local space.
        // Never move a host-held scanner to process someone else's input.
        private static bool Inside(StoreCheckOut scanner,StoreBox.BoxShape shape,TrackedPose pose)
        {
            if (shape == null || !pose.IsValid) return false;
            var volume = (Volume)scanVolume.GetValue(scanner);
            if (!volume) return false;
            var origin = new Vector3(pose.X,pose.Y,pose.Z);
            var turn = new Quaternion(pose.Qx,pose.Qy,pose.Qz,pose.Qw).normalized;
            var delta = scanner.transform.rotation*Quaternion.Inverse(turn);
            var root = shape.gameObject.transform;
            foreach (var code in shape.barCodePoints)
            {
                var world = code.WorldPosition(root);
                if (Vector3.Dot(code.WorldRotation(root)*Vector3.forward,turn*Vector3.forward) >= 0 ||
                    !volume.ContainsPoint(scanner.transform.position + delta*(world-origin))) continue;
                if (!Physics.Linecast(origin,world,Singleton<AIManager>.I.environmentLayerMask & ~(1 << 11),
                    QueryTriggerInteraction.Ignore)) return true;
            }
            return false;
        }

        // Nobody else holds it. As in solo, the hand scanner sells a box where it stands.
        private bool Free(Interactable item,ulong buyer) => shared.CurrentHolder(item,now) is var holder && (holder == 0 || holder == buyer);

        private void RemoteScan(ulong buyer,uint id,uint epoch,int amount,TrackedPose pose)
        {
            // Pump invokes us before the regular stores.Update on this frame.
            // The accepted hand can already be newer than the previous frame's
            // clock. Use the host receipt stamp for the synchronous first
            // checkout step. Subsequent Update calls still advance the clock.
            if (!session.Tracks.TryGetValue(buyer,out var track)) return;
            now = track.ScanAt;
            var item = shared.FindBody(id);
            if (amount == PoseSession.OpenBox)
            {
                if (item && shared.Matches(item,epoch) && Free(item,buyer) &&
                    (shared.CurrentHolder(item,now) != 0 || Vector3.Distance(new Vector3(pose.X,pose.Y,pose.Z),item.transform.position) < 2) &&
                    item.TryGetComponent<StoreBox>(out var bought)) Unbox(bought);
                return;
            }
            if (!BuyerAdmitted(buyer)) return;
            if (!item || !shared.Matches(item,epoch) || !item.TryGetComponent<StoreBox>(out var box) ||
                !stock.Contains(box) || (hostMerchants != null && !HostShopLifetime.AllowsCheckout(box.store)) || amount != box.PriceWithDiscount) return;
            var scanner = tills.FirstOrDefault(t => t && t.isActiveAndEnabled && t.store == box.store &&
                t.type == StoreCheckOut.Type.Handheld);
            if (scanner) scanner.StartCoroutine(Checkout(scanner,box,buyer,pose));
        }
    }
}
