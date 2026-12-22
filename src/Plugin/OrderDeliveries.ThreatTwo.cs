using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Event = Footlong.EventTracker.EventType;
using Object = UnityEngine.Object;
using Take = Footlong.SosigBehaviorTakeItemFromPlayer;

namespace RetubedCoop
{
    internal sealed partial class OrderDeliveries
    {
        private const string SecondOrder = "extref://footlong.base/wo_threatassessment2";
        private const string ShotgunRef = "extref://footlong.base/SosigAmmoCell_Shotgun";
        internal bool ThreatTwo { get; }
        private ItemDef shotgunDef;
        private WorkOrderDefinition.WorkOrderData secondOrder;
        private Interactable shotgunCell, spareCell;
        private uint spareId, shotgunEpoch, spareEpoch;
        private bool firstRetired, repeatRejected, releasedPistol;
        private long repeatAt, paidAt;

        // Guest and host use the same relative scripted poses. Grip selection,
        // assignment, retirement and the NPC's behavior run through the game.
        private Vector3 CellPosition(bool left,bool extend) =>
            target.npc.Sosig.body.HeadLink.transform.position +
                new Vector3(left ? -.19f : .19f,-.2f,extend ? .5f : 1f);

        private PoseFrame ReachTwo(PoseFrame frame)
        {
            if (done || !target || !target.npc.Alive || redrawn == 0 || secondItem == 0)
                return shared.Request(frame,false,false);
            long now = clock.ElapsedMilliseconds;
            bool gripRight = !firstRetired || spareId != 0;
            bool extendLeft = firstRetired && repeatAt != 0 && now-repeatAt >= 2600;
            bool extendRight = !firstRetired ? holdAt != 0 && now-holdAt >= 1600 :
                repeatAt != 0 && now-repeatAt >= 700 && !extendLeft;
            var p = target.npc.Sosig.body.HeadLink.transform.position + Vector3.forward*1.1f;
            var head = new TrackedPose(p.x,p.y,p.z,0,1,0,0);
            TrackedPose Hand(Vector3 v) => new TrackedPose(v.x,v.y,v.z,0,1,0,0);
            var pose = shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,
                Hand(CellPosition(true,extendLeft)),Hand(CellPosition(false,extendRight))),true,gripRight);
            if (firstRetired && !gripRight) releasedPistol = true;
            return pose;
        }

        private void GuestTwo(long now)
        {
            var visible = shared.States().Where(s => s.Id != 0).ToArray();
            uint Find(ItemDef def) => visible.SingleOrDefault(s => shared.Catalog[s.Content] == def).Id;
            bool Held(uint id,Side side) => visible.Any(s => s.Id == id && s.Owner == session.LocalId && s.Hand == side);
            bool Gone(uint id) => shared.Retired(id) && !visible.Any(s => s.Id == id);
            if (secondItem == 0) secondItem = Find(shotgunDef);
            if (redrawn == 0) redrawn = Find(threatCell);
            if (redrawn == 0 || secondItem == 0) return;
            if (!firstRetired)
            {
                if (Held(redrawn,Side.Right) && Held(secondItem,Side.Left) && holdAt == 0) holdAt = now;
                if (!Gone(redrawn)) return;
                if (holdAt == 0 || !Held(secondItem,Side.Left))
                    throw new InvalidOperationException("First take lost the second grip.");
                firstRetired = true;
                Debug.Log($"[Delivery] PASS TA2 retired pistol={redrawn} held shotgun={secondItem}");
                return;
            }
            // A retirement and the new item can arrive in the same pump.
            // Send at least one right-hand release before trying the spare.
            if (!releasedPistol) return;
            if (spareId == 0) spareId = Find(threatCell);
            if (spareId == 0) return;
            if (spareId == redrawn || Gone(spareId)) throw new InvalidOperationException("Spare was consumed.");
            if (repeatAt == 0 && Held(spareId,Side.Right) && Held(secondItem,Side.Left)) repeatAt = now;
            if (!Gone(secondItem)) return;
            if (repeatAt == 0 || !Held(spareId,Side.Right))
                throw new InvalidOperationException("Missing retained control after second take.");
            done = true;
            Debug.Log($"[Delivery] PASS TA2 retired shotgun={secondItem} kept spare={spareId}");
        }

        private void StartTwo(CampaignStorage storage)
        {
            var manager = Singleton<WorkOrderManager>.I;
            var def = ContentLoadManager.GetAssetsOfType<WorkOrderDefinition>()
                .Single(d => d && d.RefId.RefId == SecondOrder);
            if (manager.SaveData.RunningWorkOrdersRefs.Contains(SecondOrder) ||
                manager.SaveData.CompletedWorkOrdersRefs.Contains(SecondOrder) ||
                manager.runningWorkOrders.Any(o => o.woRef.RefId == ThreatRef))
                throw new InvalidOperationException("Expected a fresh TA2 fixture without TA1.");
            prior = storage.DeliveryAccounts();
            var reference = (ExternalReference<WorkOrderDefinition>)def.RefId;
            AccessTools.Method(typeof(WorkOrderManager),"UnlockWorkOrder")
                .Invoke(manager,new object[] { reference,false });
            if (!manager.runningWorkOrders.Any(o => o.woRef.RefId == SecondOrder))
                manager.StartWorkOrder(reference);
            secondOrder = def.workOrderData;
            threatScript = Object.FindObjectsByType<GenericWorkOrderScript>(FindObjectsSortMode.None)
                .Single(s => s.woRef.RefId == SecondOrder);
            VerifyTwo(0);
            Singleton<EventTracker>.I.OnEventTracked.AddListener(ObserveTwo);
        }

        private void VerifyTwo(int expected)
        {
            var manager = Singleton<WorkOrderManager>.I;
            if (expected < 2 && (!threatScript || !threatScript.isRunning || !threatScript.isActiveAndEnabled ||
                !ReferenceEquals(threatScript.workOrderData,secondOrder) ||
                !ReferenceEquals(manager.runningWorkOrders.Single(o => o.woRef.RefId == SecondOrder),secondOrder) ||
                !secondOrder.isUnlocked || !secondOrder.isRunning || secondOrder.isCompleted))
                throw new InvalidOperationException("Missing active native TA2.");
            if (secondOrder.isSequential || secondOrder.isProcGen || secondOrder.objectives.Count != 2)
                throw new InvalidOperationException("Unexpected TA2 definition.");
            for (int i=0;i<2;i++)
            {
                var goal = secondOrder.objectives[i];
                if (goal.objectiveAction != Event.Give || goal.id != i || goal.useProgress || goal.completeProgress != 1 ||
                    goal.assignedNPC != target.npc.Sosig.identity || goal.progress != (i < expected ? 1 : 0) ||
                    goal.isCompleted != (i < expected) ||
                    !GiveFilters(goal.constraints,out var filter,out var npc) || npc.sosigIdentity != goal.assignedNPC ||
                    filter.itemDef != (i == 0 ? threatCell : shotgunDef))
                    throw new InvalidOperationException($"Unexpected TA2 step {i} count={goal.progress} after {expected} events.");
            }
        }

        private void ObserveTwo(Event kind,object source,object[] data)
        {
            if (kind != Event.Give) return;
            bool invalid = threatInvalid;
            threatInvalid = true;
            bool first = credited == 0;
            var actor = OrderCredit.Actor(kind,data);
            long now = clock.ElapsedMilliseconds;
            if (invalid || credited >= 2 || !dispatching || !ReferenceEquals(data,delivery) || !tucked ||
                actor == null || actor.OrderOwner != threatOwner || !session.Tracks.TryGetValue(threatOwner,out var peer) ||
                data == null || data.Length != 2 || !ReferenceEquals(data[0],target.npc.Sosig.identity) ||
                !ReferenceEquals(data[1],first ? threatCell : shotgunDef) ||
                (!first && !repeatRejected) || !LivePair(peer.Latest,now,first) ||
                Extended(peer.Latest) != first || LeftExtended(peer.Latest) == first ||
                RejectOtherDelivery(secondOrder.objectives[credited].constraints,data) ||
                !RejectOtherDelivery(secondOrder.objectives[1-credited].constraints,data))
                throw new InvalidOperationException("Incorrect TA2 giver, receipt, held pair or filter.");
            handoff = now;
            credited++;
            threatInvalid = false;
        }

        private static bool LeftExtended(PoseFrame f)
        {
            float x = f.Head.X-f.LeftHand.X, z = f.Head.Z-f.LeftHand.Z;
            return x*x+z*z >= .33f*.33f;
        }

        private bool LivePair(PoseFrame f,long now,bool first)
        {
            uint right = first ? testId : spareId;
            var body = first ? testItem : spareCell;
            return body && shotgunCell && f.RightGrip.Id == right && f.RightGrip.Epoch == (first ? threatEpoch : spareEpoch) &&
                f.LeftGrip.Id == secondItem && f.LeftGrip.Epoch == shotgunEpoch &&
                shared.DeliveryItem(right,threatOwner,Side.Right,now) == body &&
                shared.DeliveryItem(secondItem,threatOwner,Side.Left,now) == shotgunCell;
        }

        private uint SpawnCell(ItemDef def,bool left,out Interactable item)
        {
            var root = Items.SpawnItem(def,CellPosition(left,false),Quaternion.identity);
            item = root ? root.GetComponent<Interactable>() : null;
            if (!item || !shared.Deploy(item) || shared.LooseId(item) == 0)
                throw new InvalidOperationException("Failed to deploy TA2 cell.");
            return shared.LooseId(item);
        }

        private void Present(Interactable cell,bool left)
        {
            cell.Rigidbody.position += CellPosition(left,false)-cell.transform.position;
            cell.Rigidbody.linearVelocity = Vector3.zero;
        }

        private void AccountsTwo(CampaignStorage storage,bool paid)
        {
            const string tutorial = "extref://footlong.base/wo_001_confirmdigitcount";
            var after = storage.DeliveryAccounts();
            for (int i=0;i<2;i++)
            {
                var a = prior[i];
                var b = after[i];
                int xp = (paid ? 100 : 0) + (!a.Paid(tutorial) && b.Paid(tutorial) ? 25 : 0);
                if (a.Owner != b.Owner || a.Paid(SecondOrder) || b.Paid(SecondOrder) != paid ||
                    a.Experience+xp != b.Experience || a.Balance != b.Balance ||
                    a.Meat != b.Meat || a.Metal != b.Metal || a.Mustard != b.Mustard ||
                    !a.Stash.SequenceEqual(b.Stash))
                    throw new InvalidOperationException($"Unexpected TA2 reward account={i} delta={b.Experience-a.Experience}.");
            }
        }

        internal void VerifyRestoredTwo()
        {
            var manager = Singleton<WorkOrderManager>.I;
            if (!manager || !manager.SaveData.CompletedWorkOrdersRefs.Contains(SecondOrder) ||
                manager.runningWorkOrders.Any(o => o.woRef.RefId == SecondOrder))
                throw new InvalidOperationException("TA2 missing or still running after restore.");
            for (int i=0;i<2;i++)
            {
                string key = SecondOrder + "_" + i;
                if (!manager.SaveData.CompletedObjectives.Contains(key) ||
                    !manager.SaveData.ObjectiveProgress.TryGetValue(key,out int value) || value != 1)
                    throw new InvalidOperationException("TA2 lost an objective on restore.");
            }
            Debug.Log("[Delivery] PASS TA2 restored both completed");
        }

        private void TestTwo(long now,CampaignStorage storage,CampaignOrders orders)
        {
            bool guest = session.HostEndpoint != null;
            if (threatInvalid) throw new InvalidOperationException("Invalid TA2 event.");
            if (began == 0)
            {
                if (!FieldVendos.TrialProfile(guest ? "Guest" : "Host") || session.Playing || session.Sandbox)
                    throw new InvalidOperationException("TA2 requires a disposable campaign Hub pair.");
                began = now;
                threatCell = shared.Catalog.TrialItem(CellRef);
                shotgunDef = shared.Catalog.TrialItem(ShotgunRef);
            }
            if (now-began > 55000)
                throw new TimeoutException($"TA2 timeout guest={guest} credited={credited} pair={testId}/{secondItem} spare={spareId}.");
            if (!target)
            {
                target = Object.FindObjectsByType<SosigNPCConversationRuntime>(FindObjectsSortMode.None)
                    .FirstOrDefault(c => c.npc && c.npc.Alive && c.npc.identity.GetAsset().Name == "Canned Meat");
                if (!target) return;
            }
            if (guest) { GuestTwo(now); return; }
            if (secondOrder == null) StartTwo(storage);
            if (credited == 2)
            {
                if (now-handoff > 12000) throw new TimeoutException("Native TA2 payout did not settle.");
                VerifyTwo(2);
                if (shared.FindBody(testId) || shared.FindBody(secondItem) || !spareCell ||
                    shared.FindBody(spareId) != spareCell)
                    throw new InvalidOperationException("TA2 retired the wrong cells.");
                var manager = Singleton<WorkOrderManager>.I;
                if (shotgunCell || !secondOrder.isCompleted ||
                    manager.runningWorkOrders.Any(o => o.woRef.RefId == SecondOrder) ||
                    !manager.SaveData.CompletedWorkOrdersRefs.Contains(SecondOrder) || storage.RewardsUnsaved) return;
                if (paidAt == 0)
                {
                    AccountsTwo(storage,true);
                    paidAt = now;
                    return;
                }
                if (now-paidAt < 1500) return;
                if (!orders.Save(now,true)) throw new InvalidOperationException("TA2 checkpoint failed.");
                AccountsTwo(storage,true);
                done = true;
                Debug.Log($"[Delivery] PASS TA2 paid pistol={testId} shotgun={secondItem} spare={spareId} xp=100 each");
                return;
            }

            if (!target.npc.Sosig.brain.TryGetBehavior<Take>(out var native) ||
                !ReferenceEquals(native.shouldTakeItem?.Target,threatScript) ||
                native.actionAfterTake != Take.ItemAction.Destroy) return;
            if (testId == 0)
            {
                testId = SpawnCell(threatCell,false,out testItem);
                secondItem = SpawnCell(shotgunDef,true,out shotgunCell);
                return;
            }
            if (credited == 1 && spareId == 0)
            {
                VerifyTwo(1);
                if (shared.FindBody(testId) || !shotgunCell || shared.FindBody(secondItem) != shotgunCell)
                    throw new InvalidOperationException("First TA2 take did not preserve the shotgun.");
                if (testItem || now-handoff < 1200) return;
                if (native.shouldTakeItem(threatCell) || Eligible(threatScript,native,threatCell) ||
                    !native.shouldTakeItem(shotgunDef) || !Eligible(threatScript,native,shotgunDef))
                    throw new InvalidOperationException("Wrong TA2 item eligible after pistol.");
                AccountsTwo(storage,false);
                if (!orders.Save(now,true)) throw new InvalidOperationException("Partial TA2 checkpoint failed.");
                spareId = SpawnCell(threatCell,false,out spareCell);
                if (spareId == testId || spareId == secondItem)
                    throw new InvalidOperationException("Reused a TA2 cell.");
                Debug.Log($"[Delivery] PASS TA2 partial pistol={testId} held shotgun={secondItem} progress=1/0 unpaid");
                return;
            }

            bool first = credited == 0;
            var left = shared.States().Single(s => s.Id == secondItem);
            var right = shared.States().Single(s => s.Id == (first ? testId : spareId));
            if (left.Owner == 0 && first && !tucked) Present(shotgunCell,true);
            if (right.Owner == 0) Present(first ? testItem : spareCell,false);
            if (left.Owner == 0 || right.Owner == 0) return;
            if (left.Owner != right.Owner || left.Owner == session.LocalId ||
                left.Hand != Side.Left || right.Hand != Side.Right ||
                !session.Tracks.TryGetValue(left.Owner,out var peer))
                throw new InvalidOperationException("TA2 cells held in wrong hands.");
            if (first && !tucked)
            {
                threatOwner = left.Owner;
                shotgunEpoch = left.Epoch;
                threatEpoch = right.Epoch;
                if (LivePair(peer.Latest,clock.ElapsedMilliseconds,true) && !Extended(peer.Latest) &&
                    !LeftExtended(peer.Latest)) tucked = true;
                return;
            }
            if (threatOwner != left.Owner || shotgunEpoch != left.Epoch || (first && threatEpoch != right.Epoch))
                throw new InvalidOperationException("TA2 lost ownership continuity.");
            if (first || repeatRejected) return;
            spareEpoch = right.Epoch;
            if (!Extended(peer.Latest) || LeftExtended(peer.Latest) ||
                !LivePair(peer.Latest,clock.ElapsedMilliseconds,false)) return;
            if (native.PriorityTick(0) >= 0) throw new InvalidOperationException("Repeated pistol offer accepted.");
            VerifyTwo(1);
            repeatRejected = true;
            Debug.Log($"[Delivery] PASS TA2 repeat negative spare={spareId} held shotgun={secondItem}");
        }
    }
}
