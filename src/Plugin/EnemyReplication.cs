using System.Linq;
using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using Footlong.PortCompat;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed class EnemyReplication : IDisposable
    {
        private readonly PoseSession session;
        private readonly bool guest;
        private readonly Dictionary<Sosig, EnemySnapshot> sources = new Dictionary<Sosig, EnemySnapshot>();
        private readonly Dictionary<ulong, EnemyView> views = new Dictionary<ulong, EnemyView>();
        private readonly List<EnemySnapshot> batch = new List<EnemySnapshot>();
        private readonly HashSet<Sosig> active = new HashSet<Sosig>();
        private readonly List<Sosig> gone = new List<Sosig>();
        private readonly List<ulong> expired = new List<ulong>();
        private readonly CombatItems items;
        private readonly System.Diagnostics.Stopwatch clock;
        private ulong nextId = 1;
        private long nextUpdate;
        public int Count => guest ? views.Count : sources.Count;
        public bool Verified { get; private set; }

        private readonly Dictionary<ulong, RemoteTarget> targets;
        internal IEnumerable<EnemyView> TrialViews => views.Values;
        internal IEnumerable<EnemyView> Bots => views.Values.Where(v => v.BotNumber != 0);

        public EnemyReplication(PoseSession session, bool guest, CombatItems items, Dictionary<ulong, RemoteTarget> targets, System.Diagnostics.Stopwatch clock)
        {
            this.clock = clock;
            this.targets = targets;
            this.session = session;
            this.guest = guest;
            this.items = items;
            if (guest)
            {
                EnemyPart.Items = items;
                EnemyPart.Report = session.ReportStrike;
                session.Gashed += OnGash;
            }
            else
            {
                PortGameEvents.Shot += OnShot;
                session.StrikeReceived += OnStrike;
                WoundRelay.Start(OnWound);
            }
        }

        // Host: every wound that the game paints shows for the guests as well.
        private void OnWound(Sosig owner, Gash gash)
        {
            if (owner == Guide.Actor) Guide.Wounded();
            else if (gash.Kind == GashKind.Mark)
            {
                if (!kept.TryGetValue(owner, out var list)) kept.Add(owner, list = new List<Gash>());
                if (list.Count >= MostGashes) list.RemoveAt(0);
                list.Add(gash);
            }
            if (session.Tracks.Count == 0 || (gash.Target = IdOf(owner)) == 0) return;
            session.PublishGash(gash);
        }

        // Host: who comes later gets the wounds from before. Twice, in case some are lost or their level was still loading.
        private readonly Dictionary<Sosig, List<Gash>> kept = new Dictionary<Sosig, List<Gash>>();
        private readonly Dictionary<ulong, long> greeted = new Dictionary<ulong, long>();
        private readonly Queue<(ulong Who, Sosig Owner, Gash Gash)> late = new Queue<(ulong, Sosig, Gash)>();
        private void Greet(long now)
        {
            foreach (ulong id in targets.Keys)
            {
                bool known = greeted.TryGetValue(id, out long again);
                if (known && now < again) continue;
                greeted[id] = known ? long.MaxValue : now + 5000;
                foreach (var owner in kept.Keys.Where(k => !k).ToArray()) kept.Remove(owner);
                foreach (var pair in kept) foreach (var gash in pair.Value) late.Enqueue((id, pair.Key, gash));
                if (Told) Debug.Log($"[Wounds] {late.Count} from {kept.Count} enemies go to {id:X}, again={known}.");
            }
            if (greeted.Count > targets.Count) foreach (ulong id in greeted.Keys.Where(k => !targets.ContainsKey(k)).ToArray()) greeted.Remove(id);
            for (int i = 0; i < 4 && late.Count > 0; i++)
            {
                var (who, owner, gash) = late.Dequeue();
                if (!owner || (gash.Target = IdOf(owner)) == 0) continue;
                gash.Old = true;
                session.PublishGash(gash, who);
            }
        }

        // Guest: an enemy that comes into view later still shows its wounds.
        private readonly Dictionary<ulong, List<Gash>> gashes = new Dictionary<ulong, List<Gash>>();
        private const int MostGashes = 60;
        internal static int Gashes;
        private static readonly bool Told = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OWNSAVE") != null;
        private void OnGash(Gash gash)
        {
            Gashes++;
            if (Other?.Invoke(gash.Target) is { } actor && actor)
            {
                if (actor == Guide.Actor) Guide.Wound(gash);
                return;
            }
            if (gash.Kind == GashKind.Mark)
            {
                if (!gashes.TryGetValue(gash.Target, out var list))
                {
                    if (gashes.Count >= 300) gashes.Clear();
                    gashes.Add(gash.Target, list = new List<Gash>());
                }
                bool old = gash.Old;
                gash.Old = false;
                if (old && (list.Count >= MostGashes || list.Contains(gash))) return;
                if (list.Count >= MostGashes) list.RemoveAt(0);
                list.Add(gash);
                gash.Old = old;
            }
            bool known = views.TryGetValue(gash.Target, out var view);
            if (known) view.Wound(gash, !gash.Old);
            if (known && gash.Old) OldWounds++;
            if (Told) Debug.Log($"[Wounds] {gash.Kind} on {gash.Target} known={known} link={gash.Link} at=({gash.X:F2},{gash.Y:F2},{gash.Z:F2}) line={gash.Line} radius={gash.Radius:F3} damage={gash.Damage:F2} old={gash.Old} deform={gash.Deform:F2} {view?.TrialWounds}");
        }

        // Guest: wounds painted without a splash, for trials.
        internal static int OldWounds;

        // Host: a guest's fist or weapon met an enemy in the guest's own game.
        private void OnStrike(ulong player, Strike strike)
        {
            if (!targets.TryGetValue(player, out var target) || !target.Active) return;
            Sosig struck = null;
            foreach (var entry in sources) if (entry.Value.Id == strike.Target) { struck = entry.Key; break; }
            if (strike.Kind == StrikeKind.Bullet)
            {
                if (struck && struck.body) Bullet?.Invoke(player, struck, strike);
                return;
            }
            if (!struck) struck = Other?.Invoke(strike.Target);
            if (!struck || !struck.body || !StrikeHost.Reaches(struck, strike, session.Tracks[player].Latest.Head))
            {
                Debug.Log($"[Coop] A guest's {strike.Kind} missed. known={(bool)struck} at=({strike.X:F2},{strike.Y:F2},{strike.Z:F2}) limb={(struck && struck.body ? struck.body.links[strike.Link].transform.position : default)}");
                return;
            }
            StrikeHost.Apply(struck, strike, target, items);
            Struck++;
        }

        internal Action<ulong, Sosig, Strike> Bullet;
        internal Func<ulong, Sosig> Other;
        internal Func<Sosig, ulong> OtherId;
        internal Func<ulong, int, Transform> OtherLimb;
        internal int Struck { get; private set; }
        internal ulong IdOf(Sosig actor) => sources.TryGetValue(actor, out var state) ? state.Id : OtherId?.Invoke(actor) ?? 0;
        internal Sosig Find(ulong id)
        {
            foreach (var entry in sources) if (entry.Value.Id == id) return entry.Key;
            return null;
        }
        internal bool Worn(Vector3 point, float within, out ulong enemy, out uint content)
        {
            enemy = 0;
            content = 0;
            foreach (var pair in views)
            {
                float distance = pair.Value.Worn(point, within, out uint id);
                if (id == 0) continue;
                within = distance;
                enemy = pair.Key;
                content = id;
            }
            return enemy != 0;
        }
        internal IEnumerable<RemoteTarget> TrialTargets => targets.Values;
        internal string TrialReturnActors()
        {
            if (Count == 0 || guest && (views.Count != session.Enemies.Count ||
                !views.Keys.All(session.Enemies.ContainsKey))) return null;
            IEnumerable<EnemySnapshot> actors = guest ? session.Enemies.Values.Select(t => t.Latest) : sources.Values;
            return string.Join(",",actors.OrderBy(a => a.Id).Select(a =>
                $"{a.Id}/{a.Body}/{a.Weapon}/{a.Spare}/{a.Dead}/{a.Severed}/{a.Hidden}"));
        }

        internal string TrialCount => $"{views.Count}/{sources.Count}/{string.Join(",", session.Enemies.Values.Select(v => v.Latest.Links[1].X.ToString("F0") + ":" + v.Latest.Links[1].Z.ToString("F0")))}";
        internal string TrialNear(Vector3 near)
        {
            string text = "";
            foreach (var view in views.Values)
                if (view.Limb(1) && (view.Limb(1).position - near).magnitude < 12) text += $"{(view.Limb(1).position - near).magnitude:F1}/{(view.TrialLoot.HasValue ? (view.TrialLoot.Value - near).magnitude : -1):F1} ";
            return text;
        }
        internal bool TrialLoot(Vector3 near, out Vector3 point)
        {
            point = default;
            float best = 9;
            foreach (var view in views.Values)
                if (view.TrialLoot is { } shown && (shown - near).sqrMagnitude < best) { best = (shown - near).sqrMagnitude; point = shown; }
            return best < 9;
        }
        internal Transform LimbOf(ulong id, int limb) => views.TryGetValue(id, out var view) ? view.Limb(limb) : OtherLimb?.Invoke(id, limb);

        private long time;
        private readonly TrackedPose[] shown = new TrackedPose[EnemyTrack.Things];
        // Host: where each enemy was in the last moments.
        private readonly Dictionary<EnemySnapshot, Motion> past = new Dictionary<EnemySnapshot, Motion>();
        private readonly TrackedPose[] then = new TrackedPose[EnemyTrack.Things], thenLinks = new TrackedPose[EnemySnapshot.LinkCount];
        private readonly Dictionary<EnemySnapshot, Pace> paces = new Dictionary<EnemySnapshot, Pace>();
        private static int Mark(EnemySnapshot state)
        {
            int mark = (state.Weapon, state.Spare, state.Shots, state.Bot, state.Severed, state.Hidden, state.Dead, (state.Mustard, state.HeadIntegrity)).GetHashCode();
            foreach (uint worn in state.Outfit) mark = mark * 31 + (int)worn;
            return mark;
        }

        // Own trials: a shot at where a running enemy was 200 ms ago has to end up on where it is.
        internal bool TrialShift()
        {
            foreach (var entry in sources)
            {
                if (!entry.Key || !entry.Key.body || entry.Value.Dead || !past.TryGetValue(entry.Value, out var motion) || time < 400 || !motion.Sample(time - 200, then)) continue;
                var was = then[1];
                var old = new Vector3(was.X, was.Y, was.Z);
                var way = entry.Key.body.links[1].transform.position - old;
                way.y = 0;
                if (way.magnitude < .25f || way.magnitude > 1) continue;
                var aim = Vector3.Cross(way.normalized, Vector3.up);
                var from = old - aim * 3;
                if (Physics.Linecast(from, from + way, Physics.DefaultRaycastLayers & ~(1 << 11 | 1 << HeldSolid.Layer), QueryTriggerInteraction.Ignore)) continue;
                var muzzle = new TrackedPose(from.x, from.y, from.z, 0, 0, 0, 1);
                // The live shot follows the nearest body. Test a clear lane so we
                // measure the same runner before and after the correction.
                bool blocked = false;
                foreach (var other in sources)
                {
                    if (other.Key == entry.Key || !other.Key || !other.Key.body ||
                        !past.TryGetValue(other.Value, out var track) || !track.Sample(time - 200, then)) continue;
                    System.Array.Copy(then, thenLinks, thenLinks.Length);
                    if (float.IsInfinity(Rewind.Miss(muzzle, aim.x, aim.y, aim.z, thenLinks, out _, out float distance)) ||
                        distance > 3.001f) continue;
                    blocked = true;
                    break;
                }
                if (blocked) continue;
                var shift = Shift(muzzle, aim, (uint)(time - 200), out float along);
                float missed = way.magnitude, misses = Vector3.ProjectOnPlane(entry.Key.body.links[1].transform.position - from - shift, aim).magnitude;
                Debug.Log($"[OwnTrial] {(misses < missed * .4f ? "PASS" : "FAIL")} a late shot at a running enemy: {missed:F2} m beside it became {misses:F2} m. Target distance {along:F2} m.");
                return true;
            }
            return false;
        }

        internal static int Moved { get; private set; }

        // Host: how far to move a guest's shot, because the enemy it aimed at has gone on since.
        internal Vector3 Shift(TrackedPose muzzle, Vector3 way, uint seen, out float near)
        {
            near = float.PositiveInfinity;
            int age = unchecked((int)((uint)time - seen));
            if (seen == 0 || age <= 0 || age > Rewind.Oldest) return Vector3.zero;
            Sosig target = null;
            int link = 0;
            var from = default(TrackedPose);
            foreach (var entry in sources)
            {
                if (!entry.Key || !entry.Key.body || !past.TryGetValue(entry.Value, out var motion) || !motion.Sample(time - age, then)) continue;
                System.Array.Copy(then, thenLinks, thenLinks.Length);
                if (float.IsInfinity(Rewind.Miss(muzzle, way.x, way.y, way.z, thenLinks, out int part, out float along)) || along >= near) continue;
                near = along;
                target = entry.Key;
                link = part;
                from = then[part];
            }
            if (!target || !target.body.links[link]) return Vector3.zero;
            var (x, y, z) = Rewind.Shift(from, PresencePlugin.Capture(target.body.links[link].transform), way.x, way.y, way.z);
            var shift = new Vector3(x, y, z);
            if (!Free(muzzle, shift)) return Vector3.zero;
            Moved++;
            return shift;
        }

        // A gun is never moved through a wall.
        internal static bool Free(TrackedPose muzzle, Vector3 shift)
        {
            var start = new Vector3(muzzle.X, muzzle.Y, muzzle.Z);
            return shift.sqrMagnitude >= .0004f && !Physics.Linecast(start, start + shift, Physics.DefaultRaycastLayers & ~(1 << 11 | 1 << HeldSolid.Layer), QueryTriggerInteraction.Ignore);
        }

        public void Update(long now)
        {
            time = now;
            if (guest)
            {
                Render();
                return;
            }
            if (now < nextUpdate || session.Tracks.Count == 0) return;
            nextUpdate = now + 50;
            var manager = Singleton<AIManager>.I;
            if (!manager) return;

            active.Clear();
            batch.Clear();
            foreach (var enemy in manager.sosigs)
            {
                if (!TrySource(enemy, out var state) || !active.Add(enemy)) continue;
                Capture(enemy, state);
                if (!past.TryGetValue(state, out var motion)) past.Add(state, motion = new Motion(EnemyTrack.Things));
                EnemyTrack.Fill(then, state);
                if (motion.Add(now) is { } place) System.Array.Copy(then, place, then.Length);
                if (!paces.TryGetValue(state, out var pace)) paces.Add(state, pace = new Pace(EnemyTrack.Things));
                if (pace.Due(now, then, Mark(state))) batch.Add(state);
            }
            gone.Clear();
            foreach (var actor in sources.Keys)
                if (!active.Contains(actor)) gone.Add(actor);
            foreach (var enemy in gone)
            {
                past.Remove(sources[enemy]);
                paces.Remove(sources[enemy]);
                sources.Remove(enemy);
            }
            session.PublishEnemies(batch);
            Greet(now);
        }

        private bool TrySource(Sosig enemy, out EnemySnapshot state)
        {
            state = null;
            if (!enemy || !enemy.isActiveAndEnabled || enemy.team == AIManager.Team.Friendly ||
                !enemy.body || !enemy.profile || enemy.body.links.Length != EnemySnapshot.LinkCount) return false;
            if (sources.TryGetValue(enemy, out state)) return true;
            if (!enemy.profile.SosigBody.TryGetAsset(out var body) ||
                !items.TryGetId(body, out uint bodyId)) return false;
            state = new EnemySnapshot { Id = nextId++, Body = bodyId };
            sources.Add(enemy, state);
            return true;
        }

        private void Capture(Sosig enemy, EnemySnapshot state)
        {
            state.Sequence++;
            state.Time = (uint)time;
            state.Mustard = Mathf.Max(0, enemy.body.Mustard);
            state.HeadIntegrity = enemy.body.HeadLink ? Mathf.Max(0, enemy.body.HeadLink.Integrity) : 0;
            state.Dead = enemy.Dead;
            state.Hidden = 0;
            state.Severed = 0;
            for (int i = 0; i < state.Links.Length; i++)
            {
                var link = enemy.body.links[i];
                if (!link || link.IsExploded) state.Hidden |= 1u << i;
                if (i > 0 && (!link || link.IsJointSevered)) state.Severed |= 1u << (i - 1);
                state.Links[i] = link ? PresencePlugin.Capture(link.transform) : EnemySnapshot.Identity;
            }
            int slot = 0;
            foreach (var wearable in enemy.body.wearing)
            {
                if (slot == state.Outfit.Length) break;
                if (wearable && wearable.itemDef.TryGetAsset(out var item) && items.TryGetId(item, out uint id))
                    state.Outfit[slot++] = id;
            }
            Array.Clear(state.Outfit, slot, state.Outfit.Length - slot);
            state.Weapon = state.Spare = 0;
            var bot = RaidBots.Of(enemy);
            state.Bot = bot?.Look ?? 0;
            if (bot != null)
            {
                if (bot.Figure == null || !bot.Figure.Root) return;
                state.Weapon = bot.GunId;
                state.WeaponPose = PresencePlugin.Capture(bot.Figure.Root);
                if (bot.Second == null && bot.Blade != null && bot.Blade.Root)
                {
                    state.Spare = bot.BladeId;
                    state.SparePose = PresencePlugin.Capture(bot.Blade.Root);
                    return;
                }
                if (bot.Second?.Figure == null || !bot.Second.Figure.Root) return;
                state.Spare = bot.SpareId != 0 ? bot.SpareId : bot.GunId;
                state.SparePose = PresencePlugin.Capture(bot.Second.Figure.Root);
                return;
            }
            if (!enemy.hands) return;
            var held = enemy.hands.DominantHand.Holding;
            var other = enemy.hands.NonDominantHand.Holding;
            // Shots come from the first one.
            if (!held || !held.Gun && other && other.Gun) (held, other) = (other, held);
            state.Weapon = Named(held);
            if (state.Weapon != 0) state.WeaponPose = PresencePlugin.Capture(held.transform);
            if (other == held) return;
            state.Spare = Named(other);
            if (state.Spare != 0) state.SparePose = PresencePlugin.Capture(other.transform);
        }

        // Things that were not made for enemies have no definition of that kind.
        private uint Named(SosigHoldable held)
        {
            if (!held) return 0;
            var item = held.Def ? held.Def.Item : null;
            if (!item && held.TryGetComponent<Footlong.Serialization.SerializableObjectRoot>(out var root)) item = root.ItemDef.GetAsset();
            return item && items.TryGetId(item, out uint id) ? id : 0;
        }

        private void OnShot(Vector3 position, UnityEngine.Object source)
        {
            if (!(source is SosigGun gun) || !gun.Holdable) return;
            var hand = gun.Holdable.heldBy;
            if (hand == null || !hand.hands || !hand.hands.sosig ||
                !TrySource(hand.hands.sosig, out var state)) return;
            Capture(hand.hands.sosig, state);
            var rotation = gun.Muzzle ? gun.Muzzle.rotation : gun.transform.rotation;
            state.Muzzle = new TrackedPose(position.x, position.y, position.z,
                rotation.x, rotation.y, rotation.z, rotation.w);
            state.Shots++;
            session.PublishEnemy(state);
        }

        private void Render()
        {
            expired.Clear();
            foreach (var entry in views)
                if (!session.Enemies.ContainsKey(entry.Key)) expired.Add(entry.Key);
            foreach (ulong id in expired)
            {
                views[id].Dispose();
                views.Remove(id);
            }
            double moment = session.EnemyClock.At(clock.Elapsed.TotalMilliseconds);
            foreach (var entry in session.Enemies)
            {
                var snapshot = entry.Value.Latest;
                bool fresh = false;
                if (!views.TryGetValue(entry.Key, out var view))
                {
                    if (!Heavy.Room()) continue;
                    view = new EnemyView(items, entry.Value.InitialShots, entry.Key);
                    views.Add(entry.Key, view);
                    fresh = true;
                }
                if (!entry.Value.Motion.Sample(moment, shown)) EnemyTrack.Fill(shown, snapshot);
                view.Apply(snapshot, shown);
                if (fresh && gashes.TryGetValue(entry.Key, out var old)) foreach (var gash in old) { view.Wound(gash, false); OldWounds++; }
                if (!Verified && view.Verified)
                {
                    Verified = true;
                    Debug.Log("[CoopTrial] PASS guest enemy mesh, moving links, weapon and muzzle flash");
                }
            }
        }

        public bool CaptureTrialView(Vector3 eye, string path)
        {
            foreach (var view in views.Values)
            {
                if (!view.ReadyForCapture) continue;
                view.CaptureTrialView(eye, path);
                return true;
            }
            return false;
        }

        public void Dispose()
        {
            if (guest) { EnemyPart.Report = null; session.Gashed -= OnGash; }
            else
            {
                PortGameEvents.Shot -= OnShot;
                session.StrikeReceived -= OnStrike;
                WoundRelay.Stop();
            }
            foreach (var view in views.Values) view.Dispose();
            views.Clear();
            sources.Clear();
        }
    }
}
