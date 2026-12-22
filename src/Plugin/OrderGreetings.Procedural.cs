using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Footlong;
using Footlong.Content;
using UnityEngine;
using Conversation = Footlong.SosigNPCConversationRuntime;
using Data = Footlong.WorkOrderDefinition.WorkOrderData;

namespace RetubedCoop
{
    internal sealed partial class OrderGreetings
    {
        private static OrderGreetings room;
        private readonly System.Random rolls = new System.Random();
        private readonly ConditionalWeakTable<Data,ProceduralOffer> previews = new();
        private Dictionary<string,ProceduralOffer> generatedOffers = new(StringComparer.Ordinal);

        internal void ShowGenerated(Dictionary<string,ProceduralOffer> incoming) => generatedOffers = incoming;

        // Same weighted choice as the game, without touching the scene RNG
        // or writing unaccepted objective counts into the campaign save.
        private int Pick<T>(List<T> choices,Func<T,float> weight)
        {
            if (choices == null || choices.Count == 0) return -1;
            double best = double.NegativeInfinity;
            int index = 0;
            for (int i=0;i<choices.Count;i++)
            {
                double score = System.Math.Log(1-rolls.NextDouble()) / System.Math.Max(.0001,weight(choices[i]));
                if (score > best) { index = i; best = score; }
            }
            return index;
        }

        // The native completion scan joins scripts to wrist rows by this
        // small integer, so avoid collisions with active or pending tasks.
        private int NextId()
        {
            int id = rolls.Next(1,10000);
            var active = Singleton<WorkOrderManager>.I.runningWorkOrders;
            for (int i=0;i<9999;i++)
            {
                if (!active.Any(o => o.isProcGen && o.procGenID == id) &&
                    !generatedOffers.Values.Any(o => o.Id == id)) return id;
                id = id%9999+1;
            }
            return 0;
        }

        private ProceduralOffer HostOffer(Conversation c)
        {
            string npc = c.npc.identity.RefId;
            var eligible = Templates(c).Where(t => t.objectives != null && t.objectives.Count is > 0 and <= 128).ToList();
            if (generatedOffers.TryGetValue(npc,out var cached) &&
                eligible.Any(t => Utils.RefId(t).RefId == cached.Template)) return cached;
            generatedOffers.Remove(npc);
            if (eligible.Count == 0) return null;
            var template = eligible[Pick(eligible,t => t.incidence)];
            int id = NextId();
            if (id == 0) return null;
            var offer = new ProceduralOffer {
                Template = Utils.RefId(template).RefId, Token = Guid.NewGuid().ToString("N"),
                Id = id, Steps = new ProceduralOffer.Step[template.objectives.Count]
            };
            for (int i=0;i<offer.Steps.Length;i++)
            {
                var goal = template.objectives[i];
                if (!goal || goal.targetCount.x < -1 || goal.targetCount.y < goal.targetCount.x ||
                    goal.targetCount.y == int.MaxValue) return null;
                offer.Steps[i] = new ProceduralOffer.Step {
                    Count = rolls.Next(goal.targetCount.x,goal.targetCount.y+1),
                    Constraint = Pick(goal.constraintGroups,g => g.incidence),
                    Reset = Pick(goal.resetConditionGroups,g => g.incidence)
                };
            }
            generatedOffers[npc] = offer;
            return offer;
        }

        internal Dictionary<string,ProceduralOffer> CaptureGenerated()
        {
            var result = new Dictionary<string,ProceduralOffer>(StringComparer.Ordinal);
            foreach (var c in UnityEngine.Object.FindObjectsByType<Conversation>(FindObjectsSortMode.None))
            {
                if (!c.npc || !Offers(c) || !Generated(c) || string.IsNullOrEmpty(c.npc.identity.RefId)) continue;
                var offer = HostOffer(c);
                if (offer != null) result[c.npc.identity.RefId] = offer;
            }
            return result;
        }

        private static bool ValidIndex(int index,int count) => count == 0 ? index == -1 : index >= 0 && index < count;

