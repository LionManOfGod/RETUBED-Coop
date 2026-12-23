using System;
using System.Collections.Generic;
using System.IO;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class SharedStores
    {
        private bool PaySealed(StoreBox box,ulong buyer,int price)
        {
            if (box.ContentsQuantity < 1 || box.ContentsQuantity > 100) return false;
            try { return PersistSale(box,buyer,price); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Debug.LogError($"[Store] Sale cancelled, stock save failed: {error.Message}");
                return false;
            }
        }

        // The host tore a shared box open. Its contents have to be shared too.
        private static bool OpenShared(StoreBox __instance) => active == null || !active.Unbox(__instance);

        private bool Unbox(StoreBox box)
        {
            var item = box ? box.GetComponent<Interactable>() : null;
            if (!item || !box.Purchased || !box.Contents || box.ContentsQuantity < 1 || shared.LooseId(item) == 0) return false;
            var made = new List<GameObject>();
            var throwables = new List<Throwable>();
            bool complete = false;
            try
            {
                box.GetComponent<Rigidbody>().detectCollisions = false;
                var center = box.transform.TransformPoint(-box.Contents.Bounds.center);
                for (int i=0;i<box.ContentsQuantity;i++)
                {
                    var spread = box.ContentsQuantity == 1 ? Vector3.zero : UnityEngine.Random.insideUnitSphere*(box.BoxSize.magnitude*.25f);
                    var obj = Items.SpawnItem(box.Contents,center+spread,box.transform.rotation);
                    if (!obj) return false;
                    made.Add(obj);
                    LoadMagazine(obj,box.Contents);
                    if (!shared.DeliverProduct(obj.GetComponent<Interactable>(),box.Contents)) return false;
                    if (obj.TryGetComponent<Throwable>(out var part)) throwables.Add(part);
                }
                complete = true;
            }
            finally
            {
                if (!complete)
                {
                    foreach (var obj in made)
                        if (obj.TryGetComponent<Interactable>(out var part)) shared.Consume(part);
                        else Object.Destroy(obj);
                    if (box) box.GetComponent<Rigidbody>().detectCollisions = true;
                }
            }
            var hand = item.IsBeingHeld ? item.MainHoldingHand : null;
            var prefab = (GameObject)AccessTools.Field(typeof(StoreBox),"openVFXPrefab").GetValue(box);
            if (prefab)
            {
                var effect = (GameObject)AccessTools.Method(typeof(StoreBox),"InstantiateResizedVFX").Invoke(box,new object[]{prefab});
                if (box.TryGetComponent<SpawnedFromReference>(out var asset)) asset.TransferOwnership(effect);
            }
            shared.Consume(item);
            if (hand && throwables.Count != 0)
            {
                if (throwables.Count > 1 && throwables[0].multiGrabProfile)
                    MultiGrabInstance.Create(throwables[0].multiGrabProfile,throwables,hand,easeIn:false);
                else hand.ForceGrab(throwables[0].interactable);
            }
            Debug.Log($"[Store] Opened a bought box, items={made.Count} host={(bool)hand}");
            return true;
        }

        // Trials: scan a box as if the hand scanner pointed at its barcode.
        internal TrackedPose AimAt(StoreCheckOut till,StoreBox.BoxShape view)
        {
            var volume = (Volume)scanVolume.GetValue(till);
            var code = view.barCodePoints[0];
            var root = view.gameObject.transform;
            var turn = Quaternion.FromToRotation(till.transform.forward,-(code.WorldRotation(root)*Vector3.forward));
            var center = volume.shape == Volume.Shape.Box ? volume.boxBounds.center : volume.shapeCenter;
            var at = code.WorldPosition(root)-turn*(volume.transform.TransformPoint(center)-till.transform.position);
            var q = turn*till.transform.rotation;
            return new TrackedPose(at.x,at.y,at.z,q.x,q.y,q.z,q.w);
        }

        internal IEnumerable<StoreBox> TrialStock => stock;
        internal StoreCheckOut TrialTill(Store shop = null) => Array.Find(tills,t => t && t.isActiveAndEnabled &&
            t.type == StoreCheckOut.Type.Handheld && (!shop || t.store == shop));
        internal void TrialBuy(StoreCheckOut till,StoreBox box) =>
            till.StartCoroutine(Checkout(till,box,session.LocalId,AimAt(till,box.Shape)));
        internal bool TrialScan(StoreCheckOut till,uint id,out TrackedPose pose)
        {
            pose = AimAt(till,shared.DisplayedBox(id));
            return RequestScan(till,pose);
        }
    }
}