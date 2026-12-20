using System;
using Footlong.AI;
using Unity.Entities;
using UnityEngine;

namespace RetubedCoop
{
    // The Hub probe exercises registration and perception filtering only.
    internal sealed class RemoteTarget : IAIWrite, IDisposable
    {
        private readonly AISystem system;
        private readonly Transform head;
        private readonly Entity entity;
        private bool disposed;
        public int Writes { get; private set; }

        public RemoteTarget(Entity nativePlayer, Transform head)
        {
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
