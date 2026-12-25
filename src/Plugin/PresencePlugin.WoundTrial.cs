using System;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Ballistics;
using Footlong.Ballistics.Content;
using Footlong.Damage;
using Unity.Collections;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // A pistol round that meets this part of a body, through the game's own damage code.
        private void ShootInTrial(SosigLink link, Vector3 way)
        {
            way.Normalize();
            if (!link.collider.Raycast(new Ray(link.transform.position - way * 2, way), out var met, 4)) throw new InvalidOperationException("The trial's shot missed.");
            var manager = Ballistics.Instance.EntityManager;
            var projectile = manager.CreateEntity();
            try
            {
                manager.AddComponentData(projectile, new DamageSettings { DamageMultiplier = 1 });
                manager.AddComponentData(projectile, new ProjectileSource { Source = player.GetDamageSource() });
                using var events = new NativeArray<ProjectileEvent>(1, Allocator.Temp);
                var buffer = events;
                var velocity = way * 350;
                buffer[0] = new ProjectileEvent(projectile, velocity, velocity, Vector3.zero, .008f, .008f, .008f, met, default, 0, default, 0);
                link.OnHit(new HitSummary(events));
            }
            finally { manager.DestroyEntity(projectile); }
        }

        private float woundMarks, woundNext;
        private int woundPictures;
        // Guest: the bodies of enemies show what the host's bodies got.
        private void WoundsInTrial()
        {
            if (Time.unscaledTime < woundNext) return;
            woundNext = Time.unscaledTime + 1;
            foreach (var view in enemies.TrialViews.Where(v => v.Wounds > 0))
            {
                float marks = view.Marks;
                if (marks <= 0) continue;
                woundMarks = Mathf.Max(woundMarks, marks);
                if (woundPictures >= 6) continue;
                var chest = view.Limb(2);
                StashPanel.Capture(chest.position + chest.forward * (woundPictures % 2 == 0 ? 1.3f : -1.3f) + Vector3.up * .15f, chest, $"wound-{woundPictures++}.png");
            }
        }
    }
}
