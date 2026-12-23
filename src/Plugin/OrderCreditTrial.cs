using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using Event = Footlong.EventTracker.EventType;
using Objective = Footlong.WorkOrderDefinition.WorkOrderObjective;

namespace RetubedCoop
{
    // Disposable profiles only. Use the actual game handler without spawning
    // a quest giver, granting rewards or publishing artificial kills.
    internal sealed partial class OrderCreditTrial : IDisposable
    {
        private readonly GameObject root = new GameObject("Co-op work order test");
        private readonly UnityAction<Event, object, object[]> handle;
        private Objective delivery;
        private readonly Objective tube, extracted, kills, grabs, capsules, shots, greeting, visits;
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
            greeting = Add(Event.FindSosig);
            grabs = Add(Event.Grab);
            capsules = Add(Event.UsePowerup);
            kills = Add(Event.Kill);
            shots = Add(Event.Shoot);
            tube = Add(Event.FacilityItemExtractedViaTube);
            extracted = Add(Event.FacilityItemExtracted);
            visits = Add(Event.Visit);
            handle = (UnityAction<Event, object, object[]>)Delegate.CreateDelegate(typeof(UnityAction<Event, object, object[]>),
                script, AccessTools.Method(typeof(GenericWorkOrderScript), "OnEventTracked"));
            Singleton<EventTracker>.I.OnEventTracked.AddListener(Observe);
        }

        private readonly Dictionary<Event,RemoteTarget> contributors = new();
        private FirearmBase shotSource;
        internal bool NoShots => !shotSource && shots.progress == 0 && !contributors.ContainsKey(Event.Shoot);
        private readonly bool actorTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_ACTOR") == "1";

        private void CheckContributor(Event kind,object source,object[] data)
        {
            var actor = OrderCredit.Actor(kind,data);
            if (actor == null || contributors.ContainsKey(kind)) return;
            var tracker = Singleton<EventTracker>.I;
            float prior = actor.Health;
            float distinct = Singleton<Player>.I.CurrentHealth > 1 ? 1 : 2;
            var filters = new List<EventFilter> { new EventFilter {
                objectType=EventFilter.ObjectType.Health, preposition=EventFilter.Preposition.Is, health=distinct
            }};
            try
            {
                actor.Member.Health = distinct;
                if (!tracker.IsEventValid(kind,filters,source,false,data) ||
                    tracker.IsEventValid(kind,filters,source,false,(object[])data.Clone()))
                    throw new InvalidOperationException("Guest filter leaked or ignored actor for " + kind);
                if (kind == Event.Give && data[1] is ItemDef gift)
                {
                    filters.Add(new EventFilter {objectType=EventFilter.ObjectType.Object,
                        itemDef=gift,preposition=EventFilter.Preposition.With});
                    if (!tracker.IsEventValid(kind,filters,source,false,data))
                        throw new InvalidOperationException("Shared gift grip lost before task credit.");
                }
                if (kind == Event.Grab && source is Interactable held)
                {
                    var item = held.GetComponent<SerializableObjectRoot>().ItemDef.GetAsset();
                    var move = new EventFilter { objectType=EventFilter.ObjectType.Movement,
                        movementType=EventFilter.MovementType.Grounded,
                        preposition=(actor.OrderFrame.Movement & 4)!=0 ? EventFilter.Preposition.While : EventFilter.Preposition.NotWhile };
                    filters.Add(move);
                    filters.Add(new EventFilter { objectType=EventFilter.ObjectType.Object,
                        itemDef=item, preposition=EventFilter.Preposition.With });
                    if (!item || !tracker.IsEventValid(kind,filters,source,false,data))
                        throw new InvalidOperationException("Shared grip did not satisfy combined filters.");
                    filters[0].health = distinct+1;
                    if (tracker.IsEventValid(kind,filters,source,false,data) || filters.Count != 3 || filters[1] != move)
                        throw new InvalidOperationException("Movement condition bypassed a native constraint.");
                    Debug.Log("[Orders] PASS shared grip, movement and native health constraints together.");
                }
                contributors.Add(kind,actor);
                Debug.Log("[Orders] PASS isolated guest contributor " + kind);
            }
            finally { actor.Member.Health = prior; }
        }

