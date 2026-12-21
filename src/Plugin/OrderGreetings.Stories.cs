using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Conversation = Footlong.SosigNPCConversationRuntime;
using Data = Footlong.WorkOrderDefinition.WorkOrderData;

namespace RetubedCoop
{
    internal sealed partial class OrderGreetings
    {
        private Dictionary<string,string> sharedStories;

        internal void ShowStories(Dictionary<string,string> offers) => sharedStories = offers;

        // Mirror StoryWorkOrderManager.GetStoryWorkOrders without calling
        // Load or writing unlocked groups during every board refresh.
        private static IEnumerable<WorkOrderDefinition> Stories(Conversation c)
        {
            var stories = Singleton<StoryWorkOrderManager>.I;
            if (!stories || !stories.workOrderMatrix || !c || !c.npc) yield break;
            var identity = c.npc.identity.GetAsset();
            if (!identity) yield break;
            int column = identity.Name switch
            {
                "Canned Meat" => 1,
                "Old Meat" => 2,
                "Engineered Meat" => 3,
                "Track Meat" => 4,
                "Shadow Meat" => 5,
                _ => 0
            };
            var matrix = stories.workOrderMatrix.Matrix;
            if (matrix == null || column >= matrix.GetLength(1)) yield break;
            for (int row=0;row<matrix.GetLength(0);row++)
            {
                var item = matrix[row,column];
                if (item && item.workOrderData != null) yield return item;
            }
        }

        internal Dictionary<string,string> CaptureStories(WorkOrderManager manager)
        {
            var result = new Dictionary<string,string>(StringComparer.Ordinal);
            if (!Singleton<StoryWorkOrderManager>.I) return result;
            WithStoryOffers(() =>
            {
                foreach (var c in UnityEngine.Object.FindObjectsByType<Conversation>(FindObjectsSortMode.None))
                {
                    if (!c.npc || !Offers(c) || string.IsNullOrEmpty(c.npc.identity.RefId)) continue;
                    int? group = null;
                    foreach (var item in Stories(c))
                    {
                        var id = item.RefId.RefId;
                        if (string.IsNullOrEmpty(id) || manager.SaveData.CompletedWorkOrdersRefs.Contains(id)) continue;
                        var data = item.workOrderData;
                        group ??= data.group;
                        if (group < 0) break;
                        if (data.group != group || data.isCompleted ||
                            manager.runningWorkOrders.Any(o => o != null && o.woRef.RefId == id)) continue;
                        result[c.npc.identity.RefId] = id;
                        break;
                    }
                }
            });
            return result;
        }

        // Resolve only assets already present in this NPC's local matrix.
        // A missing offer means the host has no story for this NPC.
        private static bool GuestStory(Conversation __instance,ref Data __0,ref bool __result)
        {
            var relay = guestRelay;
            if (relay == null) return true;
            __result = false;
            __0 = null;
            if (relay.sharedStories == null || !__instance.npc ||
                string.IsNullOrEmpty(__instance.npc.identity.RefId) ||
                !relay.sharedStories.TryGetValue(__instance.npc.identity.RefId,out var id)) return false;
            var item = Stories(__instance).FirstOrDefault(d => d.RefId.RefId == id);
            if (!item) return false;
            __0 = new Data(item.workOrderData) {
                woRef = (ExternalReference<WorkOrderDefinition>)item.RefId,
                isCompleted = false, isUnlocked = false
            };
            __result = true;
            return false;
        }
    }
}
