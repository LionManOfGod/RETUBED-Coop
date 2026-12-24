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
        // In the shared shop it is sold and opened where it stands, never held. In the
        // real one the guest holds it. It has to stay closed until its strip is torn.
        private bool boxPull;
        private TrackedPose boxLeft, boxRight;
        private StoreBox boxBought;
        private Interactable boxTag;
        private uint boxId, boxProduct;
        private int boxPrice;
        private Vector3 boxStart;

        private Vector3 boxStood;
        // What came out of a box that nobody held.
        private ItemState Fallen() => shared.States().FirstOrDefault(s => s.Content == boxProduct && !s.Stock.ForSale && !s.Stock.Sold &&
            Vector3.Distance(new Vector3(s.Pose.X, 0, s.Pose.Z), new Vector3(boxStood.x, 0, boxStood.z)) < 1.5f);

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
                        .OrderBy(b => b.PriceWithDiscount).ThenBy(b => shared.LooseId(b.GetComponent<Interactable>())).FirstOrDefault();
                    if (!boxBought) return;
                    boxPrice = boxBought.PriceWithDiscount;
                    boxStood = boxBought.transform.position;
                    boxProduct = shared.Catalog.TryGetId(boxBought.Contents, out var product) ? product : 0;
                    if (realHub)
                    {
                        right.doNotDrop.Set(60);
                        right.ForceGrab(boxBought.GetComponent<Interactable>());
                    }
                    InventoryStep(42, now, 700, $"{(realHub ? "holds" : "looks at")} a ${boxPrice} box of {boxBought.Contents.name}");
                    break;
                case 42:
                    stores.TrialBuy(stores.TrialTill(boxBought.store), boxBought);
                    InventoryStep(43, now, 2000, "scanned the box");
                    break;
                case 43:
                    if (!boxBought || !boxBought.Purchased) throw new InvalidOperationException("The bought box did not stay in the hand.");
                    if (OwnTotals()[0] != ownBefore[0] - boxPrice) throw new InvalidOperationException($"Paid {ownBefore[0] - OwnTotals()[0]}, expected {boxPrice}.");
                    if (realHub ? right.HoldingInteractable != boxBought.GetComponent<Interactable>().Root : right.IsHoldingSomething) throw new InvalidOperationException("The hand lost the bought box.");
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
                    var held = realHub ? SharedItems.Primary(right.HoldingInteractable) : null;
                    var state = realHub ? shared.States().FirstOrDefault(s => s.Id == shared.LooseId(held)) : Fallen();
                    if (state.Id == 0 || state.Content != boxProduct || shared.FindBody(boxId))
                        throw new InvalidOperationException($"The hand holds {(held ? held.name : "nothing")} after opening, shared={state.Id}.");
                    Debug.Log($"[OwnTrial] PASS host pulled the zipper and {(realHub ? "holds" : "let out")} the shared item.");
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
                        // The host takes the cheapest, the first of several.
                        .OrderByDescending(s => s.Stock.Price).ThenByDescending(s => s.Id).FirstOrDefault();
                    if (box.Id == 0) return;
                    boxId = inventoryShared = box.Id;
                    boxPrice = box.Stock.Price;
                    boxProduct = box.Stock.Product;
                    boxRight = box.Pose;
                    if (realHub)
                    {
                        // From the aisle, further than an arm.
                        var way = stores.TrialTill().transform.position - new Vector3(box.Pose.X, box.Pose.Y, box.Pose.Z);
                        way.y = 0;
                        way = way.normalized * 1.4f;
                        boxRight = new TrackedPose(box.Pose.X + way.x, box.Pose.Y, box.Pose.Z + way.z, 0, 0, 0, 1);
                    }
                    boxLeft = default;
                    inventoryPressed = realHub;
                    boxStood = new Vector3(box.Pose.X, box.Pose.Y, box.Pose.Z);
                    InventoryStep(61, now, 1500, $"reaches for a ${boxPrice} box of {shared.Catalog[boxProduct].name}");
                    break;
                case 61:
                    if (realHub && box.Owner != session.LocalId && ownKey++ % 90 == 0)
                        FarGrab.TrialPull(player, "StoreBox", new Vector3(box.Pose.X, box.Pose.Y, box.Pose.Z));
                    if (box.Owner != (realHub ? session.LocalId : 0)) return;
                    if (realHub) Debug.Log("[OwnTrial] PASS guest pulled an unpaid box off the shelf from a distance.");
                    ownKey = 0;
                    var till = stores.TrialTill();
                    boxLeft = stores.AimAt(till, shared.DisplayedBox(boxId));
                    InventoryStep(62, now, 400, "aims the scanner");
                    break;
                case 62:
                    if (!stores.TrialScan(stores.TrialTill(), boxId, out boxLeft)) return;
                    if (realHub && SharedItems.RealBoxes == 0) throw new InvalidOperationException("The guest never held the real unpaid box.");
                    InventoryStep(realHub ? 70 : 63, now, realHub ? 0 : 1800, "scanned the box");
                    break;
                case 63:
                    if (box.Id == 0 || !box.Stock.Sold) { if (now < ownAt + 3000) return; throw new InvalidOperationException($"The bought box did not stay. id={box.Id} sold={box.Stock.Sold}"); }
                    if (box.Owner != 0) throw new InvalidOperationException("Somebody picked the bought box up.");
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
                case 70: // The paid box comes over for real.
                    Still(handovers.Sent == 1, "The bought box never came.");
                    if (handovers.Sent != 1) return;
                    player.RightInteractionHand.doNotDrop.Set(60);
                    inventoryPressed = false;
                    boxBought = handovers.LastItem.GetComponent<StoreBox>();
                    InventoryStep(71, now, 1500, "holds the real box");
                    break;
                case 71:
                    if (!boxBought || !boxBought.Purchased) throw new InvalidOperationException("The guest does not have the bought box.");
                    if (OwnTotals()[0] != ownBefore[0] - boxPrice) throw new InvalidOperationException($"Paid {ownBefore[0] - OwnTotals()[0]}, expected {boxPrice}.");
                    if (SharedItems.Primary(player.RightInteractionHand.HoldingInteractable) != boxBought.GetComponent<Interactable>()) throw new InvalidOperationException("The guest's hand lost the bought box.");
                    if (!TryBoxTag(boxBought, out _)) throw new InvalidOperationException("The guest's box shows no zipper.");
                    if (handovers.Holding != 0) throw new InvalidOperationException("The guest's own box counts as borrowed.");
                    boxTag = (Interactable)AccessTools.Field(typeof(StoreBox), "tagInteractable").GetValue(boxBought);
                    player.LeftInteractionHand.doNotDrop.Set(60);
                    player.LeftInteractionHand.ForceGrab(boxTag);
                    boxStart = player.LeftInteractionHand.HoverPosition;
                    inventoryHand = boxStart;
                    Debug.Log("[OwnTrial] PASS guest bought a box that stayed closed, with its zipper.");
                    InventoryStep(72, now, 300, "grabbed the zipper");
                    break;
                case 72:
                    inventoryHand = boxStart + Vector3.down * Mathf.Min(1.2f, (now - ownAt) * .0008f);
                    if (boxBought && boxBought.isActiveAndEnabled) return;
                    InventoryStep(73, now, 1500, "tore the box open");
                    break;
                case 73:
                    inventoryHand = null;
                    player.LeftInteractionHand.doNotDrop.Reset();
                    var mine = SharedItems.Primary(player.RightInteractionHand.HoldingInteractable);
                    if (!mine || !shared.Catalog.TryGetId(mine.GetComponent<Footlong.Serialization.SerializableObjectRoot>().ItemDef.GetAsset(), out uint content) || content != boxProduct)
                        throw new InvalidOperationException($"The guest holds {(mine ? mine.name : "nothing")} after opening.");
                    if (OwnTotals()[0] != ownBefore[0] - boxPrice || handovers.UsedHere != 1 || handovers.Holding != 0)
                        throw new InvalidOperationException($"Opening the box changed something else. used={handovers.UsedHere} holding={handovers.Holding}");
                    Debug.Log("[OwnTrial] PASS guest pulled the zipper and holds the item.");
                    FinishBoxTrial();
                    break;
                case 65:
                    var got = Fallen();
                    if (got.Id == 0) { if (now < ownAt + 5000) return; throw new InvalidOperationException("The contents never came out."); }
                    if (got.Owner != 0) throw new InvalidOperationException("The contents went to a hand.");
                    if (session.Guard.Holding || OwnTotals()[0] != ownBefore[0] - boxPrice) throw new InvalidOperationException("Opening the box changed the guest's money.");
                    Debug.Log("[OwnTrial] PASS guest pulled the zipper and let out the item.");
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