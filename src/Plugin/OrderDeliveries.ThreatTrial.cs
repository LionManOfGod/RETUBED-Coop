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
        private const string ThreatRef = "extref://footlong.base/wo_threatassessment1";
        private const string CellRef = "extref://footlong.base/SosigAmmoCell_Pistol";
        internal bool ThreatTrial { get; }
        internal bool ThreatDone => ThreatTrial && done && !threatInvalid;
        private GenericWorkOrderScript threatScript;
        private ItemDef threatCell;
        private ulong threatOwner;
        private uint threatEpoch;
        private bool threatInvalid;
        private readonly bool threatRead;

        // Fresh disposable profiles have not unlocked this NPC. Activate only the
        // scene object, before native order restoration tries to attach a behavior.
        internal static bool PrepareThreatHub(bool guest)
        {
            if (!FieldVendos.TrialProfile(guest ? "Guest" : "Host"))
                throw new InvalidOperationException("Expected a disposable threat profile.");
            var hub = Object.FindFirstObjectByType<HubManager>();
            if (!hub || !hub.cannedMeat) return false;
            if (!hub.cannedMeat.activeSelf)
            {
                hub.cannedMeat.SetActive(true);
                return false;
            }
            var npc = hub.cannedMeat.GetComponentInChildren<SosigNPCSpawner>(true);
            return npc && npc.Alive && SosigNPCSpawner.All.Contains(npc);
        }

        private void StartThreat(CampaignStorage storage)
        {
            var manager = Singleton<WorkOrderManager>.I;
            var def = ContentLoadManager.GetAssetsOfType<WorkOrderDefinition>()
                .Single(d => d && d.RefId.RefId == ThreatRef);
            if (manager.SaveData.RunningWorkOrdersRefs.Contains(ThreatRef) ||
                manager.SaveData.CompletedWorkOrdersRefs.Contains(ThreatRef))
                throw new InvalidOperationException("Expected a fresh Threat Assessment 1.");
            prior = storage.DeliveryAccounts();
            // Skip the certification prerequisite in this disposable Hub only.
            var reference = (ExternalReference<WorkOrderDefinition>)def.RefId;
            AccessTools.Method(typeof(WorkOrderManager),"UnlockWorkOrder")
                .Invoke(manager,new object[] { reference,false });
            if (!manager.runningWorkOrders.Any(o => o.woRef.RefId == ThreatRef))
                manager.StartWorkOrder(reference);
            threatScript = Object.FindObjectsByType<GenericWorkOrderScript>(FindObjectsSortMode.None)
                .Single(s => s.woRef.RefId == ThreatRef);
            VerifyThreat(0);
            Singleton<EventTracker>.I.OnEventTracked.AddListener(ObserveThreat);
        }

        private void VerifyThreat(int expected)
        {
            var manager = Singleton<WorkOrderManager>.I;
            var order = manager.runningWorkOrders.Single(o => o.woRef.RefId == ThreatRef);
            if (!threatScript || !threatScript.isRunning || !threatScript.isActiveAndEnabled ||
                !ReferenceEquals(threatScript.workOrderData,order) ||
                !ReferenceEquals(order.woRef.GetAsset().workOrderData,order) ||
                !order.isUnlocked || !order.isRunning || order.isCompleted || order.isSequential ||
                order.isProcGen || order.objectives.Count != 2)
                throw new InvalidOperationException("Expected canonical active Threat Assessment 1.");
            var kill = order.objectives[0];
            var give = order.objectives[1];
            if (kill.id != 0 || kill.objectiveAction != Event.Kill || kill.progress != 0 ||
                kill.isCompleted || !kill.useProgress || kill.completeProgress != 3 ||
                give.id != 1 || give.objectiveAction != Event.Give || give.progress != expected ||
                give.isCompleted || !give.useProgress || give.completeProgress != 3 ||
                give.isUnlocked || give.hiddenUntilAvailable || give.prerequisiteObjectiveID?.Count > 0 ||
                (target && give.assignedNPC != target.npc.Sosig.identity))
                throw new InvalidOperationException($"Unexpected Threat Assessment kills={kill.progress} give={give.progress}.");
        }

        private void ObserveThreat(Event kind,object source,object[] data)
        {
            if (kind != Event.Give) return;
            // A native listener exception can be caught by the caller. Never
            // turn an invalid, nested or repeated dispatch into a passing run.
            if (threatInvalid || credited != 0)
            {
                threatInvalid = true;
                throw new InvalidOperationException("Duplicate or invalid threat event.");
            }
            threatInvalid = true;
            var now = clock.ElapsedMilliseconds;
            var actor = OrderCredit.Actor(kind,data);
            if (!dispatching || !tucked || !rejected || actor == null || threatOwner == 0 ||
                actor.OrderOwner != threatOwner || !testItem ||
                shared.DeliveryItem(testId,threatOwner,Side.Right,now) != testItem ||
                data == null || data.Length != 2 || !ReferenceEquals(data[0],target.npc.Sosig.identity) ||
                !ReferenceEquals(data[1],threatCell) ||
                !session.Tracks.TryGetValue(threatOwner,out var track) || track.Latest.RightGrip.Id != testId ||
                track.Latest.RightGrip.Epoch != threatEpoch ||
                !Extended(track.Latest) || target.npc.identity.GetAsset().Name != "Canned Meat")
                throw new InvalidOperationException("Unexpected guest delivery, grip or NPC.");
            handoff = now;
            credited = 1;
            threatInvalid = false;
        }

        private static bool Extended(PoseFrame frame)
        {
            float x = frame.Head.X-frame.RightHand.X, z = frame.Head.Z-frame.RightHand.Z;
            return x*x+z*z >= .33f*.33f;
        }

        // The normal Reach pose holds the item close for 1.8 s, then extends.
        // Never invoke Tick, Give or an objective increment from this fixture.
        private void TestThreat(long now,CampaignStorage storage,CampaignOrders orders)
        {
            if (threatInvalid) throw new InvalidOperationException("Rejected a threat delivery event.");
            bool guest = session.HostEndpoint != null;
            if (began == 0)
            {
                if (!FieldVendos.TrialProfile(guest ? "Guest" : "Host") || session.Playing || session.Sandbox)
                    throw new InvalidOperationException("Threat Assessment requires a disposable Hub pair.");
                began = now;
                threatCell = shared.Catalog.TrialItem(CellRef);
                if (guest) releaseGrip = true;
                Debug.Log("[Delivery] Hub NPCs " + string.Join(", ",Object.FindObjectsByType<SosigNPCConversationRuntime>(
                    FindObjectsInactive.Include,FindObjectsSortMode.None).Select(c => c.npc ?
                    $"{c.npc.identity.GetAsset().Name} active={c.gameObject.activeInHierarchy} alive={c.npc.Alive}" : c.name+" unbound")));
            }
            if (now-began > 35000)
                throw new InvalidOperationException($"Threat Assessment timeout id={testId} tucked={tucked} events={credited}.");
            if (threatRead)
            {
                if (!guest)
                {
                    threatScript = Object.FindObjectsByType<GenericWorkOrderScript>(FindObjectsSortMode.None)
                        .Single(s => s.woRef.RefId == ThreatRef);
                    VerifyThreat(1);
                    Debug.Log("[Delivery] PASS restored threat give=1/3 kills=0/3");
                }
                done = true;
                return;
            }
            if (!target)
            {
                target = Object.FindObjectsByType<SosigNPCConversationRuntime>(FindObjectsSortMode.None)
                    .FirstOrDefault(c => c.npc && c.npc.Alive && c.npc.identity.GetAsset().Name == "Canned Meat");
                if (!target) return;
            }
            if (guest)
            {
                if (redrawn == 0)
                    redrawn = shared.States().SingleOrDefault(s => s.Id != 0 && shared.Catalog[s.Content] == threatCell).Id;
                if (testId == 0 || testId != redrawn || !shared.Retired(testId) ||
                    shared.States().Any(s => s.Id == testId)) return;
                releaseGrip = true;
                done = true;
                Debug.Log($"[Delivery] PASS guest retired threat cell id={testId}");
                return;
            }
            if (ReferenceEquals(threatScript,null)) StartThreat(storage);
            else if (!threatScript) throw new InvalidOperationException("Lost the native threat script.");
            if (testId == 0)
            {
                if (!target.npc.Sosig.brain.TryGetBehavior<Take>(out var native) ||
                    !ReferenceEquals(native.shouldTakeItem?.Target,threatScript)) return;
                var wrong = shared.Catalog.TrialItem("extref://footlong.base/MetalContainer_Small");
                if (native.actionAfterTake != Take.ItemAction.Destroy || !native.shouldTakeItem(threatCell) ||
                    native.shouldTakeItem(wrong) ||
                    !Eligible(threatScript,native,threatCell) || Eligible(threatScript,native,wrong))
                    throw new InvalidOperationException($"Incorrect threat eligibility native={native.shouldTakeItem(threatCell)} guest={Eligible(threatScript,native,threatCell)} wrong={native.shouldTakeItem(wrong)} action={native.actionAfterTake}.");
                rejected = true;
                var point = target.npc.Sosig.body.HeadLink.transform.position + Vector3.forward - Vector3.up*.2f;
                var root = Items.SpawnItem(threatCell,point,Quaternion.identity);
                if (!root || !root.TryGetComponent<Interactable>(out testItem) || !shared.Deploy(testItem) ||
                    (testId = shared.LooseId(testItem)) == 0)
                    throw new InvalidOperationException("Cannot deploy native threat ammo cell.");
                Debug.Log($"[Delivery] PASS threat container ineligible id={testId}");
                return;
            }
            if (credited == 0)
            {
                var state = shared.States().Single(s => s.Id == testId);
                if (state.Owner == 0)
                {
                    if (tucked) throw new InvalidOperationException("Lost the tucked grip.");
                    var point = target.npc.Sosig.body.HeadLink.transform.position + Vector3.forward - Vector3.up*.2f;
                    testItem.Rigidbody.position += point-testItem.transform.position;
                    testItem.Rigidbody.linearVelocity = Vector3.zero;
                    return;
                }
                if (state.Owner == session.LocalId || state.Hand != Side.Right ||
                    !session.Tracks.TryGetValue(state.Owner,out var peer))
                    throw new InvalidOperationException("Wrong owner of the delivery cell.");
                if (!tucked && peer.Latest.RightGrip.Id == testId && peer.Latest.RightGrip.Epoch == state.Epoch &&
                    testItem && shared.DeliveryItem(testId,state.Owner,Side.Right,clock.ElapsedMilliseconds) == testItem &&
                    !Extended(peer.Latest) && target.npc.Sosig.brain.TryGetBehavior<Take>(out var native) &&
                    ReferenceEquals(native.shouldTakeItem?.Target,threatScript))
                {
                    if (native.PriorityTick(0) >= 0 ||
                        shared.DeliveryItem(testId,state.Owner,Side.Right,clock.ElapsedMilliseconds) != testItem)
                        throw new InvalidOperationException("Tucked probe accepted or lost the guest grip.");
                    threatOwner = state.Owner;
                    threatEpoch = state.Epoch;
                    tucked = true;
                    Debug.Log($"[Delivery] PASS threat tucked priority negative id={testId}");
                }
                return;
            }
            if (credited != 1 || shared.FindBody(testId)) throw new InvalidOperationException("Duplicate threat delivery.");
            if (testItem || now-handoff < 1500) return;
            VerifyThreat(1);
            if (!orders.Save(now,true)) throw new InvalidOperationException("Missing threat checkpoint.");
            var after = storage.DeliveryAccounts();
            for (int i=0;i<2;i++)
            {
                var a = prior[i];
                var b = after[i];
                const string tutorial = "extref://footlong.base/wo_001_confirmdigitcount";
                int xp = !a.Paid(tutorial) && b.Paid(tutorial) ? 25 : 0;
                if (a.Owner != b.Owner || a.Paid(ThreatRef) || b.Paid(ThreatRef) || a.Balance != b.Balance ||
                    a.Experience+xp != b.Experience || a.Meat != b.Meat || a.Metal != b.Metal ||
                    a.Mustard != b.Mustard || !a.Stash.SequenceEqual(b.Stash))
                    throw new InvalidOperationException("Unexpected account change on partial threat delivery.");
            }
            done = true;
            Debug.Log($"[Delivery] PASS threat guest give=1/3 kills=0/3 unpaid id={testId}");
        }
    }
}
