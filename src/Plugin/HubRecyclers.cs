using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using Footlong.VendOS.ItemSpawner;
using Footlong.VendOS.RecyclR;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VendOsApp = Footlong.VendOS.VendOS;

namespace RetubedCoop
{
    // The recyclers in the Hub. The game opens the basket only where the recycler's screen is open, but what a guest
    // lets go of falls in the host's game. So the basket opens for everybody while one player uses it. What lies in it
    // on the host's side is counted there and recycled there, and whoever pressed the button gets the resources.
    internal sealed class HubRecyclers : IDisposable
    {
        private const byte Open = 20, Contents = 21, Recycle = 22;
        private const long Again = 4000, Forgotten = 12000;

        private sealed class Heap
        {
            internal Currencies Value;
            internal int Count;
            internal string Text = "";
        }
        private sealed class Told
        {
            internal byte[] Last;
            internal long Next;
            internal bool Busy;
        }

        private static HubRecyclers current;
        private readonly PoseSession session;
        private readonly SharedItems shared;
        private readonly HubStations stations;
        private readonly bool guest;
        private readonly Func<Interactable, bool> leaving;
        // Who has the recycler of which player's machine open, and when they last said so.
        private readonly Dictionary<(ulong Owner, ulong User), long> users = new Dictionary<(ulong, ulong), long>();
        private readonly Dictionary<(ulong Owner, ulong To), Told> opened = new Dictionary<(ulong, ulong), Told>(), listed = new Dictionary<(ulong, ulong), Told>();
        // Guest: what the host sees in the basket.
        private readonly Dictionary<ulong, Heap> heaps = new Dictionary<ulong, Heap>();
        private readonly Dictionary<Vendo, RecyclR> apps = new Dictionary<Vendo, RecyclR>();
        private readonly HashSet<ulong> asking = new HashSet<ulong>();
        private static readonly HashSet<int> spent = new HashSet<int>();
        private bool oldHost;
        private long nextCount;
        internal int Recycled { get; private set; }

        internal HubRecyclers(PoseSession session, SharedItems shared, HubStations stations, bool guest, Func<Interactable, bool> leaving)
        {
            this.session = session;
            this.shared = shared;
            this.stations = stations;
            this.guest = guest;
            this.leaving = leaving;
            current = this;
        }

        public void Dispose() { if (current == this) current = null; }

        private RecyclR App(Vendo machine)
        {
            if (!apps.TryGetValue(machine, out var app) || !app)
            {
                var os = (VendOsApp)VendoTemplate.Screen.GetValue(machine);
                apps[machine] = app = os ? os.GetComponentInChildren<RecyclR>(true) : null;
            }
            return app;
        }

        private bool Allowed(ulong who, ulong owner) => who == owner ||
            (owner == session.LocalId ? Sharing.May(Sharing.Spawner, who) : session.CardOf(owner)?.Allows(Sharing.Spawner, session.StationOf(who)) == true);

        private bool Uses(ulong owner, Vendo machine)
        {
            var app = App(machine);
            return app && app.isActiveAndEnabled && app.VendOS && app.IsCurrentApp && Allowed(session.LocalId, owner);
        }

        internal void Update(long now)
        {
            foreach (var user in users.Keys.ToArray())
                if (now - users[user] > Forgotten || !session.Tracks.ContainsKey(user.User)) { users.Remove(user); listed.Remove(user); }
            bool count = !guest && now >= nextCount;
            if (count) nextCount = now + 150;
            foreach (var (owner, machine) in stations.Machines(session.LocalId))
            {
                bool own = Uses(owner, machine);
                foreach (ulong to in session.Tracks.Keys)
                {
                    if (!opened.TryGetValue((owner, to), out var told))
                    {
                        if (!own) continue;
                        opened.Add((owner, to), told = new Told());
                    }
                    var word = new byte[10];
                    word[0] = Open;
                    BitConverter.GetBytes(owner).CopyTo(word, 1);
                    word[9] = own ? (byte)1 : (byte)0;
                    ulong peer = to;
                    if (!own && told.Last == null && !told.Busy)
                    {
                        opened.Remove((owner, to));
                        if (to == session.HostId) heaps.Remove(owner);
                        continue;
                    }
                    Tell(told, word, own, peer, now, answer =>
                    {
                        if (peer != session.HostId || !guest) return;
                        oldHost = answer[0] == StationDesk.No;
                        if (word[9] == 0) heaps.Remove(owner);
                    });
                }
                bool any = false;
                foreach (var user in users.Keys)
                {
                    if (user.Owner != owner || !Allowed(user.User, owner)) continue;
                    any = true;
                    if (!count) continue;
                    if (!listed.TryGetValue(user, out var told)) listed.Add(user, told = new Told());
                    Tell(told, Say(owner, Look(machine, user.User, null)), false, user.User, now, null);
                }
                if (any) machine.shouldRecycleChuteOpen.Set(.25f);
            }
        }

