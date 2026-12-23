using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;
using Take = Footlong.SosigBehaviorTakeItemFromPlayer;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // The guest holds the host's real knife out to an NPC. One that wants something
        // else leaves it in the hand. One that wants a knife takes it, once.
        private readonly bool realGiveTrial = InventoryTrial == "realgive";
        private OrderCreditTrial giveGoal;
        private Take giveTaker;
        private SosigNPCConversationRuntime giveTo;
        private bool giveStarted;

        private bool FindGiveTarget()
        {
            if (!giveTo) giveTo = FindObjectsByType<SosigNPCConversationRuntime>(FindObjectsSortMode.None)
                .FirstOrDefault(c => c.npc && c.npc.Alive && c.npc.identity.GetAsset().Name == "Fore Meat");
            return giveTo;
        }

        private PoseFrame GivePose(PoseFrame frame)
        {
            if (!giveTo) return frame;
            var p = giveTo.npc.Sosig.body.HeadLink.transform.position + Vector3.forward * 1.1f;
            var head = new TrackedPose(p.x, p.y, p.z, 0, 1, 0, 0);
            return new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, head, new TrackedPose(p.x, p.y - .2f, p.z - (ownStep >= 162 ? .6f : .1f), 0, 1, 0, 0));
        }

        private void Wanting(string name)
        {
            giveGoal?.Dispose();
            if (giveTaker) Destroy(giveTaker);
            giveGoal = new OrderCreditTrial();
            giveTaker = ScriptableObject.CreateInstance<Take>();
            giveTaker.brain = giveTo.npc.Sosig.brain;
            giveTaker.shouldTakeItem = giveGoal.Delivery(giveTo.npc.Sosig.identity, Named(name));
        }

        private void UpdateRealGiveTrial(long now)
        {
            trialNow = now;
            var hand = player.RightInteractionHand;
            switch (ownStep)
            {
                case 160: // Guest
                    Still(FindGiveTarget(), "No NPC to give to.");
                    if (!giveTo) return;
                    inventoryShared = 1; // Steers the pose that goes out.
                    InventoryStep(161, now, 1000, "stands before the NPC");
                    break;
                case 161:
                    if (ownKey % 90 == 0) FarGrab.TrialPull(player, "M3TrenchKnife", giveTo.npc.Sosig.body.HeadLink.transform.position);
                    Still(handovers.Sent == 1, "The knife never came.");
                    if (handovers.Sent != 1) return;
                    realItem = handovers.LastItem;
                    realKnife = Seed(realItem);
                    hand.doNotDrop.Set(60);
                    inventoryPressed = true; // The grip stays closed all the time.
                    InventoryStep(162, now, 4000, "holds the knife out");
                    break;
                case 162:
                    if (handovers.Holding != 1 || !realItem || SharedItems.Primary(hand.HoldingInteractable) != realItem)
                        throw new InvalidOperationException("The knife left the hand although nobody wanted it.");
                    hand.doNotDrop.Reset();
                    Debug.Log("[OwnTrial] PASS guest kept the knife nobody asked for.");
                    InventoryStep(163, now, 0, "waits for the NPC");
                    break;
                case 163:
                    bool gone = !realItem && handovers.Holding == 0 && WithSeed(realKnife).Length == 0 && !shared.States().Any(s => shared.Catalog[s.Content].name == "M3TrenchKnife");
                    Still(gone && giveSeen >= 60, "The NPC never took the knife.");
                    // The host's copy has to vanish as well, and stay away.
                    if (!gone) { giveSeen = 0; return; }
                    if (++giveSeen < 60) return;
                    NeedStored(ownBefore[5]);
                    Debug.Log("[OwnTrial] PASS guest gave the real knife to the NPC.");
                    // Then a coin of the host's goes into a cash machine, for the guest's account.
                    inventoryPressed = false;
                    InventoryStep(164, now, 1000, "waits for a coin");
                    break;
                case 164:
                    if (ownKey % 90 == 0) FarGrab.TrialPull(player, "Squoin_1000", giveTo.npc.Sosig.body.HeadLink.transform.position);
                    Still(handovers.Sent == 2, "The coin never came.");
                    if (handovers.Sent != 2) return;
                    realItem = handovers.LastItem;
                    hand.doNotDrop.Set(60);
                    ownBefore = OwnTotals();
                    InventoryStep(165, now, 800, "holds a real coin");
                    break;
                case 165:
                    var slot = bank.TrialSlot() ?? throw new InvalidOperationException("No working cash machine.");
                    hand.doNotDrop.Reset();
                    HarmonyLib.AccessTools.Method(typeof(CoinSlot), "OnTriggerStay").Invoke(slot, new object[] { realItem.GetComponentInChildren<Collider>() });
                    if (handovers.UsedHere != 1 || handovers.Holding != 0) throw new InvalidOperationException("The cash machine did not take the coin.");
                    InventoryStep(166, now, 0, "put the coin in");
                    break;
                case 166:
                    int more = OwnTotals()[0] - ownBefore[0];
                    Still(more == 1000 && ++giveSeen > 180, "The money never arrived.");
                    if (more != 0 && more != 1000) throw new InvalidOperationException("The coin paid " + more);
                    if (more != 1000 || giveSeen <= 180) return;
                    if (shared.States().Any(s => shared.Catalog[s.Content].name == "Squoin_1000")) throw new InvalidOperationException("The coin is still there.");
                    Debug.Log("[OwnTrial] PASS guest paid the host's real coin into their own account.");
                    FinishBoxTrial();
                    break;
                case 180: // Host
                    Still(FindGiveTarget(), "No NPC to give to.");
                    if (!giveTo) return;
                    var place = giveTo.npc.Sosig.body.HeadLink.transform.position + Vector3.forward * 1.5f;
                    var knife = Items.SpawnItem(Named("M3TrenchKnife"), place, Quaternion.identity).GetComponent<Interactable>();
                    realKnife = Seed(knife);
                    knife.Rigidbody.useGravity = false;
                    shared.Register(knife, true);
                    Wanting("Hammer");
                    InventoryStep(181, now, 0, "put a knife down by the NPC");
                    break;
                case 181:
                    if (giveTaker.PriorityTick(0) >= 0) throw new InvalidOperationException("The NPC accepts a knife for a hammer.");
                    Still(handovers.Sent == 1, "The guest never took the knife.");
                    if (handovers.Sent != 1) return;
                    if (giveSeen == 0) giveSeen = (int)now;
                    if (now - giveSeen < 5500) return;
                    if (handovers.TakenBack != 0) throw new InvalidOperationException("The host took a knife that nobody wants.");
                    Wanting("M3TrenchKnife");
                    InventoryStep(182, now, 0, "wants the knife now");
                    break;
                case 182:
                    if (!giveStarted)
                    {
                        bool wants = giveTaker.PriorityTick(0) >= 0;
                        Still(wants, "The NPC never saw the knife.");
                        if (!wants) return;
                        giveStarted = true;
                        giveTaker.OnStart();
                        giveTaker.Tick(0);
                        if (!giveGoal.Delivered) throw new InvalidOperationException("The hand-over did not count.");
                        ownAt = now;
                        return;
                    }
                    giveTaker.Tick(.6f);
                    Still(WithSeed(realKnife).Length == 0, "The knife never vanished.");
                    if (WithSeed(realKnife).Length != 0) return;
                    if (handovers.TakenBack != 1 || handovers.Lent != 0) throw new InvalidOperationException($"asked={handovers.TakenBack} lent={handovers.Lent}");
                    Debug.Log("[OwnTrial] PASS host's NPC took the guest's knife once and counted it.");
                    InventoryStep(183, now, 1500, "waiting for the guest");
                    break;
                case 183:
                    if (WithSeed(realKnife).Length != 0) throw new InvalidOperationException("The knife came back.");
                    if (realMagazine == 0)
                    {
                        var coin = Items.SpawnItem(Named("Squoin_1000"), giveTo.npc.Sosig.body.HeadLink.transform.position + Vector3.forward * 1.5f, Quaternion.identity).GetComponent<Interactable>();
                        realMagazine = Seed(coin);
                        coin.Rigidbody.useGravity = false;
                        shared.Register(coin, true);
                        ownBefore = OwnTotals();
                    }
                    if (session.Tracks.Count != 0) { ownAt = System.Math.Max(ownAt, now - 1000); return; }
                    if (WithSeed(realMagazine).Length != 0 || handovers.Lent != 0 || OwnTotals()[0] != ownBefore[0]) throw new InvalidOperationException($"The host still counts the coin. lent={handovers.Lent}");
                    Debug.Log("[OwnTrial] PASS host gave up the coin once.");
                    giveGoal.Dispose();
                    Destroy(giveTaker);
                    FinishBoxTrial();
                    break;
            }
        }

        private int giveSeen;

        private static ItemDef Named(string name) => ContentLoadManager.GetAssetsOfType<ItemDef>().First(d => d && d.name == name);
    }
}