        private void Observe(Event kind, object source, object[] data)
        {
            if (kind == Event.Give && delivery != null)
            {
                CheckContributor(kind,source,data);
                handle(kind,source,data);
                return;
            }
            if (kind == Event.Shoot && source is FirearmBase gun) shotSource = gun;
            if (kind == Event.Shoot || (actorTrial && kind != Event.Kill)) CheckContributor(kind,source,data);
            if (kind == Event.Grab || kind == Event.UsePowerup || (kind == Event.Shoot && source is FirearmBase))
            {
                handle(kind, source, data);
                return;
            }
            if (kind != Event.FacilityItemExtracted && kind != Event.FacilityItemExtractedViaTube) return;
            // The host's own tube can finish before the guest's automatic send.
            // This isolated objective measures only the guest's native events.
            if (OrderCredit.Actor(kind,data) == null) return;
            if (!ReferenceEquals(source, Singleton<Facility>.I) || data.Length != 1 || !(data[0] is ItemDef item))
                throw new InvalidOperationException("Invalid guest extraction payload.");
            (kind == Event.FacilityItemExtracted ? items : sent).Add(item);
            handle(kind, source, data);
        }

        internal void VerifyShot(SelfLoadingFirearm returned = null)
        {
            if (!contributors.ContainsKey(Event.Shoot)) throw new InvalidOperationException("Missing guest shooter.");
            if (shots.progress != 1) throw new InvalidOperationException($"Expected one Shoot objective increment, got {shots.progress}.");
            if (returned)
            {
                if (!ReferenceEquals(shotSource,returned))
                    throw new InvalidOperationException("Shoot credit came from a different firearm.");
                if (SharedTriggers.Holder(returned) != null || OrderCredit.Actor(Event.Shoot,Array.Empty<object>()) != null)
                    throw new InvalidOperationException("Guest shooter survived handback.");
                // No player can own id zero. Even an unconstrained Shoot objective
                // must stay unchanged when a guest dispatch has lost its shooter.
                shotSource = null;
                OrderCredit.TrackGuest(0,Event.Shoot,returned);
                if (shotSource != null || shots.progress != 1)
                    throw new InvalidOperationException("Unidentified shooter received host credit.");
                var barrel = returned.GetBarrel(0);
                var chamber = barrel.chamber;
                if (!chamber.Loaded() || chamber.LoadedRound().fired)
                    throw new InvalidOperationException("Expected a live handback chamber.");
                var guest = contributors[Event.Shoot].Member;
                float prior = guest.Health;
                float hostHealth = Singleton<Player>.I.CurrentHealth;
                var health = new EventFilter { objectType=EventFilter.ObjectType.Health,
                    preposition=EventFilter.Preposition.Is, health=hostHealth };
                shots.constraints.Add(health);
                try
                {
                    guest.Health = hostHealth > 1 ? 1 : 2;
                    returned.SetSafetyEngaged(false);
                    returned.Fire(chamber,barrel);
                    if (!ReferenceEquals(shotSource,returned) || shots.progress != 2 ||
                        (chamber.Loaded() && !chamber.LoadedRound().fired) || SharedTriggers.Holder(returned) != null)
                        throw new InvalidOperationException("Live host shot did not receive exactly one host credit.");
                }
                finally { guest.Health = prior; shots.constraints.Remove(health); }
                Debug.Log("[Orders] PASS live host shot after loaded guest handback.");
                shotSource = null;
                returned.Fire(chamber,barrel);
                if (shotSource != null || shots.progress != 2 || SharedTriggers.Holder(returned) != null)
                    throw new InvalidOperationException("Dry fire changed shoot credit or trigger ownership.");
                Debug.Log("[Orders] PASS missing shooter and dry fire leave shared pistol credit unchanged.");
                Debug.Log("[Orders] PASS host health after shared pistol handback.");
            }
            Debug.Log("[Orders] PASS one guest shooting objective increment per volley.");
        }

