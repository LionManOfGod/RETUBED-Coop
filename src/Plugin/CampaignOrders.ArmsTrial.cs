using System;
using System.IO;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Save;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignOrders
    {
        private const string ArmsRef = "extref://footlong.base/wo_armsprocurement";
        private const string ArmsKey = ArmsRef + "_0";
        private bool armsStarted, armsBefore, armsSaved;

        private bool ArmsTrialEnabled()
        {
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_ARMS_ORDER") != "1") return false;
            if (!trial || !active || !FieldVendos.TrialProfile("Host"))
                throw new InvalidOperationException("Arms order requires an active disposable host campaign.");
            return true;
        }

        internal void StartArmsTrial()
        {
            if (!ArmsTrialEnabled() || armsStarted) return;
            var manager = Singleton<WorkOrderManager>.I;
            var definition = ContentLoadManager.GetAssetsOfType<WorkOrderDefinition>()
                .Single(d => d && d.RefId.RefId == ArmsRef);
            var reference = (ExternalReference<WorkOrderDefinition>)definition.RefId;
            if (manager.SaveData.RunningWorkOrdersRefs.Contains(ArmsRef) ||
                manager.SaveData.CompletedWorkOrdersRefs.Contains(ArmsRef))
                throw new InvalidOperationException("Expected a fresh Arms Procurement assignment.");
            // Force only the story unlock. Native startup owns the listener and wrist row.
            AccessTools.Method(typeof(WorkOrderManager),"UnlockWorkOrder")
                .Invoke(manager,new object[] { reference,false });
            if (!manager.runningWorkOrders.Any(o => o.woRef.RefId == ArmsRef))
                manager.StartWorkOrder(reference);
            VerifyArmsOrder(manager,0);
            armsStarted = true;
            Debug.Log("[Orders] PASS armed guest order firearms=0/3");
        }

        internal void CheckBlockedFirearm()
        {
            if (!ArmsTrialEnabled()) return;
            var current = Singleton<WorkOrderManager>.I;
            VerifyArmsOrder(current,0);
            var saved = (Checkpoint)LoadCheckpoint(current.SaveData,path);
            if (saved.PendingFirearm == null) throw new InvalidDataException("Missing failed append decision.");
            ResolveFirearm(saved);
            VerifyArmsData(saved,0);
            Debug.Log("[Orders] PASS blocked firearm remained at 0/3");
        }

        internal void CheckArmsTrial(string phase)
        {
            if (!ArmsTrialEnabled()) return;
            bool before = phase == "before";
            if (!(before ? armsStarted && !armsBefore : phase == "saved" ? armsBefore && !armsSaved :
                phase == "reopened" && !armsStarted))
                throw new InvalidOperationException("Unexpected Arms Procurement phase " + phase);
            var manager = Singleton<WorkOrderManager>.I;
            VerifyArmsOrder(manager,before ? 0 : 1);
            if (before)
            {
                armsBefore = true;
                return;
            }

            // Read the primary directly. A second save or backup repair would hide a missed checkpoint.
            var saved = new Checkpoint();
            ISaveComponent file = saved;
            file.Initialize(manager.SaveData.Scope,path);
            file.LoadFromFile();
            VerifyArmsData(saved,1);
            if (phase == "saved") armsSaved = true;
            Debug.Log($"[Orders] PASS {phase} guest order firearms=1/3");
        }

        private static void VerifyArmsOrder(WorkOrderManager manager,int expected)
        {
            var listed = manager.runningWorkOrders.Single(o => o.woRef.RefId == ArmsRef);
            var script = UnityEngine.Object.FindObjectsByType<GenericWorkOrderScript>(FindObjectsSortMode.None)
                .Single(s => s.woRef.RefId == ArmsRef);
            if (!script.isActiveAndEnabled || !script.isRunning || !ReferenceEquals(script.workOrderData,listed) ||
                !ReferenceEquals(listed.woRef.GetAsset().workOrderData,listed) || !listed.isRunning ||
                !listed.isUnlocked || listed.isCompleted || listed.isProcGen)
                throw new InvalidDataException("Arms Procurement is not the active canonical story order.");
            var goal = listed.objectives.Single();
            var filter = goal.constraints.Single();
            // This non-sequential story unlocks the order, not the individual goal.
            if (goal.id != 0 || !ReferenceEquals(goal.assosciatedWorkOrderData,listed) ||
                goal.objectiveAction != EventTracker.EventType.FacilityItemExtractedViaTube ||
                filter.objectType != EventFilter.ObjectType.Object || filter.preposition != EventFilter.Preposition.With ||
                filter._itemCategory != ItemWorkOrderMetadataDef.ItemWorkOrderCategory.Firearm ||
                !goal.useProgress || goal.completeProgress != 3 || goal.isCompleted || goal.progress != expected)
                throw new InvalidDataException($"Unexpected Arms Procurement goal {goal.progress}/{goal.completeProgress}.");
            VerifyArmsData(manager.SaveData,expected);
        }

        private static void VerifyArmsData(WorkOrderManager.WorkOrderSaveData data,int expected)
        {
            if (!data.UnlockedWorkOrdersRefs.Contains(ArmsRef) || !data.RunningWorkOrdersRefs.Contains(ArmsRef) ||
                data.CompletedWorkOrdersRefs.Contains(ArmsRef) || data.CompletedObjectives.Contains(ArmsKey) ||
                !data.ObjectiveProgressTarget.TryGetValue(ArmsKey,out var target) || target != 3 ||
                !data.ObjectiveProgress.TryGetValue(ArmsKey,out var progress) || progress != expected)
                throw new InvalidDataException($"Expected active Arms Procurement progress {expected}/3.");
        }
    }
}
