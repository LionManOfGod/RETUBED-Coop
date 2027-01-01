using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using Footlong.VendOS.RecyclR;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Terminal = Footlong.VendOS.VendOS;

namespace RetubedCoop
{
    // Facility machines only. Hub VendOS and pneumatic containers remain local.
    internal sealed class LevelRecycler : IDisposable
    {
        private sealed class Station
        {
            public uint Id, Status;
            public RecyclR App;
            public Terminal Terminal => App.VendOS;
            public Vendo Machine => Terminal.Vendo;
            public long OpenAt;
        }

        private readonly PrivateExtraction extraction;
        private readonly FieldStock fieldStock;
        internal SquadStock Stock { get; private set; }
        internal uint AnyId => fixture?.Id ?? 0;
        internal Terminal AnyTerminal => fixture?.Terminal;
        internal PrivateExtraction ExtractorTrial => extraction;
        internal bool IsPreview(Interactable item) => extraction.IsPreview(item);
        internal static bool PreviewSeeds(Storable stored, HashSet<int> seeds) =>
            active != null && active.guest && active.extraction.PreviewSeeds(stored,seeds);
        internal static bool IsActivePreview(Interactable item) => item && active != null && active.guest &&
            (active.IsPreview(item) || active.IsPreview(SharedItems.Primary(item)));
        private bool lifted;
        private static LevelRecycler active;
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.recycler");
        private readonly Dictionary<uint, Station> stations = new Dictionary<uint, Station>();
        private readonly Dictionary<Terminal, Station> terminals = new Dictionary<Terminal, Station>();
        private readonly HashSet<ItemDef> modules = new HashSet<ItemDef>();
        private readonly PoseSession session;
        private readonly SharedItems shared;
        private readonly Dictionary<ulong, RemoteTarget> targets;
        private readonly bool guest, trial;
        private long now, nextSend, started, completed;
        private Station fixture;
        private bool requested, moved, recycling;
        private uint content;
        private long nextOpen;
        private uint pack, firstPack;
        private readonly CombatItems items;
        public bool Verified { get; private set; }

        // Freeze the local grid copy after assembly, until its host-owned
        // counterpart returns to play. A preview must never take personal gear
        // with it into teardown or become part of a native saved weapon.
        private static bool Preview(Component part) => active != null && active.guest && part &&
            active.IsPreview(part.GetComponentInParent<Interactable>(true));

        private static bool CanAttach(Attachment __instance,AttachmentMount __0) =>
            !Preview(__instance) && !Preview(__0 ? __0.virtualRigidbody : null);

        private static bool CanInsertMagazine(MagazineWell __instance,Magazine __0) =>
            !Preview(__0) && !Preview(__instance.Firearm);

        private static bool CanFirePreview(FirearmBase __instance) => !Preview(__instance);

        private static bool CanInsertChip(CHIPSocket __instance,CHIP __0) =>
            !Preview(__0) && !Preview(__instance);

        private static bool CanInsertClip(StripperClipSocket __instance,StripperClip __0) =>
            !Preview(__0) && !Preview(__instance.VirtualRigidbody);

        private static bool CanPalm(MagazinePalming __instance,MagazinePalming __2) =>
            !Preview(__instance.OwnMagazine) && !Preview(__2 ? __2.OwnMagazine : null);

        private static bool CanLoad(RoundLoadTrigger __instance,Round __0) =>
            !Preview(__instance) && !Preview(__0);

        private static bool BlockLoading(Magazine __instance,ref bool __result)
        {
            if (!Preview(__instance)) return true;
            __result = true;
            return false;
        }

        private static Resources3 Read(Currencies c) => new Resources3(c.Meat, c.Metal, c.Mustard);
        private static Currencies Convert(Resources3 r) => new Currencies
            { Meat = r.Meat, Metal = r.Metal, Mustard = r.Mustard };

