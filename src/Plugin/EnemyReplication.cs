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
        private readonly List<Sosig> gone = new List<Sosig>();
        private readonly List<ulong> expired = new List<ulong>();
        private readonly CombatItems items;
        private ulong nextId = 1;
        private long nextUpdate;
        public int Count => guest ? views.Count : sources.Count;
        public bool Verified { get; private set; }

        public EnemyReplication(PoseSession session, bool guest, CombatItems items)
        {
            this.session = session;
            this.guest = guest;
            this.items = items;
            if (!guest) PortGameEvents.Shot += OnShot;
        }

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

            gone.Clear();
            foreach (var entry in sources)
            {
                if (!entry.Key || !entry.Key.isActiveAndEnabled || !manager.sosigs.Contains(entry.Key))
                    gone.Add(entry.Key);
            }
            foreach (var enemy in gone) sources.Remove(enemy);

            foreach (var enemy in manager.sosigs)
            {
                if (!enemy || !enemy.isActiveAndEnabled || enemy.team == AIManager.Team.Friendly ||
                    !enemy.body || !enemy.profile || enemy.body.links.Length != EnemySnapshot.LinkCount) continue;
                if (!sources.TryGetValue(enemy, out var state))
                {
                    if (sources.Count >= PoseSession.MaxEnemies ||
                        !enemy.profile.SosigBody.TryGetAsset(out var body) ||
                        !items.TryGetId(body, out uint bodyId)) continue;
                    state = new EnemySnapshot { Id = nextId++, Body = bodyId };
                    sources.Add(enemy, state);
                }
                Capture(enemy, state);
                session.PublishEnemy(state);
            }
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
            state.Weapon = 0;
            if (!enemy.hands) return;
            var held = enemy.hands.DominantHand.Holding;
            if (!held || !held.Gun) held = enemy.hands.NonDominantHand.Holding;
            if (held && held.Gun && held.Def && held.Def.Item && items.TryGetId(held.Def.Item, out uint weapon))
            {
                state.Weapon = weapon;
                state.WeaponPose = PresencePlugin.Capture(held.transform);
            }
        }

        private void OnShot(Vector3 position, UnityEngine.Object source)
        {
            if (!(source is SosigGun gun) || !gun.Holdable) return;
            var hand = gun.Holdable.heldBy;
            if (hand == null || !hand.hands || !hand.hands.sosig ||
                !sources.TryGetValue(hand.hands.sosig, out var state)) return;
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
                    view = new EnemyView(items, entry.Value.InitialShots);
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
            if (!guest) PortGameEvents.Shot -= OnShot;
            foreach (var view in views.Values) view.Dispose();
            views.Clear();
            sources.Clear();
        }
    }
}