        // Says it once, and again when it changes or was not heard.
        private void Tell(Told told, byte[] word, bool repeat, ulong to, long now, Action<byte[]> heard)
        {
            bool same = told.Last != null && told.Last.SequenceEqual(word);
            if (told.Busy || now < told.Next && (same || told.Last == null) || same && !repeat) return;
            told.Busy = session.Call(to, word, answer =>
            {
                told.Busy = false;
                told.Last = answer != null && answer[0] != StationDesk.No ? word : null;
                if (answer != null) heard?.Invoke(answer);
            }, now);
            told.Next = now + Again;
        }

        private static byte[] Say(ulong owner, Heap heap)
        {
            var text = Encoding.UTF8.GetBytes(heap.Text);
            var data = new byte[25 + text.Length];
            data[0] = Contents;
            BitConverter.GetBytes(owner).CopyTo(data, 1);
            PosePacket.Write(data, 9, (uint)heap.Value.Meat);
            PosePacket.Write(data, 13, (uint)heap.Value.Metal);
            PosePacket.Write(data, 17, (uint)heap.Value.Mustard);
            PosePacket.Write(data, 21, (uint)heap.Count);
            text.CopyTo(data, 25);
            return data;
        }

        internal static byte[] Hear(ulong from, byte[] data) => current?.Answer(from, data);
        private byte[] Answer(ulong from, byte[] data)
        {
            if (data.Length < 9 || data[0] < Open || data[0] > Recycle || session.Playing) return null;
            ulong owner = BitConverter.ToUInt64(data, 1);
            switch (data[0])
            {
                case Open when data.Length == 10:
                    if (data[9] == 0) { users.Remove((owner, from)); listed.Remove((owner, from)); return new[] { StationDesk.Ok }; }
                    if (!Allowed(from, owner)) return new[] { StationDesk.Gone };
                    if (!users.ContainsKey((owner, from))) Debug.Log($"[Recycler] Player={from} opened the recycler of player={owner}.");
                    users[(owner, from)] = FriendVendo.Now();
                    return new[] { StationDesk.Ok };
                case Contents when data.Length >= 25 && guest && from == session.HostId:
                    heaps[owner] = new Heap
                    {
                        Value = new Currencies { Meat = (int)PosePacket.Read(data, 9), Metal = (int)PosePacket.Read(data, 13), Mustard = (int)PosePacket.Read(data, 17) },
                        Count = (int)PosePacket.Read(data, 21), Text = Encoding.UTF8.GetString(data, 25, data.Length - 25)
                    };
                    return new[] { StationDesk.Ok };
                case Recycle when !guest: return Empty(from, owner);
                default: return null;
            }
        }