        public LevelRecycler(PoseSession session, SharedItems shared, CombatItems items,
            Dictionary<ulong, RemoteTarget> targets, bool guest, bool trial, CampaignStorage storage)
        {
            this.session = session;
            this.shared = shared;
            this.targets = targets;
            this.items = items;
            this.guest = guest;
            this.trial = trial;
            foreach (var app in Object.FindObjectsByType<RecyclR>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var os = app.VendOS;
                if (!os || !os.Vendo || !os.Vendo.isActiveAndEnabled || os.InHubMode ||
                    !os.UseResources || !os.Vendo.Pooper) continue;
                var p = os.Vendo.transform.position;
                uint id = 2166136261;
                foreach (var v in new[] { p.x, p.y, p.z })
                    id = unchecked((id ^ (uint)Mathf.RoundToInt(v * 100)) * 16777619);
                var station = new Station { App = app, Id = id };
                stations.Add(id, station);
                terminals.Add(os, station);
                foreach (string field in new[] { "_meatConfig", "_metalConfig", "_mustardConfig" })
                {
                    var config = (ResourceTypeConfig)AccessTools.Field(typeof(ResourcePooper), field)
                        .GetValue(os.Vendo.Pooper);
                    foreach (var reference in new[] { config.ThousandUnitRef, config.FiveHundredUnitRef,
                        config.TwoHundredUnitRef })
                        if (reference.TryGetAsset(out var def)) modules.Add(def);
                }
            }
            Debug.Log($"[Recycler] Terminals={stations.Count} pack types={modules.Count}");
            extraction = new PrivateExtraction(session, shared, items, modules, guest, storage);
            fieldStock = new FieldStock(session,items,shared,guest,stations.ToDictionary(p => p.Key,p => p.Value.Machine));
            if (stations.Count == 0 && !guest) return;
            if (stations.Count != 0) fixture = stations.OrderBy(pair => pair.Key).First().Value;
            try
            {
                active = this;
                if (guest)
                {
                    patch.Patch(AccessTools.Method(typeof(FirearmBase),nameof(FirearmBase.Fire)),
                        prefix: new HarmonyMethod(typeof(LevelRecycler), nameof(CanFirePreview)));
                    patch.Patch(AccessTools.Method(typeof(CHIPSocket),nameof(CHIPSocket.InsertChip)),
                        prefix: new HarmonyMethod(typeof(LevelRecycler), nameof(CanInsertChip)));
                    patch.Patch(AccessTools.Method(typeof(StripperClipSocket),nameof(StripperClipSocket.TryInsertClip)),
                        prefix: new HarmonyMethod(typeof(LevelRecycler), nameof(CanInsertClip)));
                    patch.Patch(AccessTools.Method(typeof(MagazinePalming),nameof(MagazinePalming.InitiateMagPalm)),
                        prefix: new HarmonyMethod(typeof(LevelRecycler), nameof(CanPalm)));
                    patch.Patch(AccessTools.Method(typeof(RoundLoadTrigger),"TryLoad"),
                        prefix: new HarmonyMethod(typeof(LevelRecycler), nameof(CanLoad)));
                    patch.Patch(AccessTools.Method(typeof(Magazine),"BlockedFromLoading"),
                        prefix: new HarmonyMethod(typeof(LevelRecycler), nameof(BlockLoading)));
                    foreach (var method in new[] { nameof(Attachment.TryAttach), nameof(Attachment.DirectAttach) })
                        patch.Patch(AccessTools.Method(typeof(Attachment),method),
                            prefix: new HarmonyMethod(typeof(LevelRecycler), nameof(CanAttach)));
                    patch.Patch(AccessTools.Method(typeof(MagazineWell),nameof(MagazineWell.TryInsertMagazine)),
                        prefix: new HarmonyMethod(typeof(LevelRecycler), nameof(CanInsertMagazine)));
                    if (stations.Count == 0) return;
                    session.MachineStatus += Apply;
                    foreach (string name in new[] { nameof(Terminal.SubtractCurrency), nameof(Terminal.TrySubtractCurrency) })
                        patch.Patch(AccessTools.Method(typeof(Terminal), name), prefix: new HarmonyMethod(typeof(LevelRecycler), nameof(BeforeSpend)),
                            finalizer: new HarmonyMethod(typeof(LevelRecycler), nameof(AfterSpend)));
                    patch.Patch(AccessTools.Method(typeof(RecyclR), "Update"),
                        postfix: new HarmonyMethod(typeof(LevelRecycler), nameof(Panel)));
                }
                else
                {
                    session.ResourceHandler = Handle;
                    Stock = new SquadStock(session, stations.OrderBy(s => s.Key).Select(s => s.Value.Terminal));
                    session.PoolOf = id => Read(Stock.Of(id));
                    patch.Patch(AccessTools.Method(typeof(Items), "SetupSpawnedItem"),
                        postfix: new HarmonyMethod(typeof(LevelRecycler), nameof(OnSpawn)));
                }
                patch.Patch(AccessTools.Method(typeof(ResourceExtractionSection), "DoPoop"),
                    prefix: new HarmonyMethod(typeof(LevelRecycler), nameof(Dispense)));
                patch.Patch(AccessTools.Method(typeof(RecyclR), nameof(RecyclR.DoRecycle)),
                    prefix: new HarmonyMethod(typeof(LevelRecycler), nameof(Recycle)));
            }
            catch { Dispose(); throw; }
        }

