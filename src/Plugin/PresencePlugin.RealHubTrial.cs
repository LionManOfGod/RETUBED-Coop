using System;
using System.Linq;
using Footlong;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // The guest pulls the host's loaded pistol over, takes the magazine out and
        // gives both back, then stores the pistol. A knife goes into the run in the
        // guest's hand. Or the guest quits holding it, and it is the host's again.
        private static readonly string InventoryTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_INVENTORY") ?? "";
        private readonly bool realHubTrial = InventoryTrial is "real" or "realleave", realLeaveTrial = InventoryTrial == "realleave";
        // The older trials move the host's copies by gesture.
        private readonly bool realHub = InventoryTrial is not ("1" or "shop" or "travel");
        private Interactable realItem, realPart;
        private int realGun, realMagazine, realKnife, realPocketed;
        private long trialNow;
        private readonly System.Collections.Generic.List<Interactable> lying = new System.Collections.Generic.List<Interactable>();

        private bool HoldHub(long now)
        {
            bool real = handovers?.HoldTravel(now) == true;
            return hubLoans?.HoldTravel(now) == true || real;
        }

        private void Still(bool done, string what)
        {
            if (done) { ownKey = 0; return; }
            ownAt = System.Math.Max(ownAt, trialNow - 1000);
            if (++ownKey > 6000) throw new TimeoutException(what);
        }

        // The desktop camera can sink to the floor, where the host rightly says no.
        private void Again(string name, bool done)
        {
            if (done || ownKey % 150 != 149) return;
            if (!session.Playing) ApproachInventory();
            FarGrab.TrialPull(player, name);
        }

        private static void WakeHands(Player __instance)
        {
            AvatarSource.PrepareDesktopHands(__instance);
            __instance.LeftInteractionHand.collider = __instance.RightInteractionHand.collider = null;
            __instance.RightInteractionHand.doNotDrop.Set(120);
        }

        private void LetGoRight()
        {
            var hand = player.RightInteractionHand;
            hand.doNotDrop.Reset();
            // Without a headset this hand has no body to put back.
            var solid = hand.collider;
            try { hand.collider = null; hand.ForceDrop(); }
            finally { hand.collider = solid; }
        }

        private static Interactable[] WithSeed(int seed) => FindObjectsByType<SerializableObjectRoot>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(r => r.InstanceSeed == seed).Select(r => r.GetComponent<Interactable>()).ToArray();

        private static bool InRoom(Interactable item) => item && item.gameObject.activeInHierarchy && item.GetComponentsInChildren<Renderer>().Any(r => r.enabled) &&
            item.GetComponentsInChildren<Collider>().Any(c => c.enabled) && !item.GetComponent<DoNotAutoStore>();

        private void UpdateRealHubTrial(long now)
        {
            trialNow = now;
            var hand = player.RightInteractionHand;
            switch (ownStep)
            {
                case 120: // Guest
                    if (!RoomUpgrades.Trial(now)) return;
                    // Without a headset the new level restores into hands that never woke up.
                    new HarmonyLib.Harmony("lionmanofgod.coop.trial").Patch(HarmonyLib.AccessTools.Method(typeof(Player), "RestoreHolding"),
                        prefix: new HarmonyLib.HarmonyMethod(typeof(PresencePlugin), nameof(WakeHands)));
                    ApproachInventory();
                    InventoryStep(121, now, 2000, "walked to the inventory");
                    break;
                case 121:
                    bool pulled = FarGrab.TrialPull(player, "M1911A1");
                    Still(pulled, "The host's pistol never appeared.");
                    if (pulled) InventoryStep(122, now, 0, "pulls the pistol");
                    break;
                case 122:
                    Again("M1911A1", handovers.Sent == 1);
                    Still(handovers.Sent == 1, "The pistol never came.");
                    if (handovers.Sent != 1) return;
                    realItem = handovers.LastItem;
                    hand.doNotDrop.Set(60);
                    InventoryStep(123, now, 1200, "received the pistol");
                    break;
                case 123:
                    var well = realItem.GetComponent<FirearmBase>().GetMagazineWell(0);
                    if (SharedItems.Primary(hand.HoldingInteractable) != realItem || !well.CurrentMagazine || well.CurrentMagazine.RoundCount() != 3)
                        throw new InvalidOperationException("The guest does not hold a loaded pistol.");
                    realGun = Seed(realItem);
                    realPart = well.CurrentMagazine.GetComponent<Interactable>();
                    if (!well.RemoveMagazine()) throw new InvalidOperationException("The magazine is stuck.");
                    InventoryStep(124, now, 0, "dropped the magazine");
                    break;
                case 124:
                    Still(handovers.Returned == 1, "The magazine never went back.");
                    if (handovers.Returned != 1) return;
                    LetGoRight();
                    InventoryStep(125, now, 0, "let go of the pistol");
                    break;
                case 125:
                    Still(handovers.Returned == 2, "The pistol never went back.");
                    if (handovers.Returned != 2) return;
                    if (handovers.Holding != 0) throw new InvalidOperationException("The guest still owes something.");
                    InventoryStep(126, now, 3000, "gave both back");
                    break;
                case 126:
                    if (realItem) throw new InvalidOperationException("The guest kept a copy.");
                    pulled = FarGrab.TrialPull(player, "M1911A1");
                    Still(pulled, "The pistol did not come back into the room.");
                    if (pulled) InventoryStep(127, now, 0, "pulls it again");
                    break;
                case 127:
                    Again("M1911A1", handovers.Sent == 2);
                    Still(handovers.Sent == 2, "The pistol never came again.");
                    if (handovers.Sent != 2) return;
                    realItem = handovers.LastItem;
                    hand.doNotDrop.Set(60);
                    InventoryStep(128, now, 1200, "received it again");
                    break;
                case 128:
                    var grid = HubInventory.Grid(invento);
                    bool ready = grid && grid.isActiveAndEnabled && grid.canPlayerAddItems;
                    Still(ready, "The inventory never opened.");
                    if (!ready) return;
                    if (Seed(realItem) != realGun || realItem.GetComponent<FirearmBase>().GetMagazineWell(0).CurrentMagazine) throw new InvalidOperationException("The pistol changed on the way.");
                    LetGoRight();
                    var spot = grid.transform.position;
                    realItem.Root.transform.position = spot;
                    if (!grid.CanStore(realItem.throwable.Storable, true)) throw new InvalidOperationException("The grid refused the pistol.");
                    grid.Store(realItem.throwable.Storable, easeIn: true, ignoreTransform: true, isPlayerInput: true);
                    ownBefore[5]++;
                    InventoryStep(129, now, 2500, "stored the pistol");
                    break;
                case 129:
                    NeedStored(ownBefore[5]);
                    if (handovers.Kept != 1 || handovers.Holding != 0) throw new InvalidOperationException($"kept={handovers.Kept} owed={handovers.Holding}");
                    Debug.Log("[OwnTrial] PASS guest used the real pistol, gave it back in parts and then kept it.");
                    InventoryStep(130, now, 0, "wants the knife");
                    break;
                case 130:
                    pulled = FarGrab.TrialPull(player, "M3TrenchKnife");
                    Still(pulled, "The knife never appeared.");
                    if (pulled) InventoryStep(131, now, 0, "pulls the knife");
                    break;
                case 131:
                    Again("M3TrenchKnife", handovers.Sent == 3);
                    Still(handovers.Sent == 3, "The knife never came.");
                    if (handovers.Sent != 3) return;
                    realItem = handovers.LastItem;
                    realKnife = Seed(realItem);
                    hand.doNotDrop.Set(120);
                    // Something of the guest's own goes along in a pocket.
                    var own = LoanMagazine(player.Head.position + Vector3.up, 2);
                    realPocketed = Seed(own);
                    var pocket = player.pockets.AllPockets().First(p => p && p.isActiveAndEnabled && !p.Occupied && p.CanStore(own.throwable.Storable, true));
                    pocket.Store(own.throwable.Storable, true, true);
                    InventoryStep(realLeaveTrial ? 134 : 132, now, realLeaveTrial ? 3000 : 0, "holds the knife");
                    break;
                case 132:
                    Still(session.Playing, "The run never started.");
                    if (!session.Playing) { ownAt = System.Math.Max(ownAt, now - 20000); return; }
                    InventoryStep(133, now, 4000, "arrived in the run");
                    break;
                case 133:
                    NeedStored(ownBefore[5]);
                    if (WithSeed(realKnife).Length != 1) throw new InvalidOperationException($"The guest has {WithSeed(realKnife).Length} knives.");
                    if (WithSeed(realPocketed) is not { Length: 1 } kept || !kept[0].throwable.Storable.IsInStorage) throw new InvalidOperationException($"The guest has {WithSeed(realPocketed).Length} of 1 pocketed magazines.");
                    Debug.Log("[OwnTrial] PASS guest carried the host's knife into the run.");
                    Debug.Log($"[OwnTrial] PASS guest finished with stored={StoredItems()}");
                    player.LeftInteractionHand.collider = player.RightInteractionHand.collider = null;
                    FinishAloneTrial();
                    break;
                case 134:
                    hand.doNotDrop.Reset();
                    Debug.Log($"[OwnTrial] PASS guest finished with stored={StoredItems()}");
                    FinishAloneTrial();
                    if (realItem && realItem.gameObject.activeInHierarchy) throw new InvalidOperationException("The guest left with the host's knife.");
                    Debug.Log("[OwnTrial] PASS guest left the host's knife behind.");
                    break;

                case 140: // Host
                    Config.SaveOnConfigSet = false;
                    if (!RoomUpgrades.Trial(now) || !OptionsPage.Trial(now)) return;
                    ApproachInventory();
                    // Away from the inventory, which stores what drifts into it.
                    var at = player.transform.position - player.transform.forward * .8f + Vector3.up * 1.3f;
                    var gun = LoanItem("M1911A1", at);
                    realPart = LoanMagazine(at + Vector3.up, 3);
                    if (!gun.GetComponent<FirearmBase>().GetMagazineWell(0).TryInsertMagazine(realPart.GetComponent<Magazine>(), 1f, true)) throw new InvalidOperationException("The trial magazine did not seat.");
                    realGun = Seed(gun);
                    realMagazine = realPart.GetComponent<SerializableObjectRoot>().InstanceSeed;
                    var knife = LoanItem("M3TrenchKnife", at + player.Head.right * .4f);
                    realKnife = Seed(knife);
                    foreach (var item in new[] { gun, knife }) { item.Rigidbody.useGravity = false; shared.Register(item, true); }
                    foreach (var name in new[] { "SosigHeadwear_HardHat", "SosigBackpack_HEDCSling", "SosigHeadwear_LightEyepro" })
                        lying.Add(Items.SpawnItem(GunTrial.Named(name), at - player.transform.forward * (1 + .4f * lying.Count), Quaternion.identity).GetComponent<Interactable>());
                    InventoryStep(141, now, 0, "put a pistol and a knife down");
                    break;
                case 141:
                    if (handovers.Sent == 1 && handovers.Lent == 1 && !lendSeen && handovers.Returned == 0)
                    {
                        lendSeen = true;
                        if (WithSeed(realGun) is not { Length: 1 } hidden || !hidden[0].gameObject.activeInHierarchy || InRoom(hidden[0])) throw new InvalidOperationException("The host's own pistol should be here but hidden.");
                    }
                    Still(handovers.Returned == 2, "The guest never gave both parts back.");
                    if (handovers.Returned != 2) return;
                    if (!lendSeen) throw new InvalidOperationException("Never saw the pistol with the guest.");
                    InventoryStep(142, now, 500, "has both parts");
                    break;
                case 142:
                    if (handovers.Lent != 0 || WithSeed(realGun) is not { Length: 1 } guns || !InRoom(guns[0]) || guns[0].IsCompoundBody ||
                        guns[0].GetComponent<FirearmBase>().GetMagazineWell(0).CurrentMagazine || WithSeed(realMagazine) is not { Length: 1 } loose || !InRoom(loose[0]) || loose[0].GetComponent<Magazine>().RoundCount() != 3)
                        throw new InvalidOperationException($"The host has {WithSeed(realGun).Length} pistols and {WithSeed(realMagazine).Length} magazines, lent={handovers.Lent}.");
                    guns[0].Rigidbody.useGravity = false;
                    Debug.Log("[OwnTrial] PASS host has one pistol and one magazine again.");
                    InventoryStep(143, now, 0, "waiting for the guest to keep it");
                    break;
                case 143:
                    Still(handovers.Kept == 1, "The guest never kept the pistol.");
                    if (handovers.Kept != 1) return;
                    InventoryStep(144, now, 500, "gave the pistol away");
                    break;
                case 144:
                    if (WithSeed(realGun).Length != 0) throw new InvalidOperationException("The host still has the pistol.");
                    NeedStored(ownBefore[5]);
                    Still(handovers.Sent == 3 && handovers.Lent == 1, "The guest never held the knife.");
                    if (handovers.Sent != 3) return;
                    InventoryStep(realLeaveTrial ? 147 : 145, now, 1500, "sees the guest hold the knife");
                    break;
                case 145:
                    // From where somebody kneels beside them.
                    foreach (var thing in lying)
                    {
                        var eye = thing.transform.position + new Vector3(.2f, .85f, .2f);
                        bool seen = SharedItems.TrialSeen(new TrackedPose(eye.x, eye.y, eye.z, 0, 0, 0, 1), thing, out bool origin);
                        Debug.Log($"[Lying] {thing.name} at={thing.transform.position} middle={HeldSolid.Middle(thing.transform)} origin={origin} seen={seen}");
                        if (!seen) throw new InvalidOperationException($"{thing.name} lies there and nobody can see it.");
                    }
                    Debug.Log("[OwnTrial] PASS everything on the floor can be seen from above.");
                    foreach (var thing in lying) Destroy(thing.gameObject);
                    // An empty slot has only the first shop, whose seller the game does not count. This is what the others' death calls.
                    var shop = FindObjectsByType<Store>(FindObjectsInactive.Include, FindObjectsSortMode.None).First(x => x.storeDef.RefId.EndsWith("StoreHub_1_PocketMeat"));
                    HarmonyLib.AccessTools.Method(typeof(Store), "MerchantDied").Invoke(shop, null);
                    InventoryStep(149, now, 4000, "lost a shopkeeper");
                    break;
                case 149:
                    if (!HubShopRuntime.Faulted || !shopsShut || session.Tracks.Count == 0) throw new InvalidOperationException($"fault={HubShopRuntime.Faulted} shut={shopsShut} guests={session.Tracks.Count}");
                    Debug.Log("[OwnTrial] PASS the room outlived a shopkeeper.");
                    campaign.StartOwnTrial();
                    InventoryStep(146, now, 0, "starts the run");
                    break;
                case 146:
                    Still(session.Playing, "The run never started.");
                    if (!session.Playing) { ownAt = System.Math.Max(ownAt, now - 20000); return; }
                    NeedStored(ownBefore[5] + 1);
                    if (WithSeed(realKnife).Length != 0) throw new InvalidOperationException("The host has the knife too.");
                    Debug.Log("[OwnTrial] PASS host kept the magazine and let the knife go.");
                    InventoryStep(148, now, 2000, "waiting for the guest to finish");
                    break;
                case 147:
                    Still(session.Tracks.Count == 0 && handovers.Lent == 0, "The guest never left.");
                    if (session.Tracks.Count != 0 || handovers.Lent != 0) return;
                    if (WithSeed(realKnife) is not { Length: 1 } knives || !InRoom(knives[0])) throw new InvalidOperationException("The host's knife did not come back.");
                    Debug.Log("[OwnTrial] PASS host has its knife back after the guest left.");
                    InventoryStep(148, now, 0, "done");
                    break;
                case 148:
                    if (session.Tracks.Count != 0) { ownAt = System.Math.Max(ownAt, now - 1000); return; }
                    Debug.Log($"[OwnTrial] PASS host finished with stored={StoredItems()}");
                    FinishAloneTrial();
                    break;
            }
        }
    }
}
