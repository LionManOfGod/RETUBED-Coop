using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Data = Footlong.WorkOrderDefinition.WorkOrderData;
using Event = Footlong.EventTracker.EventType;

namespace RetubedCoop
{
    internal sealed partial class CampaignStorage
    {
        // Disposable reward trial only. Two matching actions before the real
        // objectives make double credit observable with the native handler.
        private sealed class SequenceTrial : IDisposable
        {
            private WorkOrderProcTemplate template;
            private List<WorkOrderProcObjective> original;
            private bool sequential;
            private readonly List<WorkOrderProcObjective> added = new();

            internal void Configure(WorkOrderProcTemplate selected)
            {
                template = selected;
                original = selected.objectives;
                sequential = selected.isSequential;
                foreach (int count in new[] { 1, 3 })
                {
                    var goal = ScriptableObject.CreateInstance<WorkOrderProcObjective>();
                    added.Add(goal);
                    goal.action = Event.Grab;
                    goal.objectiveName = "Grab";
                    goal.targetCount = new Vector2Int(count,count);
                }
                selected.objectives = added.Concat(original).ToList();
                selected.isSequential = true;
            }

            internal void Exercise(Data listed,bool restored)
            {
                var live = listed.objectives[0].assosciatedWorkOrderData;
                var script = UnityEngine.Object.FindObjectsByType<ProcGenWorkOrderScript>(FindObjectsSortMode.None)
                    .Single(s => ReferenceEquals(s.workOrderData,live));
                var handle = (Action<Event,object,object[]>)Delegate.CreateDelegate(typeof(Action<Event,object,object[]>),
                    script,AccessTools.Method(typeof(ProcGenWorkOrderScript),"OnEventTracked"));
                void Check(int first,int second)
                {
                    foreach (var data in new[] { live,listed })
                    {
                        var a = data.objectives[0];
                        var b = data.objectives[1];
                        if (!a.isUnlocked || a.progress != first || a.isCompleted != (first == 1) ||
                            b.isUnlocked != (first == 1) || b.progress != second || b.isCompleted != (second == 3) ||
                            data.objectives[2].isUnlocked != (second == 3) || data.objectives[2].progress != 0)
                            throw new InvalidOperationException($"Sequential step mismatch expected {first},{second} got {a.progress},{b.progress} unlocked={a.isUnlocked},{b.isUnlocked},{data.objectives[2].isUnlocked}.");
                    }
                }
                void Grab() => handle(Event.Grab,script,Array.Empty<object>());
                if (!restored)
                {
                    Check(0,0);
                    Grab();
                    Check(1,0);
                    Grab();
                    Check(1,1);
                    return;
                }
                Check(1,1);
                Grab();
                Check(1,2);
                Grab();
                Check(1,3);
                Debug.Log("[Orders] PASS sequential native actions, partial reload and next unlock.");
            }

            public void Dispose()
            {
                if (template)
                {
                    template.objectives = original;
                    template.isSequential = sequential;
                }
                foreach (var goal in added) UnityEngine.Object.Destroy(goal);
            }
        }
    }
}