        // A fast pickup can leave the shelf before its first sensor update.
        private static void OnSpawn(GameObject __0, ItemDef __2)
        {
            var r = active;
            if (r == null || !__0 || !r.modules.Contains(__2)) return;
            foreach (var station in r.stations.Values)
            {
                if (!station.App || !station.Machine || !station.Machine.Pooper.IsPooping ||
                    Vector3.Distance(station.Machine.SpawnPosition.position, __0.transform.position) > 1.6f) continue;
                var item = __0.GetComponent<Interactable>();
                r.shared.Register(item, true);
                if (r.trial && item) r.spawned = item;
                return;
            }
        }

        private void Apply(uint id, uint status)
        {
            if (!stations.TryGetValue(id, out var s) || !s.App || !s.Terminal) return;
            s.Status = status;
            Settle();
            var pool = session.Pool;
            s.Terminal.InternalCurrency = new Currencies { Meat = Mathf.Max(0, pool.Meat - owed.Meat), Metal = Mathf.Max(0, pool.Metal - owed.Metal), Mustard = Mathf.Max(0, pool.Mustard - owed.Mustard) };
            if ((status & 1) != 0) s.Machine.shouldSpawnShelfExtend.Set(.5f);
            if ((status & 2) != 0) s.Machine.shouldRecycleChuteOpen.Set(.5f);
        }

        // Guest: something was bought at a machine here. The host keeps the amount, so the host has to hear of it.
        private Currencies owed;
        private Resources3 paying;
        private int refused, spending;
        private static void BeforeSpend(Terminal __instance, out Currencies? __state)
        {
            var r = active;
            __state = r != null && r.guest && r.spending++ == 0 && r.terminals.ContainsKey(__instance) ? __instance.InternalCurrency : (Currencies?)null;
        }

        private static void AfterSpend(Terminal __instance, Currencies? __state)
        {
            var r = active;
            if (r == null || !r.guest) return;
            r.spending = Mathf.Max(0, r.spending - 1);
            if (__state is not { } before) return;
            var after = __instance.InternalCurrency;
            r.owed.Meat += Mathf.Max(0, before.Meat - after.Meat);
            r.owed.Metal += Mathf.Max(0, before.Metal - after.Metal);
            r.owed.Mustard += Mathf.Max(0, before.Mustard - after.Mustard);
        }