        // Host: everything in this basket goes, and the answer says what it was worth.
        private byte[] Empty(ulong from, ulong owner)
        {
            var machine = stations.Machines(session.LocalId).FirstOrDefault(m => m.Owner == owner).Machine;
            if (!machine || !Allowed(from, owner)) return new[] { StationDesk.Gone };
            var gone = new List<VirtualRigidbody>();
            var heap = Look(machine, from, gone);
            var parts = gone.Where(g => g).Select(g => g.gameObject).ToList();
            var seeds = parts.Select(p => p.TryGetComponent<SerializableObjectRoot>(out var root) ? root.InstanceSeed : 0).Where(s => s != 0).Distinct().ToArray();
            foreach (var part in parts)
                if (part && part.activeSelf && part.TryGetComponent<Interactable>(out var item) && shared.RegisteredItem(item)) shared.ConsumeAssembly(item);
            foreach (var part in parts) if (part) { part.SetActive(false); UnityEngine.Object.Destroy(part); }
            if (parts.Count != 0)
            {
                HubLoans.Forget();
                Sound(App(machine), machine);
                Recycled += heap.Count;
                Debug.Log($"[Recycler] Player={from} recycled {heap.Count} items at the machine of player={owner} for {heap.Value}.");
            }
            var data = new byte[13 + seeds.Length * 4];
            data[0] = StationDesk.Ok;
            PosePacket.Write(data, 1, (uint)heap.Value.Meat);
            PosePacket.Write(data, 5, (uint)heap.Value.Metal);
            PosePacket.Write(data, 9, (uint)heap.Value.Mustard);
            for (int i = 0; i < seeds.Length; i++) BitConverter.GetBytes(seeds[i]).CopyTo(data, 13 + i * 4);
            return data;
        }

        private static readonly MethodInfo resources = AccessTools.Method(typeof(RecyclR), "GetResources"), scan = AccessTools.Method(typeof(RecyclR), "UpdateItems");
        private static readonly FieldInfo upgrade = AccessTools.Field(typeof(RecyclR), "_recyclerEfficiencyUpgrade"), sound = AccessTools.Field(typeof(RecyclR), "_recycleSound"),
            volumes = AccessTools.Field(typeof(VendoObjectSensor), "_senseVolumes");

        private static void Sound(RecyclR app, Vendo machine)
        {
            if (app && sound.GetValue(app) is FMODUnity.EventReference tone && !tone.IsNull) Singleton<Audio>.I.PlaySound(tone, machine.SpawnPosition);
        }

        // What this player may recycle of what lies in the basket, counted as the game counts it.
        private Heap Look(Vendo machine, ulong who, List<VirtualRigidbody> bodies)
        {
            var heap = new Heap();
            var app = App(machine);
            var sensed = machine.RecycleChuteSensor.SensedObjects;
            if (!app || sensed == null) return heap;
            var better = ((ExternalReference<BaseUpgradeDef>)upgrade.GetValue(app)).GetAsset();
            float rate = better.GetValue(RoomUpgrades.OfRoom(better.Flag));
            var text = new StringBuilder();
            int objects = 0, useless = 0;
            foreach (var group in sensed)
            {
                if (group.Length == 0 || group.Any(b => !b || shared.InUse(b) || CompoundBodyUtility.IsPlayerWearingOrHoldingObject(b.gameObject))) continue;
                var root = SharedItems.Primary(group[0].GetComponent<Interactable>());
                if (root && shared.MayHold != null && !shared.MayHold(root, who)) continue;
                bool titled = false;
                foreach (var body in group)
                {
                    if (!body.TryGetComponent<SerializableObjectRoot>(out var item) || !item.ItemDef.TryGetAsset(out var def)) continue;
                    bodies?.Add(body);
                    heap.Count++;
                    int times = 1;
                    var sold = def;
                    if (body.TryGetComponent<StoreBox>(out var box)) { sold = box.Contents; times = box.ContentsQuantity; }
                    if (!sold || !sold.TryGetProperty<ItemVendableDef>(out var price)) { useless++; continue; }
                    var worth = new object[] { item, price, 0, 0, 0 };
                    resources.Invoke(app, worth);
                    int metal = (int)worth[2] * times, meat = (int)worth[3] * times, mustard = (int)worth[4] * times, rounds = 0;
                    foreach (var holder in body.GetComponentsInChildren<ILoadable>())
                        foreach (var round in holder.GetLoadedRounds() ?? Array.Empty<RoundData>())
                            if (round != null && !round.fired && round.def && round.def.TryGetProperty<ItemVendableDef>(out var each))
                            {
                                rounds++;
                                meat += each.Meat;
                                metal += each.Metal;
                                mustard += each.Mustard;
                            }
                    float part = price.IgnoresRecyclerEfficiency ? 1 : rate;
                    heap.Value.Meat += (int)(part * meat);
                    heap.Value.Metal += (int)(part * metal);
                    heap.Value.Mustard += (int)(part * mustard);
                    if (!titled) { titled = true; text.AppendLine("Object " + ++objects); }
                    text.Append("  ").Append(def.TryGetProperty<ItemSpawnerDef>(out var shown) ? shown.ItemName : "Unknown Item");
                    text.AppendLine(rounds == 0 ? "" : $" (+{rounds} rounds) ");
                }
            }
            if (useless != 0) text.AppendLine($"{useless} items not recyclable.").AppendLine("<b>Non-recyclable items will be destroyed!</b>");
            heap.Text = text.Length > 4000 ? text.ToString(0, 4000) : text.ToString();
            return heap;
        }

