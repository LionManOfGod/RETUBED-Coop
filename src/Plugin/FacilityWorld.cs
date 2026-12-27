using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.PCG;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Alarms, fuses, laser grids, breakable props, wall machines and nanite growth exist on every
    // computer, but only the host decides what happens to them. A guest asks for
    // each change and shows it once the host's snapshot has it.
    internal sealed partial class FacilityWorld : IDisposable
    {
        private static readonly System.Reflection.MethodInfo pullFuse = AccessTools.Method(typeof(SecurityNode),"RemoveFuse");
        private static readonly AccessTools.FieldRef<SecurityNodeBase,bool> power = AccessTools.FieldRefAccess<SecurityNodeBase,bool>("localPowered");
        private static readonly AccessTools.FieldRef<LaserGrid,float> gridShock = AccessTools.FieldRefAccess<LaserGrid,float>("_EMPedTimer");
        private static readonly AccessTools.FieldRef<SecuritySystem,bool> dispatch = AccessTools.FieldRefAccess<SecuritySystem,bool>("dispatchSosigsOnAlert");
        private static readonly AccessTools.FieldRef<SecuritySystem,float> alertStarted = AccessTools.FieldRefAccess<SecuritySystem,float>("lastAlertStartTime");
        private static readonly System.Reflection.MethodInfo setAlertTimer = AccessTools.PropertySetter(typeof(SecuritySystem),"AlertTimer");
        private const long Patience = 1500, Resend = 100, AlarmWindow = 700;

        private readonly Harmony patch = new Harmony("lionmanofgod.coop.world");
        private readonly SecurityNode[] fuses;
        private readonly BreakableProp[] props;
        private readonly NaniteCube[] cubes;
        private readonly SimpleDestructible[] machines;
        private readonly LaserGrid[] grids;
        private readonly Dictionary<Object,int> index = new Dictionary<Object,int>();
        private readonly HashSet<SecurityNode> pulled = new HashSet<SecurityNode>();
        private readonly Dictionary<int,long> wanted = new Dictionary<int,long>();
        private readonly List<int> asking = new List<int>();
        private readonly WorldSnapshot state = new WorldSnapshot();
        private readonly uint signature;
        private static FacilityWorld active;
        private PoseSession session;
        private SharedItems shared;
        private Dictionary<ulong,RemoteTarget> targets;
        private bool guest, applying, received, mismatched;
        private long now, nextSend, nextAsk, alarmUntil;
        private uint alarmToken;

        private int PropStart => fuses.Length;
        private int CubeStart => PropStart + props.Length;
        private int MachineStart => CubeStart + cubes.Length;
        private int GridStart => MachineStart + machines.Length;
        private int FlagCount => LidStart + lids.Length;

        private static T[] Fixed<T>() where T : Component =>
            Object.FindObjectsByType<T>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                .Where(o => !o.GetComponentInParent<Throwable>(true) && !o.GetComponentInParent<Sosig>(true) &&
                    !o.GetComponentInParent<Weenie>(true) && !o.GetComponentInParent<Player>(true))
                .Select(o => (Item: o, Place: Place(o.transform), At: o.transform.position))
                .OrderBy(o => o.Place.Room.x).ThenBy(o => o.Place.Room.y).ThenBy(o => o.Place.Room.z)
                .ThenBy(o => o.Place.Names,StringComparer.Ordinal).ThenBy(o => o.Place.Order,StringComparer.Ordinal)
                .ThenBy(o => o.At.x).ThenBy(o => o.At.y).ThenBy(o => o.At.z).ThenBy(o => o.Item.transform.eulerAngles.y)
                .Select(o => o.Item).ToArray();

        // Which room something is in and what it hangs on. Some hardware moves from the first moment, so where it
        // stands right now is not the same on two PCs, and one such part used to cost a guest everything in here.
        private static (Vector3Int Room, string Names, string Order) Place(Transform item)
        {
            var room = item.GetComponentInParent<RoomInstance>(true);
            var root = room ? room.transform : null;
            var names = new List<string>();
            var order = new List<string>();
            for (var at = item; at && at != root; at = at.parent)
            {
                names.Add(at.name);
                order.Add(at.parent ? at.GetSiblingIndex().ToString("D5") : "");
            }
            names.Reverse();
            order.Reverse();
            return (root ? Vector3Int.RoundToInt(root.position * 2) : default,string.Join("/",names),string.Join("/",order));
        }

        // Built with the layout check, before anything can move or break.
        internal FacilityWorld()
        {
            fuses = Fixed<SecurityNode>();
            props = Fixed<BreakableProp>();
            cubes = Fixed<NaniteCube>();
            machines = Fixed<SimpleDestructible>();
            grids = Fixed<LaserGrid>();
            lids = Fixed<ContainerHingedLid>();
            lidOpen = new bool[lids.Length];
            lidRest = lids.Select(l => lidHinge(l) ? lidHinge(l).transform.localRotation : Quaternion.identity).ToArray();
            turrets = Fixed<TurretFloorCeiling>().Take(WorldSnapshot.MaxTurrets).Select(t => new Turret { Unit = t }).ToArray();
            uint hash = 2166136261;
            var parts = new List<uint>();
            void Mix(int value) => hash = unchecked((hash ^ (uint)value) * 16777619);
            foreach (var group in new Component[][] { fuses, props, cubes, machines, grids, turrets.Select(t => (Component)t.Unit).ToArray() })
            {
                Mix(group.Length);
                foreach (var item in group)
                {
                    var (room, names, _) = Place(item.transform);
                    Mix(room.x);
                    Mix(room.y);
                    Mix(room.z);
                    foreach (char c in names) Mix(c);
                }
                parts.Add(hash);
            }
            // A lid can settle a little before the check, so only the count is compared.
            Mix(lids.Length);
            signature = hash;
            int next = 0;
            foreach (var node in fuses) index[node] = next++;
            foreach (var prop in props) index[prop] = next++;
            foreach (var cube in cubes) index[cube] = next++;
            foreach (var machine in machines) index[machine] = next++;
            for (int i = 0; i < turrets.Length; i++) turretIndex[turrets[i].Unit] = turrets[i];
            Debug.Log($"[World] fuses={fuses.Length} breakables={props.Length} growth={cubes.Length} machines={machines.Length} lasers={grids.Length} turrets={turrets.Length} lids={lids.Length} signature={signature:X8} parts={string.Join("/",parts.Select(p => p.ToString("X8")))}");
        }

        internal void Start(PoseSession network, bool isGuest, Dictionary<ulong,RemoteTarget> peers, SharedItems items, bool smoke)
        {
            if (network.Sandbox || LidClose + lids.Length > WorldSnapshot.MaxFlags) return;
            session = network;
            guest = isGuest;
            targets = peers;
            shared = items;
            active = this;
            alarmToken = (uint)Environment.TickCount | 1;
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(FacilityWorld),name);
            if (guest)
            {
                patch.Patch(AccessTools.Method(typeof(SecuritySystem),nameof(SecuritySystem.Alert)),prefix:Hook(nameof(AskAlarm)));
                patch.Patch(pullFuse,prefix:Hook(nameof(AskFuse)));
                patch.Patch(AccessTools.Method(typeof(BreakableProp),nameof(BreakableProp.Break)),prefix:Hook(nameof(AskBreak)));
                patch.Patch(AccessTools.Method(typeof(NaniteCube),nameof(NaniteCube.Shatter)),prefix:Hook(nameof(AskBreak)));
                patch.Patch(AccessTools.Method(typeof(SimpleDestructible),nameof(SimpleDestructible.Destruct)),prefix:Hook(nameof(AskBreak)));
                var system = Singleton<SecuritySystem>.I;
                // Responders are the host's enemies and arrive with the others.
                if (system) dispatch(system) = false;
                session.WorldReceived += Apply;
            }
            else session.WorldRequested += Handle;
            PatchTurrets(Hook);
            StartTrial(smoke);
        }

        // Guests run the native trigger, then wait for the host.
        private static bool Deciding => active != null && active.session != null && active.session.Playing &&
            !active.applying && !active.mismatched;

        private static bool AskAlarm()
        {
            if (!Deciding) return true;
            if (active.now >= active.alarmUntil)
            {
                active.alarmToken += 2;
                active.alarmUntil = active.now + AlarmWindow;
                active.nextAsk = 0;
            }
            return false;
        }

        private static bool AskFuse(SecurityNode __instance) => !Deciding || !active.Ask(__instance);
        private static bool AskBreak(MonoBehaviour __instance) => !Deciding || !active.Ask(__instance);

        private bool Ask(Object item)
        {
            if (!index.TryGetValue(item,out int id)) return false;
            if (!wanted.ContainsKey(id))
            {
                wanted[id] = now + Patience;
                nextAsk = 0;
            }
            return true;
        }

        private void Handle(ulong player, int id, PoseFrame frame)
        {
            if (!targets.TryGetValue(player,out var target) || !target.Active) return;
            if (id < 0)
            {
                var system = Singleton<SecuritySystem>.I;
                if (system) system.Alert(new Vector3(frame.Head.X,frame.Head.Y,frame.Head.Z));
            }
            else if (id < PropStart)
            {
                var node = fuses[id];
                if (!node || !power(node)) return;
                Pull(node);
                if (Singleton<AIManager>.I) Singleton<AIManager>.I.IllegalEventVisual(node.transform.position,target.Id);
            }
            else if (id < CubeStart) { if (props[id-PropStart]) props[id-PropStart].Break(); }
            else if (id >= MachineStart && id < GridStart) { if (machines[id-MachineStart]) machines[id-MachineStart].Destruct(Vector3.up,1); }
            else if (id < MachineStart)
            {
                var cube = cubes[id-CubeStart];
                if (!cube || cube.IsShattered) return;
                cube.Shatter();
                if (cube.shatterCubesAroundIt) cube.ShatterAround();
            }
            else if (id >= LidStart && id < LidClose) SetLid(id-LidStart,true);
            else if (id >= LidClose && id < LidClose+lids.Length) SetLid(id-LidClose,false);
            nextSend = 0;
        }

        private static Interactable Fuse(SecurityNode node) => node.GetComponentInChildren<Interactable>(true);

        private static void Pull(SecurityNode node)
        {
            var fuse = Fuse(node);
            if (fuse) pullFuse.Invoke(node,new object[] { null, null, fuse });
            else if (power(node))
            {
                power(node) = false;
                node.onStateChange?.Invoke();
            }
        }

        // The loose fuse becomes one of the host's shared items.
        private void ShareFuse(SecurityNode node)
        {
            if (pulled.Contains(node)) return;
            var fuse = Fuse(node);
            if (!fuse) { if (!guest) pulled.Add(node); return; }
            if (!fuse.gameObject.activeSelf) return;
            if (!guest) pulled.Add(node);
            else if (fuse.IsBeingHeld) fuse.ForceDrop();
            shared.BindLoot(fuse);
        }

        private bool Broken(int id) =>
            id < PropStart ? !fuses[id] || !power(fuses[id]) :
            id < CubeStart ? !props[id-PropStart] || props[id-PropStart].Broken :
            id < MachineStart ? !cubes[id-CubeStart] || cubes[id-CubeStart].IsShattered :
            id < GridStart ? !machines[id-MachineStart] :
            id < LidStart ? grids[id-GridStart] && gridShock(grids[id-GridStart]) > 0 : lidOpen[id-LidStart];

        private void Publish()
        {
            for (int i = 0; i < fuses.Length; i++) if (fuses[i] && !power(fuses[i])) ShareFuse(fuses[i]);
            state.Signature = signature;
            state.FlagCount = FlagCount;
            for (int i = 0; i < state.FlagCount; i++) state[i] = Broken(i);
            var system = Singleton<SecuritySystem>.I;
            state.Alarm = system && SecuritySystem.AlertActive ? Mathf.Clamp(system.AlertTimer,.1f,600) : 0;
            bool busy = CaptureTurrets();
            CaptureStorms();
            session.PublishWorld(state);
            nextSend = now + (busy ? 50 : 100);
        }

        private void Apply(WorldSnapshot latest)
        {
            if (latest.Signature != signature || latest.FlagCount != FlagCount || latest.TurretCount != turrets.Length)
            {
                if (!mismatched) Debug.LogWarning($"[World] Host hardware differs: {latest.Signature:X8}/{signature:X8}");
                mismatched = true;
                return;
            }
            received = true;
            applying = true;
            try
            {
                for (int i = 0; i < GridStart; i++)
                {
                    if (!latest[i]) continue;
                    wanted.Remove(i);
                    if (i < PropStart)
                    {
                        if (!fuses[i]) continue;
                        if (power(fuses[i])) Pull(fuses[i]);
                        ShareFuse(fuses[i]);
                    }
                    else if (Broken(i)) continue;
                    else if (i < CubeStart) props[i-PropStart].Break();
                    else if (i < MachineStart) cubes[i-CubeStart].Shatter();
                    else
                    {
                        // The host's blast already arrives with the other explosions.
                        machines[i-MachineStart].SpawnOnDestroy_Objects.Clear();
                        machines[i-MachineStart].SpawnOnDestroy_Points.Clear();
                        machines[i-MachineStart].Destruct(Vector3.up,1);
                    }
                }
                for (int i = 0; i < grids.Length; i++)
                {
                    if (!latest[GridStart+i] || !grids[i]) continue;
                    if (gridShock(grids[i]) > 0) gridShock(grids[i]) = .6f;
                    else grids[i].EMPHit(2.4f);
                }
                ReceiveLids(latest);
                ApplyAlarm(latest.Alarm);
                ReceiveTurrets(latest);
                ReceiveStorms(latest);
            }
            finally { applying = false; }
        }

        private void ApplyAlarm(float seconds)
        {
            var system = Singleton<SecuritySystem>.I;
            if (!system) return;
            if (seconds > 0)
            {
                if (!SecuritySystem.AlertActive)
                {
                    alertStarted(system) = -100;
                    system.Alert(null);
                }
                // Stay on a little past the host's clock so only its snapshot ends the alarm.
                setAlertTimer.Invoke(system,new object[] { seconds + 1 });
            }
            else if (SecuritySystem.AlertActive) system.CancelAlert();
        }

        internal void Update(long time)
        {
            now = time;
            if (session == null || !session.Playing || session.Returning) return;
            if (!guest || received && !mismatched) UpdateLids();
            if (!guest)
            {
                if (now >= nextSend) Publish();
            }
            else
            {
                UpdateStorms();
                AskHost();
            }
            UpdateTrial();
        }

        private void AskHost()
        {
            if (now < nextAsk || wanted.Count == 0 && now >= alarmUntil) return;
            nextAsk = now + Resend;
            asking.Clear();
            foreach (var pair in wanted) if (pair.Value > now) asking.Add(pair.Key);
            if (asking.Count != wanted.Count)
                foreach (int id in wanted.Where(p => p.Value <= now).Select(p => p.Key).ToArray()) wanted.Remove(id);
            session.RequestWorld(asking,now < alarmUntil ? alarmToken : 0);
        }

        public void Dispose()
        {
            if (session == null) return;
            session.WorldReceived -= Apply;
            session.WorldRequested -= Handle;
            if (active == this) active = null;
            patch.UnpatchSelf();
            StopStorms();
            session = null;
        }
    }
}
