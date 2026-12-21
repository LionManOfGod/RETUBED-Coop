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
        public Entity Id => entity;
        public bool Active => !disposed && head && Health > 0;
        public float Health { get; private set; }
        public Entity LastAttacker { get; private set; }
        public int HitCount { get; private set; }

        public void RestoreHealth(float value)
        {
            Health = Mathf.Clamp(value, 0, Health);
            if (Health == 0) system.MarkDestroy(entity);
        }

        public void AttachHitboxes(Player player)
        {
            var headBox = (PlayerHitbox)AccessTools.Field(typeof(Player), "_hitboxHead").GetValue(player);
            var torsoBox = (PlayerHitbox)AccessTools.Field(typeof(Player), "_hitboxTorso").GetValue(player);
            RemoteHitbox.Attach(this, head, headBox, false);
            RemoteHitbox.Attach(this, head, torsoBox, true);
        }

        public void RecordHit(Entity attacker, float damage)
        {
            if (!Active || !(damage > 0) || float.IsInfinity(damage)) return;
            Health = Mathf.Max(0, Health - damage);
            LastAttacker = attacker;
            HitCount++;
            Debug.Log($"[CoopTrial] Remote ballistic hit from {attacker}, damage={damage}, health={Health}");
            if (Health == 0) system.MarkDestroy(entity);
        }
        public ArmedComp Arms;
        public int ArmedWrites { get; private set; }
        public bool Holstered { get; private set; }
        public int Writes { get; private set; }

        public RemoteTarget(Player player, Transform head)
        {
            Health = player.MaxHealth;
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
            if (!Active) return;
            manager.SetComponentData(entity, Arms);
            if (Arms.armedFirearm)
            {
                ArmedWrites++;
                Holstered = false;
            }
            else if (ArmedWrites > 0) Holstered = true;
            Writes++;
        }

        public void VerifyFilter(Entity nativePlayer)
        {
            var manager = system.EntityManager;
            var filter = new ThreatFilter();
            var otherTeam = manager.GetComponentData<AITeam>(nativePlayer).Team ^ 1;
            Entity observer = manager.CreateEntity(typeof(AITeam));
            try
            {
                manager.SetComponentData(observer, new AITeam(otherTeam));
                if (filter.Include(manager, nativePlayer, Entity.Null, entity) ||
                    !filter.Include(manager, observer, Entity.Null, entity) ||
                    !filter.Include(manager, observer, Entity.Null, nativePlayer))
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
