using System;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Damage;
using Footlong.Ballistics;
using Footlong.Ballistics.Content;
using HarmonyLib;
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
        private bool switching, hostDown;
        private Threat guestSight, hostSight;
        internal readonly bool TestSwitch = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SWITCH") == "1";
        public Vector3 Displacement { get; private set; } = Vector3.right;

        public bool Update(Player player, RemoteTarget target, long now, ReturnFireTrial reply, Squad.Member host)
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
                if (TestSwitch)
                {
                    if (!switching)
                    {
                        if (!brain.HasMainThreat || threat.entity != target.Id || !threat.canSee)
                            throw new InvalidOperationException("Guard lost the guest before downing.");
                        guestSight = threat;
                        target.Member.Damage(target.Member.Maximum);
                        switching = true;
                        deadline = now + 5000;
                        Debug.Log("[CoopTrial] Downed guard's current target.");
                        return false;
                    }
                    if (now > deadline) throw new TimeoutException("Guard did not switch to the standing player.");
                    if (!hostDown)
                    {
                        if (target.Member.Phase != Life.Down || host.Phase != Life.Standing)
                            throw new InvalidOperationException($"Expected one survivor, host={host.Phase}, guest={target.Member.Phase}.");
                        if (guestSight.IsValid(60))
                            throw new InvalidOperationException("Guard retained a downed guest.");
                        if (!brain.HasMainThreat || !threat.canSee || threat.entity != player.AIEntity) return false;
                        Debug.Log("[CoopTrial] PASS guard switched from downed guest to visible host.");
                        hostSight = threat;
                        target.Member.Revive();
                        target.Member.Heal(target.Member.Maximum);
                        host.Damage(host.Maximum);
                        hostDown = true;
                        deadline = now + 5000;
                        return false;
                    }
                    if (guestSight.IsValid(60))
                        throw new InvalidOperationException("Revival restored a pre-damage sighting.");
                    if (hostSight.IsValid(60) || host.Phase != Life.Down || !target.Active)
                        throw new InvalidOperationException("Guard retained a downed host or lost the revived guest.");
                    if (!brain.HasMainThreat || !threat.canSee || threat.entity != target.Id) return false;
                    Debug.Log("[CoopTrial] PASS guard switched from downed host to revived guest.");
                }
                // Stop the trial guard after a burst so both processes can compare the settled state.
                if (reply != null) reply.PrepareHost(observer, target);
                else observer.gameObject.SetActive(false);
                if (RemoteHitbox.ArmorTrial) TestMelee(player,target);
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

        private float beforeHand;
        private int beforeHits;

        internal void FireAtHand(Player player, RemoteTarget target, CombatItems items)
        {
            TestBlast(player, target);
            beforeHand = target.Health;
            beforeHits = target.HitCount;
            var round = items.TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911").GetProperty<ItemRoundDef>();
            var origin = target.LeftBox.Collider.bounds.center - Vector3.forward*.25f;
            Ballistics.Instance.Spawn(round.ProjectileDef.Baked(),Vector3.forward*150f)
                .WithPosition(origin).WithSource(player.GetDamageSource());
        }

        internal void CheckHand(Player player, RemoteTarget target)
        {
            if (target.LastAttacker != player.AIEntity || target.HitCount != beforeHits+1 ||
                !(target.Health < beforeHand && target.Health > 0))
                throw new InvalidOperationException($"Expected one hand hit, got {target.HitCount-beforeHits}.");
            Debug.Log($"[Armor] PASS host shot guest hand damage={beforeHand-target.Health}.");
        }

        private static void TestBlast(Player player, RemoteTarget target)
        {
            var obj = new GameObject("Trial native overpressure");
            var cover = new GameObject("Trial blast cover");
            try
            {
                var head = target.HeadPosition;
                var axis = (head-player.Head.position).normalized;
                if (axis.sqrMagnitude < .9f) throw new InvalidOperationException("Coincident blast targets.");
                float host = player.CurrentHealth, before = target.Health;
                int hits = target.HitCount;
                var blast = obj.AddComponent<ForceExplosion>();
                blast.SetDamageSource(player.GetDamageSource());
                var fields = Traverse.Create(blast);
                fields.Field("explodeOnStart").SetValue(false);
                fields.Field("forceRadiusMinMax").SetValue(new Vector2(.1f,.5f));
                fields.Field("damageMinMax").SetValue(new Vector2(1,5));
                fields.Field("playerDamageScale").SetValue(.5f);
                obj.transform.position = head + axis*.3f;
                blast.Explode();
                fields.Field("DoesOverpressureDamage").SetValue(true);
                obj.transform.position = head + axis*.65f;
                blast.Explode();
                obj.transform.position = head + axis*.3f;
                int mask = Singleton<AIManager>.I.environmentLayerMask.value;
                cover.layer = Enumerable.Range(0,32).First(i => (mask & (1 << i)) != 0);
                cover.transform.position = head + axis*.15f;
                var wall = cover.AddComponent<BoxCollider>();
                wall.size = Vector3.one*.08f;
                Physics.SyncTransforms();
                if (!Singleton<AIManager>.I.EnvironmentLineCast(obj.transform.position,head))
                    throw new InvalidOperationException("Missing blast cover.");
                blast.Explode();
                if (target.HitCount != hits) throw new InvalidOperationException("Force-only, distant or blocked blast hit guest.");
                wall.enabled = false;
                Physics.SyncTransforms();
                blast.Explode();
                float expected = RemoteTarget.NativeScale * (1-target.Resistance);
                if (target.HitCount != hits+1 || target.LastAttacker != player.AIEntity ||
                    Mathf.Abs(before-target.Health-expected) > .001f || host != player.CurrentHealth)
                    throw new InvalidOperationException($"Unexpected blast damage {before-target.Health}, expected {expected}.");
                Debug.Log($"[Armor] PASS native overpressure range, cover, source and falloff damage={before-target.Health}.");
            }
            finally
            {
                UnityEngine.Object.Destroy(cover);
                UnityEngine.Object.Destroy(obj);
            }
        }

        private void TestMelee(Player player, RemoteTarget target)
        {
            var hostHp = player.CurrentHealth;
            var before = target.Health;
            var source = player.GetDamageSource();
            source.entity = observer.AIEntity;
            var obj = new GameObject("Trial native melee probe");
            try
            {
                var hitter = obj.AddComponent<SosigMeleePlayerHitter>();
                AccessTools.Field(typeof(SosigMeleePlayerHitter),"radius").SetValue(hitter,.015f);
                var chest = target.TorsoBox.Collider;
                obj.transform.position = chest.bounds.center;
                Physics.SyncTransforms();
                if (!hitter.CheckForHit(out var hit) || !hit.TryGetComponent<PlayerHitbox>(out var native) ||
                    native != target.TorsoBox) throw new InvalidOperationException("Native melee probe missed guest chest.");
                native.MeleeHit(new DamageSummary { collider = hit, position = hit.bounds.center + hit.transform.forward*.1f,
                    amount = 10, source = source });
                var loss = before - target.Health;
                if (!(loss > 0 && loss < 10 * RemoteTarget.NativeScale)) throw new InvalidOperationException($"Unexpected protected melee loss {loss}.");
                Debug.Log($"[Armor] PASS guest torso melee reduced from 10 to {loss}.");
                foreach (var hand in new[]{target.LeftBox,target.RightBox})
                {
                    before = target.Health;
                    var contact = new DamageSummary { collider = hand.Collider, position = hand.Collider.bounds.center,
                        amount = 2, source = source };
                    var box = hand.Collider.GetComponent<PlayerHitbox>();
                    box.MeleeHit(contact);
                    if (Mathf.Abs(before - target.Health - 2 * RemoteTarget.NativeScale) > .001f) throw new InvalidOperationException("Hand melee damage mismatch.");
                    source.entity = target.Id;
                    contact.source = source;
                    box.MeleeHit(contact);
                    source.entity = observer.AIEntity;
                    if (Mathf.Abs(before - target.Health - 2 * RemoteTarget.NativeScale) > .001f || player.CurrentHealth != hostHp)
                        throw new InvalidOperationException("Self-hit or host health changed.");
                }
                Debug.Log("[Armor] PASS both guest hands and melee ownership.");
            }
            finally { UnityEngine.Object.Destroy(obj); }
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