        internal SosigBehaviorTakeItemFromPlayer.ItemChooser Delivery(NPCIdentity npc, ItemDef item)
        {
            var script = root.GetComponent<GenericWorkOrderScript>();
            script.isRunning = true;
            var order = script.workOrderData;
            delivery = new Objective {
                id = order.objectives.Count, objectiveAction = Event.Give, objectiveName = "Give",
                assosciatedWorkOrderData = order, useProgress = true, completeProgress = 2,
                isUnlocked = true, assignedNPC = npc, constraints = new List<EventFilter> {
                    new EventFilter {objectType=EventFilter.ObjectType.SosigIdentity,preposition=EventFilter.Preposition.Is,sosigIdentity=npc},
                    new EventFilter {objectType=EventFilter.ObjectType.Object,preposition=EventFilter.Preposition.Is,itemDef=item}
                }
            };
            order.objectives.Add(delivery);
            return (SosigBehaviorTakeItemFromPlayer.ItemChooser)Delegate.CreateDelegate(
                typeof(SosigBehaviorTakeItemFromPlayer.ItemChooser),script,AccessTools.Method(typeof(WorkOrderScript),"ShouldTakeItem"));
        }

        internal void RejectDelivery(SosigBehaviorTakeItemFromPlayer npc)
        {
            delivery.isUnlocked = false;
            if (npc.PriorityTick(0) >= 0) throw new InvalidOperationException("Locked delivery accepted.");
            delivery.isUnlocked = true;
            var filter = delivery.constraints[1];
            var expected = filter.itemDef;
            filter.itemDef = System.Linq.Enumerable.First(ContentLoadManager.GetAssetsOfType<ItemDef>(),d => d && d != expected);
            if (npc.PriorityTick(0) >= 0) throw new InvalidOperationException("Wrong delivery item accepted.");
            filter.itemDef = expected;
        }

        internal bool Delivered => delivery.progress == 1 && contributors.ContainsKey(Event.Give);

        internal void VerifyGreeting(SosigNPCConversationRuntime source,ExternalReference<NPCIdentity> identity,object[] data)
        {
            var expected = identity.GetAsset();
            if (!expected) throw new InvalidOperationException("Unresolved guest NPC.");
            var filter = new EventFilter { objectType=EventFilter.ObjectType.SosigIdentity,
                preposition=EventFilter.Preposition.Is, sosigIdentity=expected };
            greeting.constraints.Add(filter);
            handle(Event.FindSosig,source,data);
            if (greeting.progress != 1) throw new InvalidOperationException("Guest discovery did not advance the matching objective.");
            filter.sosigIdentity = null;
            handle(Event.FindSosig,source,data);
            if (greeting.progress != 1) throw new InvalidOperationException("Guest discovery advanced another objective.");
        }

        internal WorkOrderDefinition.WorkOrderData TrialOrder => tube.assosciatedWorkOrderData;

        internal void VerifyTube(int parts)
        {
            parts += Handovers.TrialCredits; // The hand-over trial sends items first.
            Handovers.TrialCredits = 0;
            if (tube.progress != parts || extracted.progress != parts || items.Count != parts || sent.Count != parts)
                throw new InvalidOperationException($"Unexpected guest credit: {tube.progress}/{extracted.progress} expected {parts}.");
            for (int i = 0; i < parts; i++)
                if (items[i] != sent[i]) throw new InvalidOperationException("Mismatched guest extraction item.");
            Debug.Log("[Orders] PASS guest tube and extraction objectives parts=" + parts);
            tube.progress = extracted.progress = 0;
            items.Clear();
            sent.Clear();
        }

        private void VerifyRetiredGuest(RemoteTarget guest, Dictionary<ulong,RemoteTarget> targets)
        {
            var tracker = Singleton<EventTracker>.I;
            int relayed = 0;
            void Count(Event kind,object source,object[] payload) => relayed++;
            if (!targets.TryGetValue(guest.OrderOwner,out var current) || !ReferenceEquals(current,guest))
                throw new InvalidOperationException("Missing live guest before retirement trial.");
            tracker.OnEventTracked.AddListener(Count);
            try
            {
                targets.Remove(guest.OrderOwner);
                foreach (var kind in new[] { Event.Grab, Event.UsePowerup, Event.Shoot, Event.Visit,
                    Event.FacilityItemExtractedViaTube, Event.FacilityItemExtracted })
                {
                    OrderCredit.TrackGuest(guest.OrderOwner,kind,root);
                    OrderCredit.TrackActor(tracker,guest,kind,root,Array.Empty<object>());
                }
            }
            finally
            {
                targets[guest.OrderOwner] = guest;
                tracker.OnEventTracked.RemoveListener(Count);
            }
            if (relayed != 0) throw new InvalidOperationException("A retired guest advanced a host task.");
            Debug.Log("[Orders] PASS missing and retired guests cannot relay task events.");
        }