        private static bool Some(Resources3 r) => r.Meat > 0 || r.Metal > 0 || r.Mustard > 0;
        private void Settle()
        {
            if (!Some(paying) || session.Waiting == ResourceAction.Spend) return;
            // The host may not have seen this player at the machine yet.
            if (session.Answer != ResourceAction.Denied || ++refused >= 10)
            {
                owed.Meat -= paying.Meat; owed.Metal -= paying.Metal; owed.Mustard -= paying.Mustard;
                refused = 0;
            }
            paying = default;
        }

        private void PayHost()
        {
            Settle();
            if (Some(paying) || fixture == null || session.Waiting != ResourceAction.None && session.Waiting != ResourceAction.Open) return;
            var next = new Resources3(Mathf.Min(5000, owed.Meat), Mathf.Min(5000, owed.Metal), Mathf.Min(5000, owed.Mustard));
            if (Some(next) && session.RequestResources(fixture.Id, ResourceAction.Spend, next, now)) paying = next;
        }

        private static void Panel(RecyclR __instance, Button ____recycleButton, TMP_Text ____recycleText,
            TMP_Text ____contentsText)
        {
            var r = active;
            if (r == null || !r.terminals.TryGetValue(__instance.VendOS, out var s)) return;
            if (r.now >= s.OpenAt && r.session.Waiting == ResourceAction.None)
            {
                r.session.RequestResources(s.Id, ResourceAction.Open, default, r.now);
                s.OpenAt = r.now + 300;
            }
            uint count = s.Status >> 8;
            ____recycleButton.interactable = count > 0;
            ____recycleText.text = $"Recycle [{count}]";
            ____contentsText.text = count == 0 ? "Shared chute empty" : "Shared chute. Recycling destroys all items inside.";
        }

        private static bool Dispense(Terminal ____vendOS, Currencies? __0)
        {
            var r = active;
            if (r == null || !r.terminals.TryGetValue(____vendOS, out var s)) return true;
            if (!r.guest) return r.session.CanInteract(r.session.LocalId);
            r.session.RequestResources(s.Id, ResourceAction.Dispense, __0.HasValue ? Read(__0.Value) :
                r.session.Pool, r.now);
            return false;
        }

        private static bool Recycle(RecyclR __instance, List<VirtualRigidbody> ____bodiesToDestroy)
        {
            var r = active;
            if (r == null || !r.terminals.TryGetValue(__instance.VendOS, out var s)) return true;
            if (r.guest)
            {
                r.session.RequestResources(s.Id, ResourceAction.Recycle, default, r.now);
                return false;
            }
            if (r.remoteRecycle != __instance && !r.session.CanInteract(r.session.LocalId)) return false;
            // Re-scan the native sensor even when the host has a different app open.
            var sensor = s.Machine.RecycleChuteSensor;
            AccessTools.Method(typeof(VendoObjectSensor), "SenseObjects").Invoke(sensor, null);
            var sensed = sensor.SensedObjects;
            if (sensed == null || sensed.Count == 0) return false;
            AccessTools.Method(typeof(RecyclR), "UpdateItems").Invoke(__instance, new object[] { sensed });
            if (____bodiesToDestroy.Count == 0 || ____bodiesToDestroy.Any(b => !b || r.shared.InUse(b))) return false;
            if (r.lastRecycle == Time.frameCount) return false;
            r.lastRecycle = Time.frameCount;
            return true;
        }

        private RecyclR remoteRecycle;
        private int lastRecycle = -1;

