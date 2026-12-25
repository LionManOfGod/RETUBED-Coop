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
        // Both players use the game's own Hub inventory by hand in one room.
        // Each takes an item out and puts it back. The host then takes one out
        // for good, and the guest stores that shared item in its own save.
        private readonly bool inventoryTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_INVENTORY") is "1" or "shop" or "travel" or "guns" or "gunsleave" or "real" or "realleave" or "realshop" or "realgive" or "stations" or "share";
        private readonly bool travelTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_INVENTORY") == "travel";
        private readonly bool boxTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_INVENTORY") is "shop" or "realshop";
        private InVentO invento;
        private Interactable inventoryItem;
        private uint inventoryShared;
        private bool inventoryPressed, inventoryAgain;
        private int lendRound;
        private bool lendSeen;
        private Vector3? inventoryHand;
        private Vector3 handHome, trialFeet;

        private static int StoredItems() => OwnSaves.Inventory.DumpQueue.Count + OwnSaves.Inventory.InventoryPages.Sum(p => p.items.Count);

        private void InventoryStep(int step, long now, long wait, string text)
        {
            Debug.Log($"[OwnTrial] {text} stored={StoredItems()}");
            ownStep = step;
            ownAt = now + wait;
        }

        private void NeedStored(int count)
        {
            if (StoredItems() != count) throw new InvalidOperationException($"Inventory step {ownStep} has {StoredItems()} items, expected {count}.");
        }

        private void UpdateInventoryTrial(long now)
        {
            if (now > ownAt + (ownStep is 210 or 214 or 229 ? 150000 : 60000)) // The raid's map loads in one long pause.
                 throw new TimeoutException($"{ownTrial} inventory step {ownStep} stalled. stored={StoredItems()} target={inventoryShared} refused={hubInventory?.Refused} moved={(player.transform.position - trialFeet).magnitude:F2} ready={HubInventory.Grid(invento)?.canPlayerRemoveItems} shared={string.Join(";", shared.States().Select(s => $"{s.Id}/{shared.Catalog[s.Content].name}/{s.Stock.Product}/{s.Owner}/{s.Hand}/{s.Pose.Y:n1}"))}");
            if (now < ownAt) return;
            if (ownStep == 20)
            {
                // Desktop hands do not run and have no live physics body.
                AvatarSource.PrepareDesktopHands(player);
                player.LeftInteractionHand.collider = player.RightInteractionHand.collider = null;
            }
            if (ownStep == 20 && gunLoanTrial) { ownStep = ownTrial == "host" ? 110 : 100; }
            if (ownStep == 20 && realHubTrial) { ownStep = ownTrial == "host" ? 140 : 120; }
            if (ownStep == 20 && realGiveTrial) { ownStep = ownTrial == "host" ? 180 : 160; ownBefore = OwnTotals(); }
            if (ownStep == 20 && shareTrial) { ownStep = ownTrial == "host" ? 220 : 200; }
            if (ownStep == 20 && stationTrial) ownStep = ownTrial == "host" ? 260 : 240;
            if (ownStep >= 240) { UpdateStationTrial(now); return; }
            if (ownStep >= 200) { UpdateShareTrial(now); return; }
            if (ownStep >= 160) { UpdateRealGiveTrial(now); return; }
            if (ownStep >= 120) { UpdateRealHubTrial(now); return; }
            if (ownStep >= 100) { UpdateGunLoanTrial(now); return; }
            if (ownStep == 20 && boxTrial) { ownStep = ownTrial == "host" ? 40 : 60; }
            if (ownStep >= 80) { UpdateTravelTrial(now); return; }
            if (ownStep >= 40) { UpdateBoxTrial(now); return; }
            var hand = player.RightInteractionHand;
            var grid = HubInventory.Grid(invento);
            bool ready = grid && grid.isActiveAndEnabled && grid.canPlayerAddItems && grid.canPlayerRemoveItems;
            switch (ownStep)
            {
                case 20:
                    ApproachInventory();
                    InventoryStep(21, now, 1500, "walked to the inventory");
                    break;
                case 21: // Take an item out with the game's own laser grab.
                    if (!ready || grid.StoredCount == 0)
                    {
                        // A new save files its first item on the page after an unsized one.
                        int page = OwnSaves.Inventory.InventoryPages.FindIndex(p => p.items.Count != 0);
                        if (ready && page >= 0) { invento.SetTargetPage(page); ownAt = now; }
                        if (ownKey++ % 150 == 0) Debug.Log($"[OwnTrial] pages={string.Join(" ", OwnSaves.Inventory.InventoryPages.Select(p => p.gridSize + "x" + p.items.Count))} queue={OwnSaves.Inventory.DumpQueue.Count} dumping={Singleton<InventoryManager>.I.isDumping}");
                        if (ownKey > 2500) throw new TimeoutException("The inventory never showed its item.");
                        if (now > ownAt + 24900) Debug.Log($"[OwnTrial] waiting grid={(bool)grid && grid.isActiveAndEnabled} count={(grid ? grid.StoredCount : -1)} add={(grid ? grid.canPlayerAddItems : false)} head={player.Head.position} body={player.transform.position}");
                        return;
                    }
                    if (!grid.TryHover(grid.transform.position, out var cell)) return;
                    var taken = grid.TryDistantGrab(cell);
                    if (!taken) throw new InvalidOperationException("The inventory did not hand over its item.");
                    hand.doNotDrop.Set(60);
                    hand.DistanceGrab(taken, InteractionHand.GrabInput.Grip);
                    inventoryItem = taken.interactable;
                    ownKey = 0;
                    InventoryStep(22, now, 1500, "took an item out");
                    break;
                case 22:
                    NeedStored(ownBefore[5] - 1);
                    if (!inventoryItem || hand.HoldingInteractable != inventoryItem.Root) throw new InvalidOperationException("The hand lost the item.");
                    if (ownTrial == "host" && inventoryAgain)
                    {
                        hand.doNotDrop.Reset();
                        hand.ForceDrop();
                        var spot = player.Head.position + player.Head.forward * .4f;
                        inventoryItem.Root.transform.position = spot;
                        InventoryStep(26, now, 0, "left an item for the guest");
                        break;
                    }
                    if (lendRound > 0)
                    {
                        // Put it down where the other player can reach it.
                        hand.doNotDrop.Reset();
                        hand.ForceDrop();
                        inventoryItem.Root.transform.position = player.Head.position + player.Head.forward * .4f;
                        ownBefore[5]--;
                        InventoryStep(32, now, 0, "put an item down, round " + lendRound);
                        break;
                    }
                    // Hold it to the grid like a player, then let go.
                    handHome = hand.HoverPosition;
                    inventoryHand = grid.transform.position;
                    InventoryStep(23, now, 1000, "held the item to the grid");
                    break;
                case 23:
                    Debug.Log($"[OwnTrial] hand={hand.HoverPosition} item={inventoryItem.transform.position} grid={grid.transform.position}");
                    hand.doNotDrop.Reset(); // No button is held, so a live hand lets go by itself.
                    if (!hand.isActiveAndEnabled)
                    {
                        // Desktop hands do not run. Repeat what the game does on release.
                        var stored = inventoryItem.throwable.Storable;
                        hand.ForceDrop();
                        inventoryItem.Root.transform.position = grid.transform.position;
                        if (!grid.CanPlayerStore(stored) || !grid.CanStore(stored)) throw new InvalidOperationException("The grid refused its own item.");
                        grid.Store(stored, easeIn: true, ignoreTransform: false, isPlayerInput: true);
                    }
                    InventoryStep(24, now, 1000, "let go");
                    break;
                case 24:
                    inventoryHand = null;
                    NeedStored(ownBefore[5]);
                    if (inventoryItem && inventoryItem.isActiveAndEnabled) throw new InvalidOperationException("The stored item is still in the room.");
                    Debug.Log($"[OwnTrial] PASS {ownTrial} took an item out and put it back by hand.");
                    if (ownTrial == "guest" && inventoryAgain) { lendRound = 1; InventoryStep(21, now, 1500, "will lend an item"); break; }
                    inventoryAgain = true;
                    InventoryStep(ownTrial == "host" ? 21 : 25, now, 1500, "ready");
                    break;
                case 25: // Guest: pick up the host's item. InventoryPose moves the hand.
                    if (inventoryShared == 0)
                    {
                        inventoryShared = shared.States().FirstOrDefault(s => s.Owner == 0 && s.Stock.Product == 0 && shared.Catalog[s.Content].name == "M3TrenchKnife").Id;
                        ownAt = Math.Max(ownAt, now - 1000); // The host may still be busy.
                        if (inventoryShared == 0) { if (++ownKey > 3000) throw new TimeoutException("The host never left an item."); return; }
                    }
                    inventoryPressed = true;
                    if (!shared.States().Any(s => s.Id == inventoryShared && s.Owner == session.LocalId)) return;
                    InventoryStep(27, now, 1500, "holds the shared item");
                    break;
                case 26: // Host: the real item leaves when the guest stores it.
                    if (inventoryItem) { ownAt = Math.Max(ownAt, now - 1000); if (++ownKey > 3000) throw new TimeoutException("The guest never stored the item."); return; }
                    ownBefore[5]--;
                    NeedStored(ownBefore[5]);
                    Debug.Log("[OwnTrial] PASS host item moved to the guest.");
                    InventoryStep(35, now, 0, "waiting for a lent item");
                    break;
                case 32: // Guest: the host has it and everybody sees one item.
                    inventoryShared = hubLoans.SharedId(inventoryItem);
                    if (inventoryShared == 0 || hubLoans.Hidden != (travelTrial ? lendRound : 1) || !shared.States().Any(s => s.Id == inventoryShared && s.Owner == 0)) return;
                    if (inventoryItem.GetComponentsInChildren<Renderer>().Any(r => r.enabled)) throw new InvalidOperationException("The guest sees two items.");
                    Debug.Log($"[OwnTrial] PASS guest item is shared as {inventoryShared}.");
                    if (travelTrial && lendRound == 1) { lendRound = 2; inventoryShared = 0; InventoryStep(21, now, 1000, "left one on the floor"); break; }
                    if (travelTrial) { inventoryPressed = true; InventoryStep(80, now, 0, "reaches for the other"); break; }
                    if (lendRound == 1) { ownKey = 0; InventoryStep(25, now, 1500, "takes it back by hand"); }
                    else InventoryStep(lendRound == 2 ? 33 : 34, now, lendRound == 2 ? 0 : 1500, "leaves it");
                    break;
                case 33: // Guest: the host stores it.
                    if (inventoryItem) return;
                    NeedStored(ownBefore[5]);
                    Debug.Log("[OwnTrial] PASS guest item moved to the host.");
                    inventoryShared = 0;
                    lendRound = 3;
                    InventoryStep(21, now, 1000, "lends another");
                    break;
                case 34: // Guest: nobody took it, so it is theirs again.
                    hubLoans.AskBack(inventoryItem);
                    if (!inventoryItem) throw new InvalidOperationException("The returned item is gone.");
                    if (hubLoans.Hidden != 0) return;
                    if (shared.States().Any(s => s.Id == inventoryShared) || !inventoryItem.GetComponentsInChildren<Renderer>().Any(r => r.enabled)) return;
                    if (!ready) return;
                    grid.Store(inventoryItem.throwable.Storable, easeIn: true, ignoreTransform: false, isPlayerInput: true);
                    ownBefore[5]++;
                    NeedStored(ownBefore[5]);
                    Debug.Log("[OwnTrial] PASS guest got an unused item back.");
                    InventoryStep(29, now, 1000, "finished");
                    break;
                case 35: // Host: leave the first one alone and keep the second.
                    if (hubLoans.Placed < 2) { ownAt = Math.Max(ownAt, now - 1000); if (++ownKey > 6000) throw new TimeoutException("The guest never lent an item."); return; }
                    if (!lendSeen) { lendSeen = true; ownAt = now + 3000; return; } // The guest looks at it first.
                    inventoryItem = hubLoans.LastCopy;
                    if (travelTrial) { InventoryStep(81, now, 0, "waiting for the guest to hold one"); break; }
                    if (!inventoryItem) throw new InvalidOperationException("The lent item is missing.");
                    hand.doNotDrop.Set(60);
                    hand.DistanceGrab(inventoryItem.throwable, InteractionHand.GrabInput.Grip);
                    ownKey = 0;
                    InventoryStep(36, now, 1500, "picked up the guest's item");
                    break;
                case 36:
                    if (hand.HoldingInteractable != inventoryItem.Root) throw new InvalidOperationException("The host lost the guest's item.");
                    if (!ready) return;
                    hand.doNotDrop.Reset();
                    hand.ForceDrop();
                    inventoryItem.Root.transform.position = grid.transform.position;
                    grid.Store(inventoryItem.throwable.Storable, easeIn: true, ignoreTransform: false, isPlayerInput: true);
                    ownBefore[5]++;
                    NeedStored(ownBefore[5]);
                    Debug.Log("[OwnTrial] PASS host kept the guest's item.");
                    InventoryStep(37, now, 0, "waiting for the last one");
                    break;
                case 37:
                    if (hubLoans.Placed < 3 || hubLoans.Copies != 0) { ownAt = Math.Max(ownAt, now - 1000); if (++ownKey > 6000) throw new TimeoutException("The last item was not returned."); return; }
                    NeedStored(ownBefore[5]);
                    InventoryStep(30, now, 0, "waiting for the guest");
                    break;
                case 27:
                    if (!ready) return;
                    // Carry it over at walking speed. A jump would tear it out of the hand.
                    inventoryHand = Vector3.Lerp(handHome, grid.transform.position, (now - ownAt) / 2000f);
                    if (now < ownAt + 2600) return;
                    if (inventoryPressed) Debug.Log($"[OwnTrial] lets go, held={shared.States().Any(s => s.Id == inventoryShared && s.Owner == session.LocalId)}");
                    inventoryPressed = false;
                    if (StoredItems() != ownBefore[5] + 1) return;
                    inventoryHand = null;
                    InventoryStep(28, now, 2500, "stored the shared item");
                    break;
                case 28:
                    if (!ready) return;
                    ownBefore[5]++;
                    NeedStored(ownBefore[5]);
                    if (shared.States().Any(s => s.Id == inventoryShared)) throw new InvalidOperationException("The host still shows the stored item.");
                    if (grid.StoredCount != ownBefore[5] || hubInventory.Refused != 0) throw new InvalidOperationException($"The grid shows {grid.StoredCount} of {ownBefore[5]}.");
                    Debug.Log("[OwnTrial] PASS guest stored a shared item by letting go over the inventory.");
                    if (lendRound == 1)
                    {
                        if (hubLoans.Hidden != 0 || inventoryItem) throw new InvalidOperationException("The hidden original is still here.");
                        Debug.Log("[OwnTrial] PASS guest put an item down and stored it again, one copy.");
                        lendRound = 2;
                    }
                    else StashPanel.Capture(player.Head.position, grid.transform, "inventory.png");
                    InventoryStep(21, now, 500, "checks the item is real");
                    break;
                case 29:
                case 30:
                    if (ownTrial == "host" && session.Tracks.Count != 0) { ownAt = Math.Max(ownAt, now - 1000); return; }
                    var value = OwnTotals();
                    ownBefore[4] = value[4];
                    Debug.Log($"[OwnTrial] PASS {ownTrial} finished with stored={value[5]}");
                    FinishOwnTrial(value);
                    break;
            }
        }

        // The run starts while one lent item lies on the floor and the guest holds
        // the other. The first belongs in the guest's save, the second in the run.
        private void UpdateTravelTrial(long now)
        {
            bool mine = shared.States().Any(s => s.Owner == session.LocalId);
            switch (ownStep)
            {
                case 80: // Guest
                    if (!session.Playing)
                    {
                        if (now > ownAt + 20000 && !mine) throw new TimeoutException("The guest never held the item.");
                        ownAt = Math.Max(ownAt, now - 20000);
                        return;
                    }
                    InventoryStep(82, now, 4000, "arrived in the run");
                    break;
                case 81: // Host
                    if (session.CampaignSeed.HasValue && !session.Playing) return;
                    if (session.Playing) { InventoryStep(83, now, 2000, "arrived in the run"); break; }
                    if (shared.CurrentHolder(inventoryItem, now) == 0) { ownKey = 0; return; }
                    if (++ownKey < 90) return;
                    ownKey = int.MinValue;
                    if (hubLoans.Copies != 2) throw new InvalidOperationException("Both lent items should still be open.");
                    campaign.StartOwnTrial();
                    break;
                case 82:
                    NeedStored(ownBefore[5] + 1);
                    // In a facility the item in the guest's hand is the real one.
                    if (!mine && !(handovers?.Holding > 0 && player.RightInteractionHand.IsHoldingSomething)) return;
                    // The desktop hands have no collider for the drop on the way out.
                    player.LeftInteractionHand.collider = player.RightInteractionHand.collider = null;
                    Debug.Log("[OwnTrial] PASS guest kept the item on the floor and carried the other into the run.");
                    Debug.Log($"[OwnTrial] PASS guest finished with stored={StoredItems()}");
                    FinishAloneTrial();
                    break;
                case 83:
                    NeedStored(ownBefore[5]);
                    if (session.Tracks.Count != 0) { ownAt = Math.Max(ownAt, now - 1000); return; }
                    Debug.Log("[OwnTrial] PASS host stored none of the guest's items.");
                    Debug.Log($"[OwnTrial] PASS host finished with stored={StoredItems()}");
                    FinishAloneTrial();
                    break;
            }
        }

        private void ApproachInventory()
        {
            var volume = AccessTools.Field(typeof(InVentO), "openVolume");
            // Desktop mode has no headset, so the camera sits near the floor.
            float height = player.Head.position.y - player.transform.position.y;
            if (height < 1.4f) { player.Playspace.localPosition += Vector3.up * (1.5f - height); height = player.Head.position.y - player.transform.position.y; }
            foreach (var station in FindObjectsByType<InVentO>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).OrderBy(s => s.transform.position.y).ThenBy(s => s.name))
            {
                var area = (Volume)volume.GetValue(station);
                var center = HubInventory.Grid(station).transform.position;
                Vector3? first = null;
                for (float away = .45f; away < 1.2f; away += .15f)
                    for (int turn = 0; turn < 360; turn += 45)
                    {
                        var out_ = Quaternion.Euler(0, turn, 0) * Vector3.forward * away;
                        if (!Physics.Raycast(center + out_ + Vector3.up * .3f, Vector3.down, out var floor, 3)) continue;
                        if (!area.ContainsPoint(floor.point + Vector3.up * height)) continue;
                        // The guest stands beside the host. Players push each other apart.
                        if (!first.HasValue) first = floor.point;
                        if (guest && (floor.point - first.Value).sqrMagnitude < .6f * .6f) continue;
                        invento = station;
                        trialFeet = floor.point;
                        player.Teleport(floor.point, -out_.normalized);
                        Debug.Log($"[OwnTrial] inventory {station.name} grid={center} feet={floor.point} head height={height}");
                        return;
                    }
            }
            throw new InvalidOperationException("No reachable Hub inventory.");
        }

        // Native storing follows the real hand. Shared grips follow the frame.
        private void MoveTrialHand()
        {
            if (!inventoryTrial || inventoryHand is not { } target || ownStep is not (23 or 24 or 44 or 45 or 72 or 73)) return;
            var hand = ownStep >= 40 ? player.LeftInteractionHand : player.RightInteractionHand;
            hand.transform.position += target - hand.HoverPosition;
        }

        private PoseFrame InventoryPose(PoseFrame frame)
        {
            if (session.Playing)
            {
                // Keep holding it in front, wherever the run began.
                var ahead = player.Head.position + player.Head.forward * .35f - Vector3.up * .3f;
                return new PoseFrame(frame.Sequence, frame.TimeMilliseconds, frame.Head, frame.LeftHand, new TrackedPose(ahead.x, ahead.y, ahead.z, 0, 0, 0, 1));
            }
            if (realGiveTrial) return GivePose(frame);
            if (boxTrial)
            {
                var r = boxRight;
                return !r.IsValid ? frame : new PoseFrame(frame.Sequence, frame.TimeMilliseconds, new TrackedPose(r.X, r.Y + .2f, r.Z, 0, 0, 0, 1), boxLeft.IsValid ? boxLeft : r, r);
            }
            var at = inventoryHand;
            if (at == null)
            {
                var state = shared.States().FirstOrDefault(s => s.Id == inventoryShared);
                if (state.Id == 0) return frame;
                if (state.Owner != session.LocalId) handHome = new Vector3(state.Pose.X, state.Pose.Y, state.Pose.Z);
                at = handHome;
            }
            var p = new TrackedPose(at.Value.x, at.Value.y, at.Value.z, 0, 0, 0, 1);
            return new PoseFrame(frame.Sequence, frame.TimeMilliseconds, new TrackedPose(p.X, p.Y + .25f, p.Z, 0, 0, 0, 1), frame.LeftHand, p);
        }
    }
}