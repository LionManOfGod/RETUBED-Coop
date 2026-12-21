using System;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    // Desktop-only trial. Observe the native brain without changing its threat scores.
    internal sealed class ThreatTrial
    {
        private Sosig observer;
        public Sosig Observer => observer;
        private long deadline;
        private long firstSight = -1;
        private bool sawLocal;
        private bool selected;
        public Vector3 Displacement { get; private set; } = Vector3.right;

        public bool Update(Player player, RemoteTarget target, long now, ReturnFireTrial reply)
        {
            if (deadline == 0)
            {
                var head = player.Head.position;
                var spawn = FindSpawn(head);
                var direction = Vector3.ProjectOnPlane(spawn - head, Vector3.up);
                Displacement = direction.normalized * Mathf.Min(2f, direction.magnitude * .5f);
                var profiles = ContentLoadManager.GetAssetsOfType<SosigProfile>()
                    .Where(p => p.ShowInSosigSpawnGun && p.SosigBody.TryGetAsset(out _))
                    .OrderBy(p => p.name, StringComparer.Ordinal).ToArray();
                Debug.Log($"[CoopTrial] {profiles.Length} profiles, head {head}, spawn {spawn}, offset {Displacement}");
                if (profiles.Length == 0) throw new InvalidOperationException("No available Sosig profiles.");
                var profile = profiles.FirstOrDefault(p => p.name.IndexOf("guard", StringComparison.OrdinalIgnoreCase) >= 0)
                    ?? profiles[0];
                Debug.Log("[CoopTrial] Spawning " + profile.name);
                observer = Singleton<AIManager>.I.SpawnSosig(profile, spawn,
                    Quaternion.LookRotation(-direction), AIManager.Team.Hostile, true, 42);
                observer.brain.neutralSecurity = false;
                observer.brain.AddBehavior(ScriptableObject.CreateInstance<SosigBehaviorGuard>());
                deadline = now + 15000;
                return false;
            }

            if (!observer || !observer.brain) throw new InvalidOperationException("Lost test observer.");
            var brain = observer.brain;
            var threat = brain.MainThreat;
            if (selected && target.HitCount >= 2 && target.LastAttacker == observer.AIEntity)
            {
                // Stop the trial guard after a burst so both processes can compare the settled state.
                if (reply != null) reply.PrepareHost(observer, target);
                else observer.gameObject.SetActive(false);
                Debug.Log("[CoopTrial] PASS live enemy projectile hit remote player");
                return true;
            }
            if (now > deadline)
                throw new TimeoutException($"Remote selected={selected}, hits={target.HitCount}, local seen={sawLocal}, main={threat.entity}, remote={target.Id}");
            if (brain.HasMainThreat && threat.canSee && threat.entity == player.AIEntity) sawLocal = true;
            if (!brain.HasMainThreat || !threat.canSee || threat.entity != target.Id)
            {
                firstSight = -1;
                return false;
            }
            if (firstSight < 0) firstSight = now;
            if (!selected && now - firstSight >= 250)
            {
                selected = true;
                Debug.Log("[CoopTrial] Native guard tracking remote target");
            }
            return false;
        }

        public void Cleanup()
        {
            if (!observer) return;
            foreach (var part in observer.body.wearing.ToArray())
            {
                if (!part) continue;
                observer.body.RemoveWearable(part);
                UnityEngine.Object.Destroy(part.gameObject);
            }
            Singleton<AIManager>.I.DestroySosig(observer);
            observer = null;
        }

        private static Vector3 FindSpawn(Vector3 head)
        {
            const int obstacles = Physics.DefaultRaycastLayers & ~(1 << 11);
            Vector3? elevated = null;
            for (int i = 0; i < 48; i++)
            {
                Vector3 direction = Quaternion.Euler(0, 15 * i, 0) * Vector3.right;
                Vector3 point = head + direction * (i < 24 ? 4 : 2.5f);
                if (!Physics.Raycast(point, Vector3.down, out var floor, 3f, obstacles,
                    QueryTriggerInteraction.Ignore) || floor.normal.y < .8f) continue;
                Vector3 position = floor.point;
                if (NavMesh.SamplePosition(position, out var hit, .75f, NavMesh.AllAreas)) position = hit.position;
                if (Physics.Linecast(position + Vector3.up * 1.5f, head + direction * .6f,
                    obstacles, QueryTriggerInteraction.Ignore)) continue;
                if (Mathf.Abs(position.y - head.y + 1.7f) < .45f) return position;
                if (elevated == null) elevated = position;
            }
            if (elevated.HasValue) return elevated.Value;
            throw new InvalidOperationException("No unobstructed ground near the Hub player.");
        }
    }
}
