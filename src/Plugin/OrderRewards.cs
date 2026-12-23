using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using Data = Footlong.WorkOrderDefinition.WorkOrderData;

namespace RetubedCoop
{
    // Redirect only the payout inside CompleteWorkOrder. Keep the game's
    // objective processing, notifications, shared unlocks and follow-up tasks.
    internal sealed class OrderRewards : IDisposable
    {
        private readonly Harmony hooks = new Harmony("lionmanofgod.coop.payout");
        private static OrderRewards current;
        private readonly PoseSession session;
        private readonly CampaignStorage storage;
        private readonly CampaignOrders orders;
        private readonly Dictionary<Data,string> instances = new Dictionary<Data,string>();

        // CreateWorkOrder starts the NPC script on the source and puts a
        // separate copy on the running list. Either can finish first.
        private sealed class Pair
        {
            internal Data Script, Listed;
            internal bool Closing;
            internal string Receipt;
        }
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Data,Pair> pairs = new();

        private static void Created(Data __0,Data __result)
        {
            var owner = current;
            if (owner?.storage == null || owner.session.Sandbox || __result == null ||
                !__0.isProcGen || ReferenceEquals(__0,__result)) return;
            // Native generated goals can lack a parent, which makes their
            // save keys collide across different templates.
            foreach (var goal in __0.objectives) goal.assosciatedWorkOrderData = __0;
            foreach (var goal in __result.objectives) goal.assosciatedWorkOrderData = __0;
            CampaignOrders.Remember(__0);
            var pair = new Pair { Script=__0, Listed=__result };
            owner.pairs.Remove(__0);
            owner.pairs.Add(__0,pair);
            owner.pairs.Add(__result,pair);
            UpdateListed(pair);
        }

        // Native cloning omits progress. The event handler also resets counters
        // and marks steps complete on the script after updating the wrist copy.
        private static void UpdateListed(Pair pair)
        {
            if (pair.Closing) return;
            var source = pair.Script.objectives;
            var listed = pair.Listed.objectives;
            if (source.Count != listed.Count) return;
            bool unlocked = true;
            for (int i=0;i<source.Count;i++)
            {
                if (pair.Script.isSequential)
                {
                    source[i].isUnlocked = unlocked;
                    unlocked &= source[i].isCompleted;
                }
                listed[i].progress = source[i].progress;
                listed[i].isCompleted = source[i].isCompleted;
                listed[i].isUnlocked = source[i].isUnlocked;
            }
        }

        // The native loop skips completed goals but tests locked goals too.
        // Unlock the next step only after the entire event has been processed.
        private static bool SkipStep(WorkOrderDefinition.WorkOrderObjective step,ProcGenWorkOrderScript script)
        {
            if (step.isCompleted) return true;
            var source = script.workOrderData;
            return source.isSequential && !step.isUnlocked && current != null &&
                current.pairs.TryGetValue(source,out _);
        }

        private static IEnumerable<CodeInstruction> GateSteps(IEnumerable<CodeInstruction> code)
        {
            var flag = AccessTools.Field(typeof(WorkOrderDefinition.WorkOrderObjective),"isCompleted");
            int matches = 0;
            foreach (var op in code)
            {
                if (!op.LoadsField(flag)) { yield return op; continue; }
                matches++;
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op);
                yield return CodeInstruction.Call(typeof(OrderRewards),nameof(SkipStep));
            }
            if (matches != 1) throw new InvalidOperationException("Unknown procedural objective loop.");
        }

        private static void AfterEvent(ProcGenWorkOrderScript __instance)
        {
            var source = __instance.workOrderData;
            if (source != null && current != null && current.pairs.TryGetValue(source,out var pair))
                UpdateListed(pair);
        }

        private static bool Begin(Data __0,ref Pair __state)
        {
            if (current == null || !current.pairs.TryGetValue(__0,out var pair)) return true;
            if (pair.Closing) return false;
            pair.Closing = true;
            __state = pair;
            return true;
        }

        private static void End(Data __0,Pair __state,Exception __exception)
        {
            if (__state == null) return;
            if (__exception != null) { __state.Closing = false; return; }
            var other = ReferenceEquals(__0,__state.Script) ? __state.Listed : __state.Script;
            if (!other.isCompleted) other.FinishWorkOrder();
        }

        internal OrderRewards(PoseSession session, CampaignStorage storage, CampaignOrders orders)
        {
            this.session = session;
            this.storage = storage;
            this.orders = orders;
            current = this;
            try
            {
                if (orders != null)
                {
                    hooks.Patch(AccessTools.Method(typeof(ProcGenWorkOrderScript),"OnEventTracked"),
                        postfix:new HarmonyMethod(typeof(OrderRewards),nameof(AfterEvent)),
                        transpiler:new HarmonyMethod(typeof(OrderRewards),nameof(GateSteps)));
                    hooks.Patch(AccessTools.Method(typeof(ProcGenWorkOrderManager),"CreateRandomWorkOrderForNPC"),
                        prefix:new HarmonyMethod(typeof(CampaignOrders),nameof(CampaignOrders.Generate)));
                }
                hooks.Patch(AccessTools.Method(typeof(WorkOrderManager),"CreateWorkOrder",new[] { typeof(Data) }),
                    postfix:new HarmonyMethod(typeof(OrderRewards),nameof(Created)));
                hooks.Patch(AccessTools.Method(typeof(WorkOrderManager), "CompleteWorkOrder", new[] { typeof(Data) }),
                    prefix:new HarmonyMethod(typeof(OrderRewards),nameof(Begin)),
                    finalizer:new HarmonyMethod(typeof(OrderRewards),nameof(End)),
                    transpiler: new HarmonyMethod(typeof(OrderRewards), nameof(Route)));
            }
            catch { Dispose(); throw; }
        }

        private static IEnumerable<CodeInstruction> Route(IEnumerable<CodeInstruction> code)
        {
            var dump = AccessTools.Method(typeof(InventoryManager), "DumpInInventory", new[]{ typeof(List<LootItem>) });
            var currency = AccessTools.Method(typeof(EconomyManager), "AddCurrency");
            var xp = AccessTools.Method(typeof(ExperienceManager), "AwardExperience");
            int step = 0;
            foreach (var op in code)
            {
                if (step == 0 && op.Calls(dump))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_1).MoveLabelsFrom(op);
                    yield return CodeInstruction.Call(typeof(OrderRewards), nameof(Share));
                    step++;
                }
                else if ((step == 1 && op.Calls(currency)) || (step == 2 && op.Calls(xp)))
                {
                    yield return new CodeInstruction(OpCodes.Pop).MoveLabelsFrom(op);
                    step++;
                }
                else yield return op;
            }
            if (step != 3) throw new InvalidOperationException("Unknown work order payout sequence.");
        }

        private static void Share(InventoryManager inventory, List<LootItem> loot, Data order)
        {
            var owner = current;
            if (owner?.storage == null || owner.session.Sandbox) return;
            string receipt = order.woRef.RefId;
            if (order.isProcGen || string.IsNullOrEmpty(receipt))
            {
                if (owner.pairs.TryGetValue(order,out var pair))
                    receipt = pair.Receipt ??= owner.orders.PreparePayout(order);
                else if (!owner.instances.TryGetValue(order, out receipt))
                    owner.instances.Add(order, receipt = owner.orders.PreparePayout(order));
            }
            owner.storage.Award(receipt, order.reward, loot);
        }

        public void Dispose()
        {
            hooks.UnpatchSelf();
            current = null;
        }
    }
}