        private bool Handle(ulong player, uint id, ResourceAction action, Resources3 amount, PoseFrame pose)
        {
            if (!targets.TryGetValue(player, out var target) || !target.Active ||
                !stations.TryGetValue(id, out var s) || !s.App || !s.Machine.isActiveAndEnabled) return false;
            if (action == ResourceAction.Spend)
            {
                Stock.Take(player, amount);
                Debug.Log($"[Recycler] Guest {player} spent {amount.Meat}/{amount.Metal}/{amount.Mustard}.");
                return true;
            }
            var eye = new Vector3(pose.Head.X, pose.Head.Y, pose.Head.Z);
            if (Vector3.Distance(eye, s.Machine.SpawnPosition.position) > 2.5f) return false;
            if (action == ResourceAction.Open) s.Machine.shouldRecycleChuteOpen.Set(.85f);
            else if (action == ResourceAction.Recycle)
            {
                if (!s.Machine.RecycleChuteOpened) return false;
                remoteRecycle = s.App;
                try { Stock.As(player, s.App.DoRecycle); }
                finally { remoteRecycle = null; }
            }
            else if (action == ResourceAction.Dispense)
            {
                if (s.Machine.Pooper.IsPooping || !amount.Fits(Read(Stock.Of(player)))) return false;
                Stock.Pays(s.Terminal, player);
                Stock.As(player, () => s.Machine.Pooper.PoopResources(Convert(amount)));
                Debug.Log("[Recycler] Accepted guest dispense.");
            }
            else return false;
            return true;
        }

        private void Publish(Station s)
        {
            if (!s.App || !s.Machine) return;
            var m = s.Machine;
            var shelf = m.SpawnShelfSensor.SensedObjects;
            if (shelf != null)
                foreach (var group in shelf)
                    foreach (var body in group)
                        if (body && body.TryGetComponent<SerializableObjectRoot>(out var root) &&
                            modules.Contains(root.ItemDef.GetAsset())) shared.Register(body.GetComponent<Interactable>(), true);
            uint status = (m.SpawnShelfExtended ? 1u : 0u) | (m.RecycleChuteOpened ? 2u : 0u);
            status |= (uint)(m.RecycleChuteSensor.SensedObjects?.Count ?? 0) << 8;
            session.PublishResources(Read(s.Terminal.InternalCurrency), s.Id, status);
        }

        public void Update(long time)
        {
            now = time;
            extraction.Update(now);
            fieldStock.Update(now);
            if (guest) PayHost();
            Stock?.Update(now);
            if (!guest && time >= nextSend)
            {
                nextSend = time + 150;
                foreach (var s in stations.Values) Publish(s);
            }
        }

        private Interactable spawned;
        private bool second;
        private TrackedPose pickup;
        private long held;

        public PoseFrame Reach(PoseFrame frame)
        {
            if (!trial || !guest || fixture == null || Verified) return frame;
            if (lifted) return extraction.Reach(frame);
            if (second && pack != 0)
            {
                var p = pickup;
                var eye = new TrackedPose(p.X, p.Y + .45f, p.Z, 0, 0, 0, 1);
                var hand = new TrackedPose(p.X, p.Y + (held == 0 ? 0 : .2f), p.Z, 0, 0, 0, 1);
                return shared.Request(new PoseFrame(frame.Sequence, frame.TimeMilliseconds, eye, hand, hand), false, true);
            }
            var pos = fixture.Machine.SpawnPosition.position + Vector3.up * .45f;
            var head = new TrackedPose(pos.x, pos.y, pos.z, 0, 0, 0, 1);
            return new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, head, head);
        }

