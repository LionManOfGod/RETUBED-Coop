using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using Event = Footlong.EventTracker.EventType;
using Objective = Footlong.WorkOrderDefinition.WorkOrderObjective;

namespace RetubedCoop
{
    // Disposable profiles only. Use the actual game handler without spawning
    // a quest giver, granting rewards or publishing artificial kills.
    internal sealed class OrderCreditTrial : IDisposable
    {
        private readonly GameObject root = new GameObject("Co-op work order test");
        private readonly UnityAction<Event, object, object[]> handle;
        private readonly Objective tube, extracted, kills, grabs, capsules, shots;
        private readonly List<ItemDef> items = new List<ItemDef>();
        private readonly List<ItemDef> sent = new List<ItemDef>();

        public OrderCreditTrial()
        {
            root.SetActive(false);
            var script = root.AddComponent<GenericWorkOrderScript>();
            var order = script.workOrderData = new WorkOrderDefinition.WorkOrderData {
                workOrderName = "Co-op trial",
                woRef = (ExternalReference<WorkOrderDefinition>)ExternalReference.Create("retubed.coop", "Trial")
            };
            Objective Add(Event kind)
            {
                var goal = new Objective {
                    id = order.objectives.Count, objectiveAction = kind, objectiveName = kind.ToString(),
                    assosciatedWorkOrderData = order, useProgress = true, completeProgress = 100,
                    isUnlocked = true, constraints = new List<EventFilter>()
                };
                order.objectives.Add(goal);
                return goal;
            }
            grabs = Add(Event.Grab);
            capsules = Add(Event.UsePowerup);
            kills = Add(Event.Kill);
            shots = Add(Event.Shoot);
            tube = Add(Event.FacilityItemExtractedViaTube);
            extracted = Add(Event.FacilityItemExtracted);
            handle = (UnityAction<Event, object, object[]>)Delegate.CreateDelegate(typeof(UnityAction<Event, object, object[]>),
                script, AccessTools.Method(typeof(GenericWorkOrderScript), "OnEventTracked"));
            Singleton<EventTracker>.I.OnEventTracked.AddListener(Observe);
        }

        private void Observe(Event kind, object source, object[] data)
        {
            if (kind == Event.Grab || kind == Event.UsePowerup || (kind == Event.Shoot && source is FirearmBase))
            {
                handle(kind, source, data);
                return;
            }
            if (kind != Event.FacilityItemExtracted && kind != Event.FacilityItemExtractedViaTube) return;
            if (!ReferenceEquals(source, Singleton<Facility>.I) || data.Length != 1 || !(data[0] is ItemDef item))
                throw new InvalidOperationException("Invalid guest extraction payload.");
            (kind == Event.FacilityItemExtracted ? items : sent).Add(item);
            handle(kind, source, data);
        }

        internal void VerifyShot()
        {
            if (shots.progress != 1) throw new InvalidOperationException($"Expected one Shoot objective increment, got {shots.progress}.");
            Debug.Log("[Orders] PASS one guest shooting objective increment per volley.");
        }

        internal void VerifyTube(int parts)
        {
            if (tube.progress != parts || extracted.progress != parts || items.Count != parts || sent.Count != parts)
                throw new InvalidOperationException($"Unexpected guest credit: {tube.progress}/{extracted.progress} expected {parts}.");
            for (int i = 0; i < parts; i++)
                if (items[i] != sent[i]) throw new InvalidOperationException("Mismatched guest extraction item.");
            Debug.Log("[Orders] PASS guest tube and extraction objectives parts=" + parts);
        }

        internal void VerifyKills(Player player, RemoteTarget guest)
        {
            var source = player.GetDamageSource();
            void Test(Unity.Entities.Entity shooter, int expected)
            {
                source.entity = shooter;
                object[] data = { null, source };
                handle(Event.Kill, root, data);
                if (kills.progress != expected || ((DamageSource)data[1]).entity != shooter)
                    throw new InvalidOperationException($"Kill credit mismatch: {kills.progress} expected {expected}.");
            }
            Test(Unity.Entities.Entity.Null, 0);
            Test(guest.Id, 1);
            Test(player.AIEntity, 2);
            Debug.Log("[Orders] PASS host and guest kill objectives preserve shooter.");
            // Run the same native objective with contradictory shooter health.
            // This trial dispatches synchronously with no live kill or network tick.
            float prior = guest.Health;
            var filter = new EventFilter {
                objectType = EventFilter.ObjectType.Health,
                preposition = EventFilter.Preposition.Is,
                health = player.CurrentHealth
            };
            kills.constraints.Add(filter);
            try
            {
                guest.Member.Health = player.CurrentHealth > 1 ? 1 : 2;
                Test(guest.Id, 2);
                Test(player.AIEntity, 3);
                filter.health = guest.Health;
                Test(guest.Id, 4);
                Test(player.AIEntity, 4);
                Test(Unity.Entities.Entity.Null, 4);
            }
            finally
            {
                guest.Member.Health = prior;
                kills.constraints.Remove(filter);
                kills.progress = 2;
            }
            Debug.Log("[Orders] PASS kill health constraints follow the shooter.");
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HEAL") is "1" or "mouth")
            {
                // The trial uses one guest capsule, then crushes one native host capsule.
                if (grabs.progress == 0 || capsules.progress != 2)
                    throw new InvalidOperationException($"Missing guest pickup or powerup credit: {grabs.progress}/{capsules.progress}");
                Debug.Log("[Orders] PASS shared pickup and powerup objectives.");
            }
        }

        public void Dispose()
        {
            if (Singleton<EventTracker>.I) Singleton<EventTracker>.I.OnEventTracked.RemoveListener(Observe);
            UnityEngine.Object.Destroy(root);
        }
    }
}
