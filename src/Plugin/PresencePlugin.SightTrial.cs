using Stopwatch = System.Diagnostics.Stopwatch;
using HarmonyLib;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Stands the host in front of a raid's enemies, in plain view, and says how soon each one notices.
        // Some slept until now, because they were far away. Others were awake all the time.
        private readonly HashSet<Sosig> sightDone = new HashSet<Sosig>();
        private readonly List<(bool Slept, float Away, float Took)> sights = new List<(bool, float, float)>();
        private Sosig sightOf;
        private bool sightSlept;
        private long sightAt, sightEnd;
        private float sightAway;
        private static readonly float[] SightRanges = { 6, 14, 25 };

        private void UpdateSightTrial(long now)
        {
            if (sightEnd == 0) { sightEnd = now + (guest ? 100000 : 110000); sightAt = now + 4000; ListRiskyPatches(); return; }
            if (guest) { if (!compared && now > sightEnd - 60000) { compared = true; CompareMirrors(); }
                if (!hitsTimed) { hitsTimed = true; TimeOwn(true); }
                // Installing the timers stops the game for a moment. What follows from that does not count.
                if (!hitsCleared && now > sightEnd - 80000) { hitsCleared = true; scriptPeaks.Clear(); } if (now > sightEnd)
                {
                    Debug.Log("[Sight] Hits taken by the guest, slowest ms: " + string.Join(", ", scriptPeaks.Where(p => p.Value * 1000 / Stopwatch.Frequency >= 2).Select(p => $"{p.Key.DeclaringType.Name}.{p.Key.Name} {p.Value * 1000.0 / Stopwatch.Frequency:F2}")) + $". {PlayerView.OwnPainted} hits.");
                    FinishAloneTrial();
                }
                else StandNearOne(now);
                return;
            }
            // Enemies leave a downed player alone, so nobody may go down here.
            if (local.Health < local.Maximum * .8f) local.Heal(local.Maximum);
            foreach (var other in targets.Values) if (other.Active && other.Member.Phase == Life.Standing && other.Health < other.Member.Maximum * .8f) other.Member.Heal(other.Member.Maximum);
            WatchGuest(now);
            if (now > sightEnd)
            {
                foreach (var group in sights.GroupBy(s => (s.Slept, s.Away)).OrderBy(g => g.Key.Away))
                    Debug.Log($"[Sight] {(group.Key.Slept ? "slept" : "awake")} at {group.Key.Away} m: {group.Count(s => s.Took >= 0)} of {group.Count()} noticed, " +
                        $"after {string.Join(" ", group.Select(s => s.Took < 0 ? "never" : s.Took.ToString("F1")))}");
                Debug.Log($"[Sight] The other player: {guestSeen.Count} enemies went for them, {guestMissed.Count} saw them clearly and did not.");
                RaidNeed(guestSeen.Count >= 3 && guestMissed.Count == 0, "enemies do not notice the other player");
                RaidPass("measured what the enemies see");
                FinishAloneTrial();
                return;
            }
            if (sightOf)
            {
                float took = (now - sightAt) / 1000f;
                var brain = sightOf.brain;
                bool noticed = brain.HasMainThreat;
                if (!noticed && took < 5 && (took < 2 || sightOf.isActiveAndEnabled && sightOf.body.FullyInControl)) return;
                var eye = sightOf.body.HeadLink.transform;
                var to = player.Head.position - eye.position;
                Debug.Log($"[Sight] {sightOf.name} {(sightSlept ? "slept" : "awake")} {to.magnitude:F0} m: {(noticed ? $"noticed after {took:F1} s" : "never noticed")}. on={sightOf.isActiveAndEnabled} able={sightOf.body.FullyInControl} " +
                    $"angle={Vector3.Angle(eye.forward, to):F0} blocked={Blocked(brain, eye.position, player.Head.position)} reach={brain.visionSensor.MaxRadius:F0} wide={brain.visionSensor.HorizontalAngle:F0} does={brain.CurrentBehavior?.GetType().Name} neutral={brain.neutralSecurity} level={brain.memory.GetNeutralThreatLevel(player.AIEntity):F1} {Seen(brain)}");
                RaidNeed(noticed || brain.neutralSecurity || !Clear(brain, player.AIEntity), $"{sightOf.name} saw the host for long enough and did not notice");
                sights.Add((sightSlept, sightAway, noticed ? took : -1));
                sightOf = null;
                sightAt = now + 300;
                return;
            }
            if (now < sightAt || sights.Count >= 36) return;
            bool wantSlept = sights.Count % 2 == 0;
            sightAway = SightRanges[sights.Count / 2 % SightRanges.Length];
            foreach (var one in Singleton<AIManager>.I.sosigs.Where(s => s && !sightDone.Contains(s) && s.gameObject.activeSelf != wantSlept && s.brain && !s.brain.HasMainThreat && s.body && s.body.HeadLink)
                .OrderBy(s => s.GetInstanceID()).Take(60).ToArray())
            {
                var eye = one.body.HeadLink.transform;
                foreach (int turn in new[] { 0, 15, -15, 30, -30 })
                {
                    var spot = one.transform.position + Quaternion.Euler(0, turn, 0) * Vector3.ProjectOnPlane(eye.forward, Vector3.up).normalized * sightAway;
                    if (!UnityEngine.AI.NavMesh.SamplePosition(spot, out var floor, 1, UnityEngine.AI.NavMesh.AllAreas) || Mathf.Abs(floor.position.y - one.transform.position.y) > 1.5f ||
                        Blocked(one.brain, eye.position, floor.position + Vector3.up * 1.5f)) continue;
                    sightDone.Add(one);
                    sightOf = one;
                    sightSlept = wantSlept;
                    sightAt = now;
                    player.Teleport(floor.position + Vector3.up * .05f, Vector3.ProjectOnPlane(eye.position - floor.position, Vector3.up));
                    return;
                }
                if (!wantSlept) continue;
                sightDone.Add(one);
            }
            // Nobody left of this kind: the other kind, at the next range.
            sights.Add((wantSlept, 0, -1));
        }

        // What this enemy remembers of the host, and what it takes to notice.
        private string Seen(SosigBrain brain, RemoteTarget other = null)
        {
            var manager = AISystem.EM;
            var me = other?.Id ?? player.AIEntity;
            var sensor = manager.GetComponentData<AISensor>(brain.VisionSensor);
            var cortex = manager.GetComponentData<SensorCortex>(brain.VisionSensor);
            var list = new List<string>();
            var weights = new List<string>();
            float sum = 0; int looks = 0, things = 0; double last = -1;
            using (var all = cortex.Query().Run())
                for (int i = 0; i < all.Length; i++)
                {
                    things++; list.Add(Who(all[i].Entity));
                    var found = all[i];
                    if (found.Entity != me) continue;
                    looks = found.Length;
                    last = found.TimeSinceObs;
                    for (int n = 0; n < found.Length; n++) { var look = found[n]; weights.Add($"{look.Weight:F1}"); }
                    for (int n = 1; n < found.Length; n++) sum += (found[n].Weight + found[n - 1].Weight) * .5f * (float)(found[n].Time - found[n - 1].Time);
                }
            var from = brain.sosig.body.HeadLink.transform.position;
            var place = (Vector3)manager.GetComponentData<Unity.Transforms.LocalToWorld>(brain.VisionSensor).Position;
            var mine = (Vector3)manager.GetComponentData<Unity.Transforms.LocalToWorld>(me).Position;
            var way = mine - place;
            var hits = Physics.RaycastAll(place, way, way.magnitude, sensor.LayerMask, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance).Take(4)
                .Select(h => $"{h.collider.name}/{LayerMask.LayerToName(h.collider.gameObject.layer)} {h.distance:F1}");
            return $"needs={Singleton<AIManager>.I.StatEffects.sightPerceptionTime.Get(brain.sosig):F2} has={sum:F2} looks={looks} last={last:F2} knows={things} ({string.Join("; ", list)}) every={sensor.Interval:F2} " +
                $"radius={sensor.MaxRadius:F0} angle={sensor.HorizontalAngle:F0}x{sensor.VerticalAngle:F0} eyesOff={(place - from).magnitude:F1} meOff={(mine - (other?.HeadPosition ?? player.Head.position)).magnitude:F1} trust={string.Join("/", weights)} " +
                $"range={manager.GetComponentData<AIEntity>(me).MaxPerceivedRange} team={manager.GetComponentData<AITeam>(me).Team}/{(int)brain.sosig.team} target={(brain.HasMainThreat ? brain.MainThreat.entity == me ? "me" : "other" : "none")} gate={DownedFireGate.State} threat=[{Who(brain.MainThreat.entity)} seen {brain.MainThreat.lastSeenTime:F1} of {Time.timeSinceLevelLoad:F1} can={brain.MainThreat.canSee} neutral={brain.MainThreat.neutralized}] lets={default(ThreatFilter).Include(manager, brain.sosig.AIEntity, brain.VisionSensor, me)} in the way: {string.Join(", ", hits)}";
        }

        private string Who(Unity.Entities.Entity id)
        {
            var manager = AISystem.EM;
            if (id == player.AIEntity) return "me";
            if (id == Unity.Entities.Entity.Null) return "nobody";
            if (!manager.Exists(id)) return $"gone {id.Index}";
            string name = targets.Values.Any(t => t.Id == id) ? "guest active=" + targets.Values.First(t => t.Id == id).Active : null;
            foreach (var s in Singleton<AIManager>.I.sosigs) if (s && s.AIEntity == id) name = $"{s.name} on={s.isActiveAndEnabled} dead={s.Dead} team={(int)s.team}";
            var at = manager.HasComponent<Unity.Transforms.LocalToWorld>(id) ? (Vector3)manager.GetComponentData<Unity.Transforms.LocalToWorld>(id).Position : Vector3.zero;
            string target = manager.HasComponent<CombatTargetableComp>(id) ? manager.GetComponentData<CombatTargetableComp>(id).TargetTransform is { } t2 && t2 ? t2.name + " under " + t2.root.name : "lost transform" : "not a target";
            return $"{name ?? "something"} {id.Index} alive={manager.IsComponentEnabled<AIEntity>(id)} {(at - player.Head.position).magnitude:F0} m from me, {target}";
        }

        // A patched method that answers with a struct of an odd size can write it over its own object.
        private static void ListRiskyPatches()
        {
            foreach (var one in HarmonyLib.Harmony.GetAllPatchedMethods().OfType<System.Reflection.MethodInfo>())
                if (!one.IsStatic && one.ReturnType.IsValueType && !one.ReturnType.IsPrimitive && !one.ReturnType.IsEnum && one.ReturnType != typeof(void))
                    Debug.Log($"[Sight] Patched, answers with a struct: {one.DeclaringType.FullName}.{one.Name} -> {one.ReturnType.Name}, of a struct: {one.DeclaringType.IsValueType}");
        }

        // Whether this enemy has had a clear look at the host for three times as long as it needs.
        private bool Clear(SosigBrain brain, Unity.Entities.Entity who)
        {
            var manager = AISystem.EM;
            if (!manager.Exists(brain.VisionSensor)) return false;
            float sum = 0;
            using (var all = manager.GetComponentData<SensorCortex>(brain.VisionSensor).Query().Run())
                for (int i = 0; i < all.Length; i++)
                    if (all[i].Entity == who)
                        for (int n = 1; n < all[i].Length; n++) if (AISystem.Instance.World.Time.ElapsedTime - all[i][n - 1].Time < 2) sum += (all[i][n].Weight + all[i][n - 1].Weight) * .5f * (float)(all[i][n].Time - all[i][n - 1].Time);
            return sum > 3 * Singleton<AIManager>.I.StatEffects.sightPerceptionTime.Get(brain.sosig) && !brain.HasMainThreat;
        }

        // Guest: from one enemy to the next.
        private readonly HashSet<ulong> sightVisited = new HashSet<ulong>();
        private void StandNearOne(long now)
        {
            if (now < sightAt) return;
            foreach (var one in session.Enemies.Where(e => !sightVisited.Contains(e.Key)).OrderByDescending(e => e.Key).ToArray())
            {
                sightVisited.Add(one.Key);
                var body = one.Value.Latest.Links[1];
                var at = new Vector3(body.X, body.Y, body.Z);
                for (int turn = 0; turn < 360; turn += 45)
                {
                    if (!UnityEngine.AI.NavMesh.SamplePosition(at + Quaternion.Euler(0, turn, 0) * Vector3.forward * 5, out var floor, 1.5f, UnityEngine.AI.NavMesh.AllAreas) ||
                        Physics.Linecast(at + Vector3.up * .4f, floor.position + Vector3.up * 1.5f, LayerMask.GetMask("Environment"), QueryTriggerInteraction.Ignore)) continue;
                    player.Teleport(floor.position + Vector3.up * .05f, Vector3.ProjectOnPlane(at - floor.position, Vector3.up));
                    sightAt = now + 3500;
                    return;
                }
            }
        }

        // Host: who goes for the other player, and who should have.
        private readonly HashSet<Sosig> guestSeen = new HashSet<Sosig>(), guestMissed = new HashSet<Sosig>();
        private readonly Dictionary<Sosig, int> guestDoubt = new Dictionary<Sosig, int>();
        private long guestWatch;
        private void WatchGuest(long now)
        {
            if (now < guestWatch) return;
            guestWatch = now + 300;
            foreach (var other in targets.Values)
            {
                foreach (var one in Singleton<AIManager>.I.sosigs)
                {
                    if (!one || !one.isActiveAndEnabled || !one.brain || one.Dead || !one.body.FullyInControl || one.brain.neutralSecurity) continue;
                    if (one.brain.HasMainThreat) { if (one.brain.MainThreat.entity == other.Id) guestSeen.Add(one); continue; }
                    if (!other.Active || !Clear(one.brain, other.Id)) { guestDoubt.Remove(one); continue; }
                    guestDoubt.TryGetValue(one, out int times);
                    guestDoubt[one] = times + 1;
                    if (times == 2 && guestMissed.Add(one)) Debug.Log($"[Sight] {one.name} saw the other player clearly and has no target. active={other.Active} since={other.VisibleSince:F1} life={other.Member.Phase} does={one.brain.CurrentBehavior?.GetType().Name} stunned={one.body.Stunned} dazed={one.body.Concussed} {Seen(one.brain, other)}");
                }
            }
        }

        // The noted figures against a search of the whole level.
        private bool compared, hitsTimed, hitsCleared;
        private void CompareMirrors()
        {
            bool Ready(PlayerMirrorBody m) => m.damageRenderer && m.skeleton && AccessTools.Field(typeof(SosigDamageRenderer), "originalMesh").GetValue(m.damageRenderer) as Mesh;
            var found = FindObjectsByType<PlayerMirrorBody>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Debug.Log($"[Sight] Own figures: {found.Length} in the level, {found.Count(Ready)} can be painted. Noted {Mirrors.All.Length}, {Mirrors.All.Count(Ready)} can be painted. " +
                $"Not noted: {string.Join(", ", found.Except(Mirrors.All).Select(m => m.name + " active=" + m.gameObject.activeInHierarchy + " ready=" + Ready(m)))}.");
            RaidNeed(found.Where(Ready).All(Mirrors.All.Contains), "a figure that can be painted is not noted");
        }

        private static bool Blocked(SosigBrain brain, Vector3 from, Vector3 to) => Physics.Linecast(from, to, brain.visionSensor.LayerMask, QueryTriggerInteraction.Ignore);
    }
}