        public void Check()
        {
            if (fixture == null) throw new InvalidOperationException("Missing facility recycler.");
            if (lifted)
            {
                Verified = extraction.Check(pack, now);
                return;
            }
            if (started == 0)
            {
                started = now;
                Debug.Log("[Recycler] Testing machine " + fixture.Id);
                if (!guest) fixture.Terminal.AddCurrency(new Currencies { Metal = 200 });
            }
            if (now - started > 30000) throw new TimeoutException($"Recycler test failed. Pool={session.Pool.Metal} requested={requested} pack={pack}");
            if (second)
            {
                // Let the guest expire the recycled loose view (1.6 s) before spending again.
                if (!guest && !requested && now - completed > 2400)
                {
                    var panel = (ResourceExtractionSection)AccessTools.Field(typeof(RecyclR), "_resourceExtractionSection").GetValue(fixture.App);
                    panel.PoopMetal();
                    requested = true;
                }
                if (session.Pool.Metal != 0) return;
                foreach (var state in shared.States())
                {
                    if (state.Content != content || state.Id <= firstPack) continue;
                    if (pack == 0)
                    {
                        if (!guest && (!spawned || shared.FindBody(state.Id) != spawned))
                            throw new InvalidOperationException("Missed resource pack at spawn.");
                        pack = state.Id;
                        pickup = state.Pose;
                    }
                    if (state.Id != pack) throw new InvalidOperationException("Duplicate dispenser output.");
                    if (state.Owner == 0 || (state.Owner == session.LocalId) != guest || state.Hand != Side.Right) continue;
                    if (held == 0) held = now;
                    if (state.Pose.Y > pickup.Y + .12f && now - held > (guest ? 500 : 200))
                    {
                        Debug.Log($"[Recycler] PASS guest lifted host-dispensed public pack id={pack} metal={session.Pool.Metal}");
                        lifted = true;
                    }
                }
                return;
            }
            if (guest && !requested && session.Pool.Metal == 200 && now - started > 600)
            {
                var section = (ResourceExtractionSection)AccessTools.Field(typeof(RecyclR), "_resourceExtractionSection").GetValue(fixture.App);
                section.PoopMetal();
                requested = session.Waiting == ResourceAction.Dispense;
            }
            if (completed != 0 && now - completed > 600)
            {
                var machine = fixture.Machine;
                if (guest)
                {
                    if (session.Waiting == ResourceAction.None && !recycling)
                    {
                        if ((fixture.Status >> 8) > 0 && (fixture.Status & 2) != 0)
                        {
                            fixture.App.DoRecycle();
                            recycling = session.Waiting == ResourceAction.Recycle;
                            Debug.Log("[Recycler] Guest pressed recycle.");
                        }
                        else if (now >= nextOpen)
                        {
                            session.RequestResources(fixture.Id, ResourceAction.Open, default, now);
                            nextOpen = now + 300;
                        }
                    }
                }
                else if (machine.RecycleChuteOpened && !moved)
                {
                    var sensor = machine.RecycleChuteSensor;
                    var volumes = (Transform[])AccessTools.Field(typeof(VendoObjectSensor), "_senseVolumes").GetValue(sensor);
                    var item = shared.FindBody(pack);
                    item.Rigidbody.isKinematic = true;
                    item.Rigidbody.position = volumes[0].position;
                    moved = true;
                    Debug.Log("[Recycler] Placed public pack in native chute.");
                }
                if (session.Pool.Metal > 0 && !shared.States().Any(s => s.Id == pack))
                {
                    Debug.Log($"[Recycler] PASS shared recycle id={pack} content={content} metal={session.Pool.Metal}");
                    firstPack = pack;
                    pack = 0;
                    spawned = null;
                    completed = now;
                    second = true;
                    requested = false;
                }
                return;
            }
            if (session.Pool.Metal != 0 || now - started < 900 || (guest && !requested)) return;
            foreach (var state in shared.States())
            {
                if (state.Id == 0 || !modules.Contains(items[state.Content])) continue;
                if (Vector3.Distance(new Vector3(state.Pose.X, state.Pose.Y, state.Pose.Z),
                    fixture.Machine.SpawnPosition.position) > 1.6f) continue;
                if (completed != 0) return;
                pack = state.Id;
                content = state.Content;
                completed = now;
                Debug.Log($"[Recycler] PASS shared pool debit and public pack id={pack} content={content}");
                return;
            }
        }

        public void Dispose()
        {
            fieldStock.Dispose();
            extraction.Dispose();
            session.MachineStatus -= Apply;
            session.ResourceHandler = null;
            session.PoolOf = null;
            Stock?.Dispose();
            if (active != this) return;
            active = null;
            patch.UnpatchSelf();
        }
    }
}
