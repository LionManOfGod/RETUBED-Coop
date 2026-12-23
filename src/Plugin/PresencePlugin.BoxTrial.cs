using System;
using Math = System.Math;
using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Both players buy from the Hub with the hand scanner in normal Play.
        // The sold box has to stay closed in the hand until its strip is torn.
        private bool boxPull;
        private TrackedPose boxLeft, boxRight;
        private StoreBox boxBought;
        private Interactable boxTag;
        private uint boxId, boxProduct;
        private int boxPrice;
        private Vector3 boxStart;

        private bool TryBoxTag(StoreBox box, out GameObject tag)
        {
            tag = (GameObject)AccessTools.Field(typeof(StoreBox), "tagGroup").GetValue(box);
            return tag.activeInHierarchy;
        }

        private void UpdateBoxTrial(long now)
        {
            if (ownTrial == "host") HostBox(now);
            else GuestBox(now);
        }

        private void HostBox(long now)
        {
            var right = player.RightInteractionHand;
            var left = player.LeftInteractionHand;
            switch (ownStep)
            {
                case 40:
                    storage.OwnSaveFunds(2000);
                    InventoryStep(41, now, 1500, "funded both players");
                    break;
                case 41:
                    ownBefore = OwnTotals();
                    boxBought = stores.TrialStock.Where(b => b && b.isActiveAndEnabled && b.ContentsQuantity == 1 && b.PriceWithDiscount > 0 &&
                        b.PriceWithDiscount <= ownBefore[0] && stores.TrialTill(b.store) && shared.CurrentHolder(b.GetComponent<Interactable>(), now) == 0)
                        .OrderBy(b => b.PriceWithDiscount).FirstOrDefault();
                    if (!boxBought) return;
                    boxPrice = boxBought.PriceWithDiscount;
                    boxProduct = shared.Catalog.TryGetId(boxBought.Contents, out var product) ? product : 0;
                    right.doNotDrop.Set(60);
                    right.ForceGrab(boxBought.GetComponent<Interactable>());
                    InventoryStep(42, now, 700, $"holds a ${boxPrice} box of {boxBought.Contents.name}");
                    break;
                case 42:
                    stores.TrialBuy(stores.TrialTill(boxBought.store), boxBought);
                    InventoryStep(43, now, 2000, "scanned the box");
                    break;
                case 43:
                    if (!boxBought || !boxBought.Purchased) throw new InvalidOperationException("The bought box did not stay in the hand.");
                    if (OwnTotals()[0] != ownBefore[0] - boxPrice) throw new InvalidOperationException($"Paid {ownBefore[0] - OwnTotals()[0]}, expected {boxPrice}.");
                    if (right.HoldingInteractable != boxBought.GetComponent<Interactable>().Root) throw new InvalidOperationException("The hand lost the bought box.");
                    if (!TryBoxTag(boxBought, out var tag)) throw new InvalidOperationException("The bought box shows no zipper.");
                    StashPanel.Capture(boxBought.transform.position + new Vector3(.25f, .3f, .5f), boxBought.transform, "box-host.png");
                    boxId = shared.LooseId(boxBought.GetComponent<Interactable>());
                    boxTag = (Interactable)AccessTools.Field(typeof(StoreBox), "tagInteractable").GetValue(boxBought);
                    left.doNotDrop.Set(60);
                    left.ForceGrab(boxTag);
                    boxStart = left.HoverPosition;
                    inventoryHand = boxStart;
                    Debug.Log("[OwnTrial] PASS host bought a box that stayed closed, with its zipper.");
                    Debug.Log($"[OwnTrial] sealed box storable={(bool)boxBought.GetComponent<Storable>()}");
                    InventoryStep(44, now, 300, "grabbed the zipper");
                    break;
                case 44:
                    inventoryHand = boxStart + Vector3.down * Mathf.Min(1.2f, (now - ownAt) * .0008f);
                    if (boxBought && boxBought.isActiveAndEnabled) return;
                    InventoryStep(45, now, 1000, "tore the box open");
                    break;
                case 45:
                    inventoryHand = null;
                    left.doNotDrop.Reset();
                    var held = SharedItems.Primary(right.HoldingInteractable);
                    var state = shared.States().FirstOrDefault(s => s.Id == shared.LooseId(held));
                    if (state.Id == 0 || state.Content != boxProduct || shared.FindBody(boxId))
                        throw new InvalidOperationException($"The hand holds {(held ? held.name : "nothing")} after opening, shared={state.Id}.");
                    Debug.Log("[OwnTrial] PASS host pulled the zipper and holds the shared item.");
                    InventoryStep(46, now, 0, "waiting for the guest");
                    break;
                case 46:
                    if (session.Tracks.Count != 0) { ownAt = Math.Max(ownAt, now - 1000); return; }
                    FinishBoxTrial();
                    break;
            }
        }

        private void GuestBox(long now)
        {
            var box = shared.States().FirstOrDefault(s => s.Id == boxId);
            switch (ownStep)
            {
                case 60:
                    if (OwnTotals()[0] < 2000) { ownAt = Math.Max(ownAt, now - 1000); return; }
                    ownBefore = OwnTotals();
                    box = shared.States().Where(s => s.Stock.ForSale && s.Owner == 0 && s.Stock.Quantity == 1 && s.Stock.Price > 0 && s.Stock.Price <= ownBefore[0])
                        .OrderByDescending(s => s.Stock.Price).FirstOrDefault();
                    if (box.Id == 0) return;
                    boxId = inventoryShared = box.Id;
                    boxPrice = box.Stock.Price;
                    boxProduct = box.Stock.Product;
                    boxRight = box.Pose;
                    boxLeft = default;
                    inventoryPressed = true;
                    InventoryStep(61, now, 1500, $"reaches for a ${boxPrice} box of {shared.Catalog[boxProduct].name}");
                    break;
                case 61:
                    if (box.Owner != session.LocalId) return;
                    var till = stores.TrialTill();
                    boxLeft = stores.AimAt(till, shared.DisplayedBox(boxId));
                    InventoryStep(62, now, 400, "aims the scanner");
                    break;
                case 62:
                    if (!stores.TrialScan(stores.TrialTill(), boxId, out boxLeft)) return;
                    InventoryStep(63, now, 1800, "scanned the box");
                    break;
                case 63:
                    if (box.Id == 0 || !box.Stock.Sold) { if (now < ownAt + 3000) return; throw new InvalidOperationException($"The bought box did not stay. id={box.Id} sold={box.Stock.Sold}"); }
                    if (box.Owner != session.LocalId) throw new InvalidOperationException("The guest's hand lost the bought box.");
                    if (OwnTotals()[0] != ownBefore[0] - boxPrice) throw new InvalidOperationException($"Paid {ownBefore[0] - OwnTotals()[0]}, expected {boxPrice}.");
                    if (shared.ZipperTag(boxId) is not { } tag) throw new InvalidOperationException("The guest's box shows no zipper.");
                    var view = shared.DisplayedBox(boxId).gameObject.transform;
                    StashPanel.Capture(tag + (tag - view.position).normalized * .45f + Vector3.up * .1f, view, "box-guest.png");
                    boxStart = tag;
                    boxLeft = new TrackedPose(tag.x, tag.y, tag.z, 0, 0, 0, 1);
                    Debug.Log("[OwnTrial] PASS guest bought a box that stayed closed, with its zipper.");
                    InventoryStep(64, now, 300, "reaches for the zipper");
                    break;
                case 64:
                    boxPull = true;
                    float down = Mathf.Min(1.2f, (now - ownAt) * .0008f);
                    boxLeft = new TrackedPose(boxStart.x, boxStart.y - down, boxStart.z, 0, 0, 0, 1);
                    if (box.Id != 0) return;
                    InventoryStep(65, now, 1000, "tore the box open");
                    break;
                case 65:
                    // The grip stayed closed the whole time.
                    var got = shared.States().FirstOrDefault(s => s.Owner == session.LocalId && s.Content == boxProduct);
                    if (got.Id == 0) return;
                    if (got.Hand != Side.Right) throw new InvalidOperationException("The contents went to the wrong hand.");
                    if (session.Guard.Holding || OwnTotals()[0] != ownBefore[0] - boxPrice) throw new InvalidOperationException("Opening the box changed the guest's money.");
                    Debug.Log("[OwnTrial] PASS guest pulled the zipper and holds the item.");
                    FinishBoxTrial();
                    break;
            }
        }

        private void FinishBoxTrial()
        {
            // Quitting with a full hand trips a native error in the game itself.
            player.RightInteractionHand.doNotDrop.Reset();
            player.RightInteractionHand.ForceDrop();
            var value = OwnTotals();
            Debug.Log($"[OwnTrial] PASS {ownTrial} finished with stored={value[5]}");
            ownBefore = value;
            FinishOwnTrial(value);
        }
    }
}