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
        private readonly Harmony hooks = new Harmony("org.retubed.coop.payout");
        private static OrderRewards current;
        private readonly PoseSession session;
        private readonly CampaignStorage storage;
        private readonly CampaignOrders orders;
        private readonly Dictionary<Data,string> instances = new Dictionary<Data,string>();

        internal OrderRewards(PoseSession session, CampaignStorage storage, CampaignOrders orders)
        {
            this.session = session;
            this.storage = storage;
            this.orders = orders;
            current = this;
            try
            {
                hooks.Patch(AccessTools.Method(typeof(WorkOrderManager), "CompleteWorkOrder", new[] { typeof(Data) }),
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
                if (!owner.instances.TryGetValue(order, out receipt))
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
