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
        private readonly Harmony hooks = new Harmony("lionmanofgod.coop.range");
        private static SandboxSpawners client;
        private readonly PoseSession session;
        private readonly CombatItems items;
        private readonly SharedItems shared;
        private readonly Dictionary<ulong, RemoteTarget> targets;
        private readonly Dictionary<uint, MonoBehaviour> devices = new Dictionary<uint, MonoBehaviour>();
        private readonly bool guest;
        private long Now, nextVend;
        private readonly Queue<(ItemSpawner App, Vendo Shelf, ItemDef Item)> orders =
            new Queue<(ItemSpawner, Vendo, ItemDef)>();

        public void Update(long now)
        {
            Now = now;
            if (orders.Count == 0 || now < nextVend) return;
            var order = orders.Dequeue();
            if (!order.App || !order.Shelf || !order.Shelf.isActiveAndEnabled || !order.Shelf.SpawnPosition) return;
            var item = order.Item;
            var outlet = order.Shelf.SpawnPosition;
            var up = item.SpawnUpAxis.AsVector();
            var forward = item.ViewAxis.AsVector();
            var rotation = outlet.rotation * (Mathf.Abs(Vector3.Dot(up, forward)) > .999999f ?
                item.SpawnUpAxis.AsRotation() : Quaternion.LookRotation(forward, up));
            var obj = Items.SpawnItem(item, outlet.position + Random.insideUnitSphere * .05f -
                rotation * item.Bounds.center, rotation);
            if (obj && order.App.ShouldFillRoundContainer() && item.HasProperty<ItemRoundContainerDef>())
                RoundContainerUtil.TryLoadRoundContainerWithDefaultRound(obj, item);
            order.Shelf.shouldSpawnShelfExtend.Set(2f);
            nextVend = now + 125;
        }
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
                !items.TryGetValue(content, out var item) || shared.Count + orders.Count + count > 512) return false;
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
                var shelf = app.GetComponentInParent<Vendo>(true);
                if (!shelf || !shelf.isActiveAndEnabled || !shelf.SpawnPosition ||
                    !item.TryGetProperty<ItemSpawnerDef>(out var def) || !FreeRangeItem(app, def) ||
                    (count == 8 && (!item.HasProperty<ItemRoundDef>() || !item.HasProperty<ItemVendableDef>()))) return false;
                if (orders.Count + count > 32) return false;
                if (orders.Count == 0) nextVend = System.Math.Max(nextVend, Now + 300);
                shelf.shouldSpawnShelfExtend.Set(2f);
                for (int i = 0; i < count; i++) orders.Enqueue((app, shelf, item));
            }
            else return false;
            Debug.Log($"[Sandbox] Host accepted {count} x {item.name} at {device}");
            return true;
        }

        private static bool FreeRangeItem(ItemSpawner app, ItemSpawnerDef def)
        {
            if (app.VendOS) return app.Unlocked && !app.VendOS.UseResources && app.ShouldItemBeAccessible(def);
            // A sleeping screen has no App.VendOS yet. Read its serialized mode and unlock lists.
            var os = app.GetComponentInParent<Footlong.VendOS.VendOS>(true);
            if (!os || def.IsHidden || !SceneSettings.Current) return false;
            var mode = SceneSettings.Current.GameModeDef;
            bool Free(string field) =>
                ((List<GameModeDef>)AccessTools.Field(os.GetType(), field).GetValue(os)).Contains(mode);
            if (!Free("_sandboxModeDefs") && !Free("_challengeModeDefs")) return false;
            var type = typeof(Footlong.VendOS.App);
            return !(bool)AccessTools.Field(type, "_disabledByDefault").GetValue(app) ||
                ((List<GameModeDef>)AccessTools.Field(type, "_unlockedGameModeDefinitions").GetValue(app)).Contains(mode) ||
                ((List<SceneDef>)AccessTools.Field(type, "_unlockedSceneDefinitions").GetValue(app)).Contains(SceneSettings.Current.SceneDef);
        }

        private SimpleGunSpawner_Hub trial;
        private ItemSpawner vendor;
        private bool vending, batch, pageOpened;

        private void OpenVendor()
        {
            vendor = devices.Values.OfType<ItemSpawner>().Single();
            var os = vendor.GetComponentInParent<Footlong.VendOS.VendOS>(true);
            Debug.Log($"[Sandbox] Vending guest={guest} screen active={os.isActiveAndEnabled}");
            if (guest) os.gameObject.SetActive(true);
            var item = items.TrialItem(batch ? "extref://footlong.base/Round_45ACP_FMJ_M1911" :
                "extref://footlong.base/M1911A1_7rd_Magazine");
            if (!item.HasProperty<ItemSpawnerDef>() || !items.TryGetId(item, out trialContent))
                throw new System.Exception("Trial item missing from VendOS");
        }

        private void PressVendor()
        {
            var page = vendor.GetComponentInChildren<ItemItemSpawnerPage>(true);
            var button = (UnityEngine.UI.Button)AccessTools.Field(typeof(ItemItemSpawnerPage), batch ? "_spawnEightButton" : "_spawnButton").GetValue(page);
            Debug.Log($"[Sandbox] Vending button active={button.isActiveAndEnabled} page={page.isActiveAndEnabled}");
            if (!button.isActiveAndEnabled || !vendor.IsCurrentApp) throw new System.Exception("Inactive vending button");
            button.onClick.Invoke();
        }
        private uint trialContent;
        private long started;
        private int baseline;
        private int LocalCopies() => Object.FindObjectsByType<Footlong.Serialization.SerializableObjectRoot>(
            FindObjectsSortMode.None).Count(root => root.ItemDef.GetAsset() == items[trialContent]);
        private int localBefore;
        private bool requested, done, gunTrial;

        public bool TrialPose(PoseFrame frame, out PoseFrame reach)
        {
            reach = frame;
            if (!trial || done || (vending && !vendor)) return false;
            var hand = PresencePlugin.Capture(vending ? vendor.transform : trial.transform);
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
                if (vending) OpenVendor();
                else trial = devices.Values.OfType<SimpleGunSpawner_Hub>()
                    .Where(s => s.isActiveAndEnabled && s.GunToSpawn && (gunTrial ?
                        s.GunToSpawn.HasProperty<ItemFirearmDef>() : s.GunToSpawn.HasProperty<ItemRoundContainerDef>()))
                    .OrderBy(s => Key(s)).FirstOrDefault();
                if (!trial)
                {
                    if (devices.Count == 0) return done = true;
                    throw new System.Exception("Missing range spawner.");
                }
                if (!vending) items.TryGetId(trial.GunToSpawn, out trialContent);
            }
            if (guest && vending && now - started > 400 && !pageOpened)
            {
                if (!vendor.VendOS || !vendor.VendOS.CurrentApp)
                    throw new System.Exception("VendOS failed to initialize");
                items[trialContent].TryGetProperty<ItemSpawnerDef>(out var def);
                Debug.Log($"[Sandbox] Vending unlocked={vendor.Unlocked} resources={vendor.VendOS.UseResources}");
                vendor.VendOS.NavigateAppState(vendor, new ItemSpawner.ArmoryAppState(null, def));
                pageOpened = true;
            }
            int seen = shared.States().Count(s => s.Content == trialContent);
            if (now - started < 900) { baseline = seen; return false; }
            if (guest && !requested && now - started > 1600)
            {
                int before = (int)current.GetValue(trial);
                if (vending)
                {
                    localBefore = LocalCopies();
                    PressVendor();
                }
                else trial.SpawnGun();
                if ((int)current.GetValue(trial) != before) throw new System.Exception("Guest created local copy.");
                requested = true;
            }
            if (guest && session.SpawnAccepted == false) throw new System.Exception("Spawner request declined.");
            int expected = baseline + (batch ? 8 : 1);
            if (seen > expected) throw new System.Exception("Duplicate range item.");
            if (now - started < 2400 || seen != expected || (guest && session.SpawnAccepted != true)) return false;
            if (vending && guest && LocalCopies() != localBefore)
                throw new System.Exception("Guest made a local vending copy.");
            if (vending && !guest && vendor.GetComponentInParent<Footlong.VendOS.VendOS>(true).isActiveAndEnabled)
                throw new System.Exception("Guest opened the host's vending screen.");
            string label = batch ? "round batch" : vending ? "vending" : gunTrial ? "gun" : "magazine";
            var ids = shared.States().Where(s => s.Content == trialContent).Select(s => s.Id).OrderBy(id => id);
            Debug.Log($"[Sandbox] PASS guest {label} spawner {baseline} -> {seen} ids={string.Join(",", ids)}");
            if (batch) return done = true;
            batch = vending;
            pageOpened = false;
            vending = gunTrial;
            gunTrial = true;
            started = 0;
            requested = false;
            return false;
        }

        public void Dispose()
        {
            if (client == this) client = null;
            orders.Clear();
            session.SpawnRequested = null;
            hooks.UnpatchSelf();
        }
    }
}
