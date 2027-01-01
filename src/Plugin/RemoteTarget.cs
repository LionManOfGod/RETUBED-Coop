using System;
using Footlong;
using Footlong.AI;
using HarmonyLib;
using Unity.Entities;
using UnityEngine;

namespace RetubedCoop
{
    // One native AI entity and damage receiver per tracked participant.
    internal sealed class RemoteTarget : IAIWrite, IDisposable
    {
        private readonly AISystem system;
        private readonly Transform head;
        private readonly Entity entity;
        private bool disposed;
        internal Vector3 HeadPosition => head.position;
        public Entity Id => entity;
        public bool Active => !disposed && head && Member.Connected && Health > 0;
        public Squad.Member Member { get; }
        public float Health => Member.Health;
        internal bool Ghost, InfiniteAmmo, QuadDamage;
        internal RemoteTrack OrderTrack;
        internal PoseFrame OrderFrame => OrderTrack?.Latest ?? default;
        internal ulong OrderOwner;
        internal Appearance OrderLook;
        internal long OrderTime => OrderTrack?.ReceivedAt ?? 0;
        internal float Muscle;
        internal float Resistance;
        internal readonly RemoteArmor Armor = new RemoteArmor();
        public Entity LastAttacker { get; private set; }
        public int HitCount { get; private set; }

        internal RemoteHitbox HeadBox, TorsoBox, LeftBox, RightBox;
        // Set while the body lies on the floor behind the head.
        internal bool Lies;
        internal Vector3 Feet, Neck, Front;
        public void AttachHitboxes(Player player, Transform left, Transform right)
        {
            var headBox = (PlayerHitbox)AccessTools.Field(typeof(Player), "_hitboxHead").GetValue(player);
            var torsoBox = (PlayerHitbox)AccessTools.Field(typeof(Player), "_hitboxTorso").GetValue(player);
            HeadBox = RemoteHitbox.Attach(this, head, headBox, false);
            TorsoBox = RemoteHitbox.Attach(this, head, torsoBox, true);
            var leftBox = (PlayerHitbox)AccessTools.Field(typeof(Player), "_hitboxHandLeft").GetValue(player);
            var rightBox = (PlayerHitbox)AccessTools.Field(typeof(Player), "_hitboxHandRight").GetValue(player);
            LeftBox = RemoteHitbox.Attach(this, left, leftBox, false, "left hand");
            RightBox = RemoteHitbox.Attach(this, right, rightBox, false, "right hand");
        }

        internal float VisibleSince { get; private set; }
        private bool wasIncapacitated;

        // The native threat clock uses scaled time since this scene loaded.
        // Keep the same entity for ownership and require a new sighting on return.
        internal void SyncLife()
        {
            bool incapacitated = Member.Phase != Life.Standing;
            if (wasIncapacitated && !incapacitated) VisibleSince = Time.timeSinceLevelLoad;
            wasIncapacitated = incapacitated;
        }

        internal void SetConnected(bool connected)
        {
            if (connected) VisibleSince = Time.timeSinceLevelLoad;
            if (HeadBox) HeadBox.gameObject.SetActive(connected);
            if (TorsoBox) TorsoBox.gameObject.SetActive(connected);
            if (LeftBox) LeftBox.gameObject.SetActive(connected);
            if (RightBox) RightBox.gameObject.SetActive(connected);
        }

        internal Action<RemoteTarget, Vector3, float> Hurt;
        // Player.Damage applies the difficulty setting, and triples it without a headset.
        // Hits on other players never get there, so their callers apply the same.
        internal static float NativeScale => Player.PlayerDamageScale * (Singleton<Platform>.I.IsDevice ? 1 : 3);

        // In the machine on the way to the next level.
        internal bool Safe;
        public void RecordHit(Entity attacker, float damage, string kind = "ballistic", Vector3? at = null)
        {
            if (!Active || Safe || !(damage > 0) || float.IsInfinity(damage) || FriendlyFire.Stops(attacker, entity)) return;
            damage *= 1f - Resistance;
            Member.Damage(damage);
            LastAttacker = attacker;
            Hurt?.Invoke(this, at ?? head.position - Vector3.up * .4f, damage);
            HitCount++;
            Debug.Log($"[CoopTrial] Remote {kind} hit from {attacker}, damage={damage}, health={Health}");
        }
        public ArmedComp Arms;
        public int ArmedWrites { get; private set; }
        public bool Holstered { get; private set; }
        public int Writes { get; private set; }

