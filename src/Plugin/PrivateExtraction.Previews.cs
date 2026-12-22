using System;
using System.Linq;
using Footlong;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class PrivateExtraction
    {
        private static void UnstorePreview(Storable stored)
        {
            if (!stored) return;
            if (stored.IsHarnessed) stored.ClearHarnessed();
            // IStorage keeps a CLR reference after a sent container's native
            // grid is destroyed. Remove would access the dead grid transform.
            if (stored.IsInStorage && stored.inStorage != null &&
                !(stored.inStorage is UnityEngine.Object owner && !owner))
                stored.inStorage.Remove(stored);
        }

        private static void SplitPreview(Throwable child)
        {
            var stack = child.parentMultiGrab;
            var wrapper = stack.compoundBody.storable;
            var indexed = wrapper.IsInStorage ? wrapper :
                stack.children.FirstOrDefault(c => c && c.Storable && c.Storable.IsInStorage)?.Storable;
            var storage = indexed ? indexed.inStorage : null;
            // A held pair dissolves, while larger groups retain their wrapper.
            var rest = stack.children.Count == 2 ?
                (stack.children[0] == child ? stack.children[1] : stack.children[0]).Storable : wrapper;
            UnstorePreview(wrapper);
            if (indexed != wrapper) UnstorePreview(indexed);
            DownedFireGate.WithHandCollider(wrapper.interactable.MainHoldingHand, () => stack.RemoveChild(child));
            if (storage == null || (storage is UnityEngine.Object owner && !owner) || !rest || rest.IsInStorage || rest.interactable.IsBeingHeld) return;
            if (storage is GridStorage grid && grid.DumpStore(rest,false)) return;
            if (storage is Pocket pocket && pocket.CanStore(rest)) pocket.Store(rest,false);
        }

        // A withdrawal can race a recall or travel in the same frame. The
        // compound's current membership is not proof of preview ownership.
        private static Side RemovePreview(Entry entry)
        {
            Side hand = Side.None;
            foreach (var obj in entry.Spawned)
            {
                if (!obj || !obj.TryGetComponent<Interactable>(out var body)) continue;
                if (body.throwable && body.throwable.parentMultiGrab) SplitPreview(body.throwable);
                var group = body.virtualRigidbody ? body.virtualRigidbody.parent : null;
                if (!group || group.root == body.virtualRigidbody)
                {
                    var root = body.Root;
                    var holder = root.MainHoldingHand;
                    if (holder)
                    {
                        var player = Singleton<Player>.I;
                        if (player && body == entry.Primary)
                        {
                            if (holder == player.LeftInteractionHand) hand = Side.Left;
                            if (holder == player.RightInteractionHand) hand = Side.Right;
                        }
                        // Dropping a hand mutates the native holding list.
                        // Release the support grip before its primary.
                        var support = root.SecondaryHoldingHand;
                        if (support && support.HoldingInteractable && support.HoldingInteractable.Root == root)
                            DownedFireGate.Release(support);
                        if (holder.HoldingInteractable && holder.HoldingInteractable.Root == root)
                            DownedFireGate.Release(holder);
                    }
                    if (root != body) UnstorePreview(root.GetComponent<Storable>());
                }
                UnstorePreview(body.GetComponent<Storable>());
            }

            // Separate only connections crossing the preview boundary. An
            // original magazine may now be in a different, personal gun.
            foreach (var obj in entry.Spawned)
            {
                if (!obj) continue;
                if (obj.TryGetComponent<SelfLoadingFirearm>(out var gun))
                {
                    var well = gun.GetMagazineWell(0);
                    if (well && well.CurrentMagazine && !entry.Spawned.Contains(well.CurrentMagazine.gameObject))
                        well.RemoveMagazine(false,false,false);
                }
                if (obj.TryGetComponent<Magazine>(out var mag) && mag.currentMagazineWell &&
                    mag.currentMagazineWell.CurrentMagazine == mag)
                {
                    var rigid = obj.GetComponent<VirtualRigidbody>();
                    var group = rigid ? rigid.parent : null;
                    if (!group || !group.root || !entry.Spawned.Contains(group.root.gameObject))
                        mag.currentMagazineWell.RemoveMagazine(false,false,false);
                }
                foreach (var socket in Sockets(obj))
                    foreach (var part in socket.MountedAttachments.ToArray())
                        if (part && part.Attached && !entry.Spawned.Contains(part.gameObject) &&
                            !part.AttachedMountSlot.IsSemiPermanent)
                            part.Detach(false);
                if (obj.TryGetComponent<Attachment>(out var original) && original.Attached &&
                    !original.AttachedMountSlot.IsSemiPermanent && original.AttachedMount.virtualRigidbody &&
                    !entry.Spawned.Contains(original.AttachedMount.virtualRigidbody.gameObject))
                    original.Detach(false);
            }
            foreach (var obj in entry.Spawned)
            {
                if (!obj) continue;
                obj.SetActive(false);
                Object.Destroy(obj);
            }
            return hand;
        }

        // LeaveScene runs before native SaveHolding/SavePockets. Waiting for
        // the next Update or for deferred Unity destruction is too late.
        private void PurgePreviews()
        {
            foreach (var entry in local)
            {
                if (automaticTrial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GRID_LATE_DRAW") == "1")
                {
                    if (!entry.Item || !entry.Container || !entry.Container.GetStored().Contains(entry.Item))
                        throw new InvalidOperationException("Missing late withdrawal fixture.");
                    entry.Item.inStorage.Remove(entry.Item);
                    if (entry.Item.IsInStorage) throw new InvalidOperationException("Late withdrawal failed.");
                    Debug.Log($"[Tube] PASS drew guest preview item={entry.Id} during departure.");
                }
                RemovePreview(entry);
                if (!automaticTrial) continue;
                if (!entry.Container || entry.Container.GetStored().Count != 0 ||
                    (entry.Item && (entry.Item.IsInStorage || entry.Item.interactable.IsBeingHeld)) ||
                    entry.Spawned.Any(obj => obj && obj.activeSelf) || Extracted != baseline)
                    throw new InvalidOperationException("Private preview survived or changed native extraction.");
                Debug.Log($"[Tube] PASS purged guest preview item={entry.Id} before native travel.");
            }
            local.Clear();
            leaving.Clear();
        }
    }
}