        internal void VerifyKills(Player player, RemoteTarget guest, SharedItems shared,
            Dictionary<ulong,RemoteTarget> targets)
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
            if (actorTrial)
            {
                VerifyRetiredGuest(guest,targets);
                void Require(Event kind)
                {
                    if (!contributors.TryGetValue(kind,out var actor) || actor != guest)
                        throw new InvalidOperationException("Missing contributing guest for " + kind);
                }
                Require(Event.Grab);
                Require(Event.FacilityItemExtractedViaTube);
                Require(Event.FacilityItemExtracted);
                if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HEAL") is "1" or "mouth")
                    Require(Event.UsePowerup);
                var effects = shared.EffectsFor(guest.Member);
                var ghost = CommonStatusEffects.Ghost;
                if (effects.HasEffect(ghost) || player.StatusEffects.HasEffect(ghost))
                    throw new InvalidOperationException("Actor test requires two unaffected players.");
                filter = new EventFilter { objectType=EventFilter.ObjectType.StatusEffect,
                    preposition=EventFilter.Preposition.While, statusEffectDef=ghost };
                kills.constraints.Add(filter);
                try
                {
                    Test(guest.Id,2);
                    effects.AddEffect(ghost,typeof(StatusEffect),10,1);
                    Test(guest.Id,3);
                    Test(player.AIEntity,3);
                    filter.preposition = EventFilter.Preposition.NotWhile;
                    Test(guest.Id,3);
                    Test(player.AIEntity,4);
                    Test(Unity.Entities.Entity.Null,4);
                }
                finally
                {
                    if (effects.TryGetStatusEffect(ghost,out var state)) effects.RemoveEffect(state);
                    kills.constraints.Remove(filter);
                    kills.progress = 2;
                }
                Debug.Log("[Orders] PASS kill status constraints follow the shooter.");
                VerifyAreas(player,guest,Test);
                VerifyConditions(player,guest,shared.Catalog,Test);
            }
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HEAL") is "1" or "mouth")
            {
                // The trial uses one guest capsule, then crushes one native host capsule.
                if (grabs.progress == 0 || capsules.progress != 2)
                    throw new InvalidOperationException($"Missing guest pickup or powerup credit: {grabs.progress}/{capsules.progress}");
                Debug.Log("[Orders] PASS shared pickup and powerup objectives.");
            }
        }

        private void VerifyConditions(Player player,RemoteTarget guest,CombatItems catalog,
            Action<Unity.Entities.Entity,int> test)
        {
            var originalTrack = guest.OrderTrack;
            void Sample(PoseFrame frame)
            {
                guest.OrderTrack = new RemoteTrack();
                if (!guest.OrderTrack.Accept(frame,originalTrack.ReceivedAt))
                    throw new InvalidOperationException("Invalid actor trial pose.");
            }
            var pose = guest.OrderFrame;
            var look = guest.OrderLook;
            if ((pose.Movement & PoseFrame.MovementSample)==0 || look == null || !look.Seen[0])
                throw new InvalidOperationException("Missing remote movement or outfit.");
            var filter = new EventFilter { objectType=EventFilter.ObjectType.Movement };
            kills.constraints.Add(filter);
            try
            {
                int count = 2;
                var motion = OrderCredit.Movement(player);
                for (int i=0;i<6;i++)
                {
                    filter.movementType = (EventFilter.MovementType)i;
                    bool hostMatches = (motion & (1<<i))!=0;
                    Sample(pose.WithMovement((byte)(motion ^ (1<<i))));
                    filter.preposition = EventFilter.Preposition.While;
                    test(guest.Id,hostMatches ? count : ++count);
                    test(player.AIEntity,hostMatches ? ++count : count);
                    filter.preposition = EventFilter.Preposition.NotWhile;
                    test(guest.Id,hostMatches ? ++count : count);
                    test(player.AIEntity,hostMatches ? count : ++count);
                }
                Sample(pose.WithMovement(0));
                test(guest.Id,count);
                Debug.Log("[Orders] PASS kill movement constraints follow all six guest flags.");
                guest.OrderTrack = originalTrack;
                var outfit = guest.OrderLook = new Appearance();
                outfit.Sequence[0] = originalTrack.LatestOutfitSequence ?? throw new InvalidOperationException("No guest outfit sequence.");
                outfit.Seen[0] = outfit.Seen[1] = true;
                outfit.Received[0] = outfit.Received[1] = guest.OrderTime;
                filter.objectType = EventFilter.ObjectType.ItemEquipped;
                filter.itemDef = catalog.TrialItem("extref://footlong.base/SosigHeadwear_HardHat");
                catalog.TryGetId(filter.itemDef,out var hat);
                filter.preposition = EventFilter.Preposition.With;
                test(guest.Id,count);
                outfit.Worn[0] = hat;
                test(guest.Id,++count);
                filter.preposition = EventFilter.Preposition.Without;
                test(guest.Id,count);
                outfit.Worn[0] = 0;
                test(guest.Id,++count);
                Sample(pose);
                guest.OrderTrack.ObserveOutfit(unchecked(outfit.Sequence[0]+1));
                test(guest.Id,count);
                filter.preposition = EventFilter.Preposition.With;
                outfit.Worn[0] = hat;
                test(guest.Id,count);
                Debug.Log("[Orders] PASS incomplete newer outfit blocks both equipment conditions.");
                guest.OrderTrack = originalTrack;
                outfit.Received[0] -= 501;
                test(guest.Id,count);
                Debug.Log("[Orders] PASS kill equipment constraints follow guest wear and removal.");
                filter.objectType = EventFilter.ObjectType.Object;
                filter.itemDef = catalog.TrialItem("extref://footlong.base/MetalContainer_Small");
                filter.preposition = EventFilter.Preposition.With;
                Sample(new PoseFrame(pose.Sequence,pose.TimeMilliseconds,pose.Head,pose.LeftHand,pose.RightHand));
                test(guest.Id,count);
                catalog.TryGetId(filter.itemDef,out outfit.HeldItems[0]);
                test(guest.Id,++count);
                outfit.HeldItems[0] = 0;
                test(guest.Id,count);
                Debug.Log("[Orders] PASS kill hand constraints follow guest held item.");
            }
            finally
            {
                guest.OrderTrack = originalTrack;
                guest.OrderLook = look;
                kills.constraints.Remove(filter);
                kills.progress = 2;
            }
        }

        private void VerifyAreas(Player player,RemoteTarget guest,Action<Unity.Entities.Entity,int> test)
        {
            var level = Singleton<Facility>.I.levelGen.level;
            var hostArea = AreaController.GetAreaDef(player.Head.position);
            var head = (Transform)AccessTools.Field(typeof(RemoteTarget),"head").GetValue(guest);
            foreach (var room in level.layout.rooms)
            {
                var bounds = room.Bounds2D;
                var point = new Vector3((bounds.Min.x+bounds.Max.x)/2,room.verticalPosition,
                    (bounds.Min.y+bounds.Max.y)/2)*level.profile.cellSize;
                var area = AreaController.GetAreaDef(point);
                if (!area || hostArea.IsOrIsChildOf(area)) continue;
                var original = head.position;
                var filter = new EventFilter { objectType=EventFilter.ObjectType.Area,
                    preposition=EventFilter.Preposition.In, areaDef=area };
                kills.constraints.Add(filter);
                try
                {
                    head.position = point;
                    test(guest.Id,3);
                    test(player.AIEntity,3);
                    filter.preposition = EventFilter.Preposition.NotIn;
                    test(guest.Id,3);
                    test(player.AIEntity,4);
                    test(Unity.Entities.Entity.Null,4);
                }
                finally
                {
                    head.position = original;
                    kills.constraints.Remove(filter);
                    kills.progress = 2;
                }
                Debug.Log($"[Orders] PASS kill area constraints host={hostArea.name} guest={area.name}");
                VerifyVisits(player,guest,point,area);
                return;
            }
            throw new InvalidOperationException("No contrasting facility area for shooter test.");
        }

        public void Dispose()
        {
            if (Singleton<EventTracker>.I) Singleton<EventTracker>.I.OnEventTracked.RemoveListener(Observe);
            UnityEngine.Object.Destroy(root);
        }
    }
}