        public RemoteTarget(Player player, Transform head, Squad.Member member)
        {
            Member = member;
            Entity nativePlayer = player.AIEntity;
            system = AISystem.Instance;
            this.head = head;
            EntityManager manager = system.EntityManager;
            var shape = manager.GetComponentData<AIShape>(nativePlayer);
            var team = manager.GetComponentData<AITeam>(nativePlayer);
            var visual = manager.GetComponentData<AIVisual>(nativePlayer);
            var bias = manager.GetComponentData<AddThreatComp>(nativePlayer);
            var builder = system.Spawn();
            entity = builder.Entity;
            try
            {
                builder.WithShape(shape).WithTeam(team.Team).WithVisual(visual)
                    .WithComponent(new ArmedComp()).WithComponent(new CombatTargetableComp(head))
                    .WithComponent(bias).WithWriter(.05f, this);
                system.UpdateTransform(entity, head);
                if (!manager.HasComponent<ArmedComp>(entity) ||
                    !manager.HasComponent<AIVisual>(entity) ||
                    !manager.HasComponent<AIShape>(entity) ||
                    !manager.HasComponent<AddThreatComp>(entity) ||
                    manager.GetComponentData<CombatTargetableComp>(entity).TargetTransform != head)
                    throw new InvalidOperationException("Incomplete remote AI entity.");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Write(Entity target, EntityManager manager)
        {
            if (disposed || !head || target != entity) return;
            system.UpdateTransform(entity, head);
            var perception = manager.GetComponentData<AIEntity>(entity);
            perception.MaxPerceivedRange = Active && !Ghost ? float.PositiveInfinity : 0;
            manager.SetComponentData(entity, perception);
            if (!Active)
            {
                manager.SetComponentData(entity, default(ArmedComp));
                return;
            }
            manager.SetComponentData(entity, Arms);
            if (Arms.armedFirearm)
            {
                ArmedWrites++;
                Holstered = false;
            }
            else if (ArmedWrites > 0) Holstered = true;
            Writes++;
        }

        private Threat beforeParking;

        internal void CheckParking(bool before)
        {
            if (before)
            {
                beforeParking.Update(entity, true, false);
                if (!beforeParking.IsValid(600)) throw new InvalidOperationException("Missing initial guest sighting.");
                return;
            }
            if (beforeParking.IsValid(600))
                throw new InvalidOperationException("Stale guest sighting survived parking or returned on reconnect.");
            if (!Member.Connected)
            {
                Debug.Log("[Rejoin] PASS parked guest excluded from threat memory.");
                return;
            }
            var fresh = new Threat();
            fresh.Update(entity, true, false);
            if (Member.Phase == Life.Down)
            {
                if (fresh.IsValid(600)) throw new InvalidOperationException("Downed guest became an enemy target.");
                Debug.Log("[Rejoin] PASS downed guest excluded after reconnect.");
                return;
            }
            if (!fresh.IsValid(600)) throw new InvalidOperationException("Fresh guest sighting rejected after reconnect.");
            Debug.Log("[Rejoin] PASS only a fresh sighting targets the reconnected guest.");
        }

        public void VerifyFilter(Entity nativePlayer, bool hostStanding)
        {
            var manager = system.EntityManager;
            var filter = new ThreatFilter();
            var otherTeam = manager.GetComponentData<AITeam>(nativePlayer).Team ^ 1;
            Entity observer = manager.CreateEntity(typeof(AITeam));
            try
            {
                manager.SetComponentData(observer, new AITeam(otherTeam));
                if (filter.Include(manager, nativePlayer, Entity.Null, entity) ||
                    filter.Include(manager, observer, Entity.Null, entity) != Active ||
                    filter.Include(manager, observer, Entity.Null, nativePlayer) != hostStanding)
                    throw new InvalidOperationException("Unexpected native threat filter result.");
            }
            finally
            {
                manager.DestroyEntity(observer);
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (AISystem.Instance == system) system.MarkDestroy(entity);
        }
    }
}