        private static Data Resolve(Conversation c,ProceduralOffer offer)
        {
            if (offer == null) return null;
            return ResolveSaved(c.npc.identity.GetAsset(),offer);
        }

        internal static Data ResolveSaved(NPCIdentity npc,ProceduralOffer offer)
        {
            var generator = Singleton<ProcGenWorkOrderManager>.I;
            if (!npc || !generator) return null;
            var group = generator.assignments.GetAsset().assignments.FirstOrDefault(a => a.identity == npc)?.group;
            if (!group) return null;
            var template = group.entries.FirstOrDefault(t => t && Utils.RefId(t).RefId == offer.Template);
            if (!template || template.objectives?.Count != offer.Steps.Length) return null;
            var data = new Data {
                isProcGen=true, procGenID=offer.Id, procGenTemplate=template, assignedNPC=npc,
                locID=template.templateName, workOrderName=template.templateName, isSequential=template.isSequential,
                reward=template.reward, sosigVoiceLine=template.sosigVoiceLine, workOrderPrefab=generator.procGenWorkOrderQuestGO
            };
            for (int i=0;i<offer.Steps.Length;i++)
            {
                var source = template.objectives[i];
                var step = offer.Steps[i];
                if (!source || step.Count < source.targetCount.x || step.Count > source.targetCount.y ||
                    !ValidIndex(step.Constraint,source.constraintGroups?.Count ?? 0) ||
                    !ValidIndex(step.Reset,source.resetConditionGroups?.Count ?? 0)) return null;
                bool unlocked = !template.isSequential || i == 0;
                data.objectives.Add(new WorkOrderDefinition.WorkOrderObjective {
                    id=i, assignedNPC=npc, isProcGen=true, assosciatedWorkOrderData=data,
                    objectiveName=source.objectiveName, objectiveAction=source.action,
                    isUnlocked=unlocked, isAlwaysUnlocked=unlocked, onlyCountUniqueEvents=source.onlyCountUniqueEvents,
                    useProgress=source.targetCount.x > 0, completeProgress=step.Count,
                    constraints=step.Constraint < 0 ? null : source.constraintGroups[step.Constraint].constraints,
                    resetConditions=step.Reset < 0 ? null : source.resetConditionGroups[step.Reset].resetConditions
                });
            }
            return data;
        }

        private static bool Preview(Conversation __instance,ref Data __0,ref bool __result)
        {
            if (room == null) return true;
            __result = false;
            __0 = null;
            if (!__instance.npc || !Generated(__instance) || !Offers(__instance) ||
                string.IsNullOrEmpty(__instance.npc.identity.RefId)) return false;
            ProceduralOffer offer;
            if (room.session.HostEndpoint == null) offer = room.HostOffer(__instance);
            else room.generatedOffers.TryGetValue(__instance.npc.identity.RefId,out offer);
            __0 = Resolve(__instance,offer);
            if (__0 != null)
            {
                room.previews.Add(__0,offer);
                __result = true;
            }
            return false;
        }

        private string Token(Data data) => previews.TryGetValue(data,out var offer) ? offer.Token : null;

        private Data StartGenerated(Conversation c,string token)
        {
            if (!c || !c.npc || !generatedOffers.TryGetValue(c.npc.identity.RefId,out var offer) ||
                offer.Token != token || !Templates(c).Any(t => Utils.RefId(t).RefId == offer.Template)) return null;
            var data = Resolve(c,offer);
            if (data == null) return null;
            var manager = Singleton<WorkOrderManager>.I;
            if (manager.runningWorkOrders.Any(o => o.isProcGen && o.procGenID == offer.Id))
            {
                generatedOffers.Remove(c.npc.identity.RefId);
                return null;
            }
            foreach (var step in data.objectives)
                manager.SaveData.ObjectiveProgressTarget[offer.Template+"_"+step.id] = step.completeProgress;
            var started = manager.CreateWorkOrder(data);
            if (started == null) return null;
            foreach (var key in generatedOffers.Where(p => p.Value.Template == offer.Template).Select(p => p.Key).ToArray())
                generatedOffers.Remove(key);
            return started;
        }
    }
}
