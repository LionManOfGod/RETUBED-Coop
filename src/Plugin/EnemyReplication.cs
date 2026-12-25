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
        private ulong nextId = 1;
        private long nextUpdate;
        public int Count => guest ? views.Count : sources.Count;
        public bool Verified { get; private set; }

        private readonly Dictionary<ulong, RemoteTarget> targets;
        internal IEnumerable<EnemyView> Bots => views.Values.Where(v => v.BotNumber != 0);

        public EnemyReplication(PoseSession session, bool guest, CombatItems items, Dictionary<ulong, RemoteTarget> targets)
        {
            this.targets = targets;
            this.session = session;
            this.guest = guest;
            this.items = items;
            if (guest)
            {
                EnemyPart.Items = items;
                EnemyPart.Report = session.ReportStrike;
            }
            else
            {
                PortGameEvents.Shot += OnShot;
                session.StrikeReceived += OnStrike;
            }
        }

        // Host: a guest's fist or weapon met an enemy in the guest's own game.
        private void OnStrike(ulong player, Strike strike)
        {
            if (!targets.TryGetValue(player, out var target) || !target.Active) return;
            Sosig struck = null;
            foreach (var entry in sources) if (entry.Value.Id == strike.Target) { struck = entry.Key; break; }
            if (!struck) struck = Other?.Invoke(strike.Target);
            if (!struck || !struck.body || !StrikeHost.Reaches(struck, strike, session.Tracks[player].Latest.Head))
            {
                Debug.Log($"[Coop] A guest's {strike.Kind} missed. known={(bool)struck} at=({strike.X:F2},{strike.Y:F2},{strike.Z:F2}) limb={(struck && struck.body ? struck.body.links[strike.Link].transform.position : default)}");
                return;
            }
            StrikeHost.Apply(struck, strike, target, items);
            Struck++;
        }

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

        public void Update(long now)
        {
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
                batch.Add(state);
            }
            gone.Clear();
            foreach (var actor in sources.Keys)
                if (!active.Contains(actor)) gone.Add(actor);
            foreach (var enemy in gone) sources.Remove(enemy);
            session.PublishEnemies(batch);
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
            foreach (var entry in session.Enemies)
            {
                var snapshot = entry.Value.Latest;
                if (!views.TryGetValue(entry.Key, out var view))
                {
                    view = new EnemyView(items, entry.Value.InitialShots, entry.Key);
                    views.Add(entry.Key, view);
                }
                view.Apply(snapshot);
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
            if (guest) EnemyPart.Report = null;
            else
            {
                PortGameEvents.Shot -= OnShot;
                session.StrikeReceived -= OnStrike;
            }
            foreach (var view in views.Values) view.Dispose();
            views.Clear();
            sources.Clear();
        }
    }
}
