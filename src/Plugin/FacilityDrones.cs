using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class FacilityDrones : IDisposable
    {
        private static readonly System.Reflection.FieldInfo definition = AccessTools.Field(typeof(Weenie), "_weenieItemDef");
        private static readonly System.Reflection.FieldInfo navigation = AccessTools.Field(typeof(Weenie), "_navTargetTransform");
        private static readonly System.Reflection.FieldInfo explosion = AccessTools.Field(typeof(Weenie), "_smallExplosionVFXAsset");
        private static readonly System.Reflection.FieldInfo load = AccessTools.Field(typeof(VisualEffectDef), "_effectLoadRequest");
        private static readonly List<(Weenie Unit,IContentLoadRequest<GameObject> Request)> deferred = new();
        private static PoseSession campaign;
        private static bool client;
        private static FacilityDrones active;
        private readonly PoseSession session;
        private readonly CombatItems items;
        private readonly bool guest;
        private readonly Dictionary<Weenie,(uint Id,uint Content)> sources = new();
        private readonly List<Weenie> gone = new();
        private readonly Dictionary<uint,View> views = new();
        private readonly List<uint> expired = new();
        private uint nextId;
        private long nextSend;

        // Both native generation and Shuffle assign the team after SpawnItem
        // returns. Start is the first point with that team, before AI registration.
        internal static void Install(Harmony patch, PoseSession session, bool guest)
        {
            campaign = session;
            client = guest;
            patch.Patch(AccessTools.Method(typeof(Weenie),"Start"),
                prefix:new HarmonyMethod(typeof(FacilityDrones),nameof(BeforeStart)));
        }

        internal static void Uninstall(PoseSession session)
        {
            if (campaign != session) return;
            DrainRetired();
            // Any remaining inactive roots belong to the departing scene.
            deferred.Clear();
            campaign = null;
        }

        private static ItemDef Enemy(Weenie unit)
        {
            if (!unit || unit.team == AIManager.Team.Friendly || unit.IsDestroyed ||
                unit.GetComponentInParent<Player>() || unit.GetComponentInParent<Storable>() ||
                unit.GetComponentInParent<Interactable>()) return null;
            var reference = (ExternalReference<ItemDef>)definition.GetValue(unit);
            return reference.TryGetAsset(out var def) && def && def.HasProperty<ItemWeenieDef>() ? def : null;
        }

        private static bool BeforeStart(Weenie __instance)
        {
            if (campaign == null || !campaign.CampaignSeed.HasValue || campaign.Sandbox || campaign.Returning ||
                !Object.FindFirstObjectByType<Facility>()) return true;
            var def = Enemy(__instance);
            if (!def) return true;
            if (!client)
            {
                if (active?.session == campaign) active.Register(__instance,def);
                return true;
            }
            RetireNative(__instance);
            return false;
        }

        private static void RetireNative(Weenie unit)
        {
            // Awake detaches the navigation target. Plain teardown avoids the
            // combat destruction path, its explosion, drops and scoring events.
            var target = navigation.GetValue(unit) as Transform;
            if (target && target != unit.transform && !target.parent) Object.Destroy(target.gameObject);
            unit.gameObject.SetActive(false);
            // Awake starts an asynchronous load. Native OnDestroy releases
            // the effect's last handle, which may not yet exist during generation.
            var effect = explosion.GetValue(unit) as VisualEffectDef;
            if (effect && load.GetValue(effect) is IContentLoadRequest<GameObject> request && !request.Completed)
            {
                deferred.Add((unit,request));
                return;
            }
            Object.Destroy(unit.gameObject);
        }

        private static void DrainRetired()
        {
            for (int i = deferred.Count-1; i >= 0; --i)
            {
                var entry = deferred[i];
                if (entry.Unit && !entry.Request.Completed) continue;
                deferred.RemoveAt(i);
                if (entry.Unit) Object.Destroy(entry.Unit.gameObject);
            }
        }

        internal FacilityDrones(PoseSession session, bool guest, CombatItems items, Harmony patch, bool smoke)
        {
            this.session = session;
            this.items = items;
            this.guest = guest;
            if (patch != null && campaign != session) Install(patch,session,guest);
            active = this;
            trial = smoke && session.StageNumber == 0 &&
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_DRONE") == "1";
            fireTrial = trial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_DRONE_FIRE") == "1";
            if (trial) nextId = 1;
            if (guest) session.DroneReceived += Receive;
            // Catch actors which finished generation before the host accepted
            // the layout. Later encounters enter through BeforeStart.
            foreach (var unit in Object.FindObjectsByType<Weenie>(FindObjectsSortMode.None))
            {
                var def = Enemy(unit);
                if (!def) continue;
                if (guest) RetireNative(unit);
                else Register(unit,def);
            }
        }

        private void Register(Weenie unit, ItemDef def)
        {
            if (sources.ContainsKey(unit) || !items.TryGetId(def,out uint content)) return;
            uint id = trial && unit == trialUnit ? 1u : ++nextId;
            sources.Add(unit,(id,content));
        }

        private readonly Dictionary<uint,Pace> paces = new Dictionary<uint,Pace>();
        private readonly TrackedPose[] place = new TrackedPose[1];
        private readonly Dictionary<uint,long> sentAt = new Dictionary<uint,long>();
        // Nobody sees the small steps of a drone that is far from every guest.
        private long Every(TrackedPose at)
        {
            float near = float.PositiveInfinity;
            foreach (var track in session.Tracks.Values) near = System.Math.Min(near,ItemLease.DistanceSquared(track.Latest.Head,at));
            return near < 25*25 ? 0 : near < 50*50 ? 95 : 245;
        }

        internal void Update(long now)
        {
            DrainRetired();
            if (!session.Playing || session.Sandbox || session.Returning) return;
            if (trial && !Verified) UpdateTrial(now);
            if (guest)
            {
                expired.Clear();
                foreach (var pair in views)
                {
                    var view = pair.Value;
                    if (view.Fresh) { view.Seen = now; view.Fresh = false; }
                    if (now-view.Seen >= 1500) expired.Add(pair.Key);
                    else PresencePlugin.Move(view.Root.transform,view.Pose,1-Mathf.Exp(-Time.unscaledDeltaTime*25));
                }
                foreach (uint id in expired) RemoveView(id);
                ShowBeams();
                return;
            }
            if (now < nextSend) return;
            nextSend = now+50;
            gone.Clear();
            foreach (var pair in sources)
            {
                var unit = pair.Key;
                if (!unit || unit.IsDestroyed || unit.team == AIManager.Team.Friendly)
                {
                    session.PublishDrone(pair.Value.Id,0,EnemySnapshot.Identity);
                    gone.Add(unit);
                    continue;
                }
                // Start runs once. A disabled actor may return with the same
                // identity, so let its view expire without a terminal receipt.
                if (!unit.isActiveAndEnabled) continue;
                place[0] = PresencePlugin.Capture(unit.transform);
                if (sentAt.TryGetValue(pair.Value.Id,out long before) && now-before < Every(place[0])) continue;
                if (!paces.TryGetValue(pair.Value.Id,out var pace)) paces.Add(pair.Value.Id,pace = new Pace(1));
                if (!pace.Due(now,place,0)) continue;
                sentAt[pair.Value.Id] = now;
                session.PublishDrone(pair.Value.Id,pair.Value.Content,place[0]);
            }
            foreach (var unit in gone) sources.Remove(unit);
            TellBeams();
        }

        private sealed class View : IDisposable
        {
            internal ObjectHandle<GameObject> Handle;
            internal GameObject Root;
            internal TrackedPose Pose;
            internal long Seen;
            internal bool Fresh;
            public void Dispose()
            {
                if (Root) { Root.SetActive(false); Object.Destroy(Root); }
                Handle?.Release();
            }
        }

        private void Receive(uint id, uint content, TrackedPose pose)
        {
            if (content == 0)
            {
                if (trial && id == 1) trialRetired = true;
                RemoveView(id);
                return;
            }
            if (!views.TryGetValue(id,out var view))
            {
                if (!items.TryGetValue(content,out var def) || !def.HasProperty<ItemWeenieDef>()) return;
                view = new View();
                try
                {
                    view.Handle = def.Prefab.GetHandle();
                    var prefab = view.Handle.Object;
                    if (!prefab || !prefab.GetComponent<Weenie>()) return;
                    view.Root = new GameObject("Co-op drone " + id);
                    if (EnemyView.AddRigidMeshes(prefab.transform,view.Root.transform) == 0) return;
                    PresencePlugin.Move(view.Root.transform,pose,1);
                    views.Add(id,view);
                }
                finally { if (!views.ContainsKey(id)) view.Dispose(); }
            }
            view.Pose = pose;
            view.Fresh = true;
        }

        private void RemoveView(uint id)
        {
            if (!views.TryGetValue(id,out var view)) return;
            views.Remove(id);
            view.Dispose();
        }

        public void Dispose()
        {
            if (active == this) active = null;
            if (guest) session.DroneReceived -= Receive;
            StopBeams();
            foreach (var view in views.Values) view.Dispose();
            views.Clear();
            sources.Clear();
            ReleasePistol();
            if (trialUnit) RetireNative(trialUnit);
        }
    }
}
