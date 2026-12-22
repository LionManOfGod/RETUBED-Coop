using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Footlong;
using Footlong.Content;
using Assignment = WorkOrderManager.WorkOrderSaveData.TransientWorkOrderSaveData;
using Order = Footlong.WorkOrderDefinition.WorkOrderData;

namespace RetubedCoop
{
    internal sealed partial class CampaignOrders
    {
        // Tie the choices to the native assignment object. A later job with
        // the same template has a different object, receipt and roll.
        private static readonly ConditionalWeakTable<Assignment,SavedRoll> rolls = new();

        private sealed class SavedRoll
        {
            public string Template, Npc;
            public int Id;
            public int[] Counts, Constraints, Resets;

            internal Order Build(Assignment entry)
            {
                if (Template != entry.template.RefId || Npc != entry.identity.RefId ||
                    Id < 1 || Id > 9999 || Counts == null || Counts.Length is < 1 or > 128 ||
                    Constraints?.Length != Counts.Length || Resets?.Length != Counts.Length)
                    throw new InvalidDataException("Invalid saved procedural assignment.");
                var offer = new ProceduralOffer {
                    Template=Template, Id=Id, Steps=new ProceduralOffer.Step[Counts.Length]
                };
                for (int i=0;i<Counts.Length;i++)
                    offer.Steps[i] = new ProceduralOffer.Step {
                        Count=Counts[i], Constraint=Constraints[i], Reset=Resets[i]
                    };
                return OrderGreetings.ResolveSaved(entry.identity.GetAsset<NPCIdentity>(),offer)
                    ?? throw new InvalidDataException("Saved assignment no longer matches its NPC template.");
            }
        }

        internal static void Remember(Order source)
        {
            var template = source.procGenTemplate;
            if (!template || !source.assignedNPC || source.objectives.Count != template.objectives.Count) return;
            var entry = Find(source.assignedNPC,template);
            if (entry == null || rolls.TryGetValue(entry,out _)) return;
            int count = source.objectives.Count;
            var roll = new SavedRoll {
                Id=source.procGenID, Template=entry.template.RefId, Npc=entry.identity.RefId,
                Counts=new int[count], Constraints=new int[count], Resets=new int[count]
            };
            for (int i=0;i<count;i++)
            {
                var goal = template.objectives[i];
                var step = source.objectives[i];
                roll.Counts[i] = step.completeProgress;
                roll.Constraints[i] = goal.constraintGroups?.FindIndex(g => ReferenceEquals(g.constraints,step.constraints)) ?? -1;
                roll.Resets[i] = goal.resetConditionGroups?.FindIndex(g => ReferenceEquals(g.resetConditions,step.resetConditions)) ?? -1;
                // Bespoke scripted jobs may have no corresponding template groups.
                if ((roll.Constraints[i] < 0 && (goal.constraintGroups?.Count > 0 || step.constraints != null)) ||
                    (roll.Resets[i] < 0 && (goal.resetConditionGroups?.Count > 0 || step.resetConditions != null))) return;
            }
            rolls.Add(entry,roll);
        }

        private static Assignment Find(NPCIdentity npc, WorkOrderProcTemplate template)
        {
            string identity = Utils.RefId(npc).RefId, reference = Utils.RefId(template).RefId;
            return Singleton<WorkOrderManager>.I.SaveData.TransientWorkOrdersProcTemplate
                .FirstOrDefault(a => a.identity.RefId == identity && a.template.RefId == reference);
        }

        internal static bool Generate(NPCIdentity __0,bool __2,WorkOrderProcTemplate __3,ref Order __result)
        {
            if (!__2 || !__0 || !__3) return true;
            var entry = Find(__0,__3);
            if (entry == null || !rolls.TryGetValue(entry,out var roll)) return true;
            var manager = Singleton<WorkOrderManager>.I;
            __result = null;
            if (manager.runningWorkOrders.Any(o => o.procGenTemplate == __3 ||
                (o.isProcGen && !o.isCompleted && o.assignedNPC == __0))) return false;
            var restored = roll.Build(entry);
            foreach (var step in restored.objectives)
            {
                manager.SaveData.ObjectiveProgressTarget[roll.Template+"_"+step.id] = step.completeProgress;
                step.Load(restored);
            }
            __result = manager.CreateWorkOrder(restored);
            return false;
        }
    }
}
