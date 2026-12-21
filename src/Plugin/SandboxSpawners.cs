using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.VendOS.ItemSpawner;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed class SandboxSpawners : System.IDisposable
    {
        private readonly Harmony hooks = new Harmony("org.retubed.coop.range");
        private static SandboxSpawners client;
        private readonly PoseSession session;
        private readonly CombatItems items;
        private readonly SharedItems shared;
        private readonly Dictionary<ulong, RemoteTarget> targets;
        private readonly Dictionary<uint, MonoBehaviour> devices = new Dictionary<uint, MonoBehaviour>();
        private readonly bool guest;
        public long Now;
        private static readonly System.Reflection.FieldInfo current =
            AccessTools.Field(typeof(SimpleGunSpawner_Hub), "current");

        private static uint Key(MonoBehaviour machine)
        {
            var p = machine.transform.position;
            uint hash = 2166136261;
            foreach (char c in machine.GetType().Name) hash = unchecked((hash ^ c) * 16777619);
            for (int i = 0; i < 3; i++)
                hash = unchecked((hash ^ (uint)Mathf.RoundToInt(p[i] * 100)) * 16777619);
            return hash;
        }

        public SandboxSpawners(PoseSession session, CombatItems items, SharedItems shared, bool guest,
            Dictionary<ulong, RemoteTarget> targets)
        {
            this.session = session;
            this.items = items;
            this.shared = shared;
            this.targets = targets;
            this.guest = guest;
            var machines = Object.FindObjectsByType<SimpleGunSpawner_Hub>(FindObjectsInactive.Include,
                FindObjectsSortMode.None).Cast<MonoBehaviour>().Concat(
                Object.FindObjectsByType<ItemSpawner>(FindObjectsInactive.Include, FindObjectsSortMode.None));
            foreach (var machine in machines)
            {
                var id = Key(machine);
                devices[id] = devices.ContainsKey(id) ? null : machine;
            }
            Debug.Log("[Sandbox] Range devices=" + devices.Count);
            if (!guest) { session.SpawnRequested = Spawn; return; }
            client = this;
            hooks.Patch(AccessTools.Method(typeof(SimpleGunSpawner_Hub), "CheckIfGunExists"),
                prefix: new HarmonyMethod(typeof(SandboxSpawners), nameof(HostOnly)));
            hooks.Patch(AccessTools.Method(typeof(SimpleGunSpawner_Hub), "SpawnGun"),
                prefix: new HarmonyMethod(typeof(SandboxSpawners), nameof(RequestGun)));
            hooks.Patch(AccessTools.Method(typeof(ItemItemSpawnerPage), "Spawn", new[] { typeof(int) }),
                prefix: new HarmonyMethod(typeof(SandboxSpawners), nameof(RequestVend)));
        }

        private static bool HostOnly() => client == null;

        private static bool RequestGun(SimpleGunSpawner_Hub __instance)
        {
            if (client == null) return true;
            client.Send(__instance, __instance.GunToSpawn, 1);
            return false;
        }

        private static bool RequestVend(ItemItemSpawnerPage __instance, int __0, ItemDef ____item)
        {
            if (client == null) return true;
            var app = __instance.GetComponentInParent<ItemSpawner>(true);
            if (app && app.IsCurrentApp && app.VendOS && !app.VendOS.UseResources)
                client.Send(app, ____item, __0);
            return false;
        }

        private void Send(MonoBehaviour machine, ItemDef item, int count)
        {
            if (machine.isActiveAndEnabled && item && items.TryGetId(item, out var content))
                session.RequestSpawn(Key(machine), content, count, Now);
        }

        private bool Spawn(ulong sender, PoseFrame pose, uint device, uint content, int count)
        {
            if (!targets.TryGetValue(sender, out var target) || !target.Active ||
                !devices.TryGetValue(device, out var machine) || !machine ||
                !items.TryGetValue(content, out var item) || shared.Count + count > 512) return false;
            var p = PresencePlugin.Capture(machine.transform);
            if (ItemLease.DistanceSquared(pose.Head, p) > 6.25f ||
                Mathf.Min(ItemLease.DistanceSquared(pose.LeftHand, p),
                    ItemLease.DistanceSquared(pose.RightHand, p)) > 2.25f) return false;
            if (machine is SimpleGunSpawner_Hub gun)
            {
                if (!gun.isActiveAndEnabled || count != 1 || gun.GunToSpawn != item ||
                    (int)current.GetValue(gun) >= gun.maxNumber) return false;
                gun.SpawnGun();
            }
            else if (machine is ItemSpawner app)
            {
                if (!app.VendOS || app.VendOS.UseResources || !app.VendOS.Vendo ||
                    !app.VendOS.Vendo.isActiveAndEnabled || !app.VendOS.Vendo.SpawnPosition ||
                    !item.TryGetProperty<ItemSpawnerDef>(out var def) || !app.ShouldItemBeAccessible(def)) return false;
                app.SpawnItems(item, count, obj =>
                {
                    if (obj && app && app.ShouldFillRoundContainer() && item.HasProperty<ItemRoundContainerDef>())
                        RoundContainerUtil.TryLoadRoundContainerWithDefaultRound(obj, item);
                });
            }
            else return false;
            Debug.Log($"[Sandbox] Host spawned {count} x {item.name} at {device}");
            return true;
        }

        private SimpleGunSpawner_Hub trial;
        private uint trialContent;
        private long started;
        private int baseline;
        private bool requested, done, gunTrial;

        public bool TrialPose(PoseFrame frame, out PoseFrame reach)
        {
            reach = frame;
            if (!trial || done) return false;
            var hand = PresencePlugin.Capture(trial.transform);
            var head = new TrackedPose(hand.X, hand.Y + .6f, hand.Z, 0, 0, 0, 1);
            reach = new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, hand, hand);
            return true;
        }

        public bool CheckTrial(long now)
        {
            if (done) return true;
            if (started == 0)
            {
                started = now;
                trial = devices.Values.OfType<SimpleGunSpawner_Hub>()
                    .Where(s => s.isActiveAndEnabled && s.GunToSpawn && (gunTrial ?
                        s.GunToSpawn.HasProperty<ItemFirearmDef>() : s.GunToSpawn.HasProperty<ItemRoundContainerDef>()))
                    .OrderBy(s => Key(s)).FirstOrDefault();
                if (!trial)
                {
                    if (devices.Count == 0) return done = true;
                    throw new System.Exception("Missing range spawner.");
                }
                items.TryGetId(trial.GunToSpawn, out trialContent);
            }
            int seen = shared.States().Count(s => s.Content == trialContent);
            if (now - started < 900) { baseline = seen; return false; }
            if (guest && !requested && now - started > 1600)
            {
                int before = (int)current.GetValue(trial);
                trial.SpawnGun();
                if ((int)current.GetValue(trial) != before) throw new System.Exception("Guest created local copy.");
                requested = true;
            }
            if (guest && session.SpawnAccepted == false) throw new System.Exception("Spawner request declined.");
            if (seen > baseline + 1) throw new System.Exception("Duplicate range item.");
            if (now - started < 2400 || seen != baseline + 1 || (guest && session.SpawnAccepted != true)) return false;
            Debug.Log($"[Sandbox] PASS guest {(gunTrial ? "gun" : "magazine")} spawner {baseline} -> {seen}");
            if (gunTrial) return done = true;
            gunTrial = true;
            started = 0;
            requested = false;
            return false;
        }

        public void Dispose()
        {
            if (client == this) client = null;
            session.SpawnRequested = null;
            hooks.UnpatchSelf();
        }
    }
}