        // The recycler's own screen, for a guest.

        private ulong OwnerOf(RecyclR app) => app.VendOS && app.VendOS.InHubMode ? stations.Machines(session.LocalId).FirstOrDefault(m => m.Machine == app.VendOS.Vendo).Owner : 0;

        internal static void Patch(Harmony patch)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(HubRecyclers), name);
            patch.Patch(scan, prefix: Hook(nameof(Mine)), postfix: Hook(nameof(Both)));
            patch.Patch(AccessTools.Method(typeof(RecyclR), nameof(RecyclR.DoRecycle)), prefix: Hook(nameof(Before)), postfix: Hook(nameof(After)));
        }

        // The host counts what is on its way there.
        private static void Mine(RecyclR __instance, ref List<VirtualRigidbody[]> items)
        {
            if (current is not { guest: true } it || items == null || items.Count == 0 || it.OwnerOf(__instance) == 0) return;
            items = items.Where(group => !group.Any(b => b && b.TryGetComponent<Interactable>(out var item) && it.leaving(item))).ToList();
        }

        private static void Both(RecyclR __instance, Currencies ____total, List<VirtualRigidbody> ____bodiesToDestroy, TMP_Text ____contentsText, TMP_Text ____recycleText, Button ____recycleButton,
            PlayerResources ____resourcesToGive, GameObject ____overflowResourcesContainer, PlayerResources ____lostResources)
        {
            if (current is not { guest: true } it || it.OwnerOf(__instance) is var owner && owner == 0) return;
            if (it.asking.Contains(owner)) { ____recycleButton.interactable = false; ____contentsText.text = "Recycling..."; return; }
            if (!it.heaps.TryGetValue(owner, out var heap) || heap.Count == 0) return;
            ____contentsText.text = ____bodiesToDestroy.Count == 0 ? heap.Text : ____contentsText.text + heap.Text;
            ____recycleText.text = $"Recycle [{____bodiesToDestroy.Count + heap.Count}] Items";
            ____recycleButton.interactable = true;
            var most = __instance.VendOS.GetCurrencyCaps();
            var have = __instance.VendOS.GetCurrency();
            Currencies gives = default, lost = default;
            int Fits(int worth, int cap, int has, out int over) { over = Mathf.Clamp(worth + has - cap, 0, worth); return worth - over; }
            gives.Meat = Fits(____total.Meat + heap.Value.Meat, most.Meat, have.Meat, out int meat);
            gives.Metal = Fits(____total.Metal + heap.Value.Metal, most.Metal, have.Metal, out int metal);
            gives.Mustard = Fits(____total.Mustard + heap.Value.Mustard, most.Mustard, have.Mustard, out int mustard);
            lost.Meat = meat;
            lost.Metal = metal;
            lost.Mustard = mustard;
            ____resourcesToGive.SetValues(gives);
            ____overflowResourcesContainer.SetActive(meat + metal + mustard > 0);
            ____lostResources.SetValues(lost);
        }

        // Something may have left for the host since the last look.
        private static void Before(RecyclR __instance)
        {
            if (current is not { guest: true } it || it.OwnerOf(__instance) == 0) return;
            if (__instance.VendOS.Vendo.RecycleChuteSensor.SensedObjects is { } sensed) scan.Invoke(__instance, new object[] { sensed });
        }

        private static void After(RecyclR __instance, bool __runOriginal)
        {
            if (!__runOriginal || current is not { guest: true } it || it.OwnerOf(__instance) is var owner && owner == 0) return;
            if (!it.heaps.TryGetValue(owner, out var heap) || heap.Count == 0 || !it.asking.Add(owner)) return;
            var question = new byte[9];
            question[0] = Recycle;
            BitConverter.GetBytes(owner).CopyTo(question, 1);
            var os = __instance.VendOS;
            if (it.session.Call(it.session.HostId, question, answer =>
            {
                it.asking.Remove(owner);
                if (answer == null || answer.Length < 13 || answer[0] != StationDesk.Ok) { Debug.LogWarning("[Recycler] The host did not recycle anything."); return; }
                it.heaps[owner] = new Heap();
                var seeds = new List<int>();
                for (int i = 13; i + 4 <= answer.Length; i += 4) seeds.Add(BitConverter.ToInt32(answer, i));
                // This player had them recycled. They are not lost somewhere.
                spent.UnionWith(seeds);
                TakenItems.Home(seeds);
                var worth = new Currencies { Meat = (int)PosePacket.Read(answer, 1), Metal = (int)PosePacket.Read(answer, 5), Mustard = (int)PosePacket.Read(answer, 9) };
                it.Recycled += seeds.Count;
                Debug.Log($"[Recycler] Recycled {seeds.Count} shared items for {worth}.");
                if (!os) return;
                if (worth.Meat + worth.Metal + worth.Mustard > 0) os.AddCurrency(worth);
                if (__instance) Sound(__instance, os.Vendo);
                SaveManager.CurrentProfile.Save(true);
            }, FriendVendo.Now())) return;
            it.asking.Remove(owner);
        }

        internal static bool Spent(CompoundObjectState item) => item?.Objects != null && item.Objects.Count != 0 && item.Objects.All(o => spent.Contains(o.InstanceSeed));

        // Guest: the host counts what lies in this basket, so an item in it may go there.
        internal static bool Counts(VendoObjectSensor sensor) => current is { guest: true } it &&
            it.stations.Machines(it.session.LocalId).Any(m => m.Machine.RecycleChuteSensor == sensor && it.heaps.ContainsKey(m.Owner));

        // Guest: a host with an older version keeps its basket shut. What falls into this one is recycled here.
        internal static bool Stays(Interactable item)
        {
            if (current is not { guest: true, oldHost: true } it) return false;
            foreach (var (owner, machine) in it.stations.Machines(it.session.LocalId))
            {
                if (!it.Uses(owner, machine)) continue;
                foreach (var volume in (Transform[])volumes.GetValue(machine.RecycleChuteSensor))
                {
                    var off = volume ? item.transform.position - volume.position : Vector3.one * 9;
                    if (off.x * off.x + off.z * off.z < .6f * .6f && off.y > -.5f && off.y < 1.2f) return true;
                }
            }
            return false;
        }

        internal string Trial(ulong owner) => $"heap={(heaps.TryGetValue(owner, out var heap) ? $"{heap.Count} for {heap.Value}" : "none")} users={string.Join(",", users.Keys)} old={oldHost}";
        internal string Why(Vendo machine, ulong who) => $"app={(bool)App(machine)} " + string.Join("; ", (machine.RecycleChuteSensor.SensedObjects ?? new List<VirtualRigidbody[]>()).Select(g => string.Join("+", g.Select(b => !b ? "gone" :
            $"{b.name} used={shared.InUse(b)} held={CompoundBodyUtility.IsPlayerWearingOrHoldingObject(b.gameObject)} may={shared.MayHold == null || shared.MayHold(SharedItems.Primary(b.GetComponent<Interactable>()), who)}"))));
        internal int TrialCount(ulong owner) => heaps.TryGetValue(owner, out var heap) ? heap.Count : -1;
        internal bool TrialUsed(ulong owner) => users.Keys.Any(u => u.Owner == owner);
    }
}
