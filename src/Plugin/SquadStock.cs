using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.VendOS.RecyclR;
using HarmonyLib;
using UnityEngine;
using Terminal = Footlong.VendOS.VendOS;

namespace RetubedCoop
{
    // Each squad in a raid has its own meat, metal and mustard in the level's machines. The game knows one amount for
    // everybody. On the host that one is the host's squad's, and another squad's takes its place while its machine works.
    // What a dead squad leaves behind goes into the backpacks of those who still live.
    internal sealed class SquadStock : IDisposable
    {
        private static SquadStock active;
        private readonly PoseSession session;
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.squadstock");
        private readonly Dictionary<int, Currencies> pools = new Dictionary<int, Currencies>();
        // Machines that pay out right now for another squad.
        private readonly Dictionary<Terminal, int> payers = new Dictionary<Terminal, int>();
        private readonly HashSet<int> gone = new HashSet<int>();
        private readonly List<(ItemDef Item, int Kind, int Amount)> packs = new List<(ItemDef, int, int)>();
        private readonly Terminal machine;
        private int depth;
        private long nextCheck;
        internal readonly List<Sosig> Carriers = new List<Sosig>();
        internal int Packed;

        internal SquadStock(PoseSession session, IEnumerable<Terminal> machines)
        {
            this.session = session;
            machine = machines.FirstOrDefault(m => m);
            if (!machine) return;
            int kind = 0;
            foreach (string field in new[] { "_meatConfig", "_metalConfig", "_mustardConfig" })
            {
                var config = (ResourceTypeConfig)AccessTools.Field(typeof(ResourcePooper), field).GetValue(machine.Vendo.Pooper);
                foreach (var (reference, amount) in new[] { (config.ThousandUnitRef, 1000), (config.FiveHundredUnitRef, 500), (config.TwoHundredUnitRef, 200) })
                    if (reference.TryGetAsset(out var def)) packs.Add((def, kind, amount));
                kind++;
            }
            active = this;
            try
            {
                foreach (string name in new[] { nameof(Terminal.GetCurrency), nameof(Terminal.AddCurrency), nameof(Terminal.SubtractCurrency), nameof(Terminal.TrySubtractCurrency) })
                    patch.Patch(AccessTools.Method(typeof(Terminal), name), prefix: new HarmonyMethod(typeof(SquadStock), nameof(Before)), finalizer: new HarmonyMethod(typeof(SquadStock), nameof(After)));
            }
            catch { Dispose(); throw; }
        }

        // Zero is the squad whose amount the game itself keeps.
        private int Squad(ulong player) => session.SameSquad(session.LocalId, player) ? 0 : session.SquadOf(player);
        internal Currencies Of(ulong player) => Of(Squad(player));
        private Currencies Of(int squad) => squad == 0 ? machine.InternalCurrency : pools.TryGetValue(squad, out var pool) ? pool : default;

        // The game's own code runs with this player's squad's amount.
        internal void As(ulong player, Action work)
        {
            int squad = Squad(player);
            ulong before = RoomUpgrades.Acting;
            RoomUpgrades.Acting = player;
            var state = Swap(squad);
            // Whatever this machine pays to somebody else at the moment stays out of it.
            depth++;
            try { work(); }
            finally { depth--; Back(state); RoomUpgrades.Acting = before; }
        }

        internal void Pays(Terminal terminal, ulong player)
        {
            int squad = Squad(player);
            if (squad != 0) payers[terminal] = squad; else payers.Remove(terminal);
        }

        private (int Squad, Currencies Own) Swap(int squad)
        {
            if (squad == 0 || depth > 0) return default;
            depth++;
            var own = machine.InternalCurrency;
            machine.InternalCurrency = Of(squad);
            return (squad, own);
        }

        private void Back((int Squad, Currencies Own) state)
        {
            if (state.Squad == 0) return;
            pools[state.Squad] = machine.InternalCurrency;
            machine.InternalCurrency = state.Own;
            depth--;
        }

        private static void Before(Terminal __instance, out (int, Currencies) __state) =>
            __state = active != null && active.payers.TryGetValue(__instance, out int squad) ? active.Swap(squad) : default;
        private static void After((int, Currencies) __state) => active?.Back(__state);

        internal void Take(ulong player, Resources3 amount)
        {
            As(player, () => machine.SubtractCurrency(new Currencies { Meat = amount.Meat, Metal = amount.Metal, Mustard = amount.Mustard }));
        }

        internal void Update(long now)
        {
            if (!machine) return;
            if (payers.Count > 0)
                foreach (var done in payers.Keys.Where(t => !t || !t.Vendo || !t.Vendo.Pooper || !t.Vendo.Pooper.IsPooping).ToArray()) payers.Remove(done);
            if (!session.Raid || !session.Playing || now < nextCheck) return;
            nextCheck = now + 1000;
            foreach (var group in session.Raiders.GroupBy(session.SquadOf))
            {
                const PoseSession.RaidMark Out = PoseSession.RaidMark.Dead | PoseSession.RaidMark.Extracted;
                if (gone.Contains(group.Key) || group.Any(id => (session.MarkOf(id) & Out) == 0) || group.All(id => (session.MarkOf(id) & PoseSession.RaidMark.Dead) == 0)) continue;
                int squad = Squad(group.First());
                // A machine that is still paying out finishes first.
                if (payers.ContainsValue(squad)) continue;
                gone.Add(group.Key);
                Bequeath(squad, group.Key);
            }
        }

        private void Bequeath(int squad, int number)
        {
            var left = Of(squad);
            var amounts = new[] { left.Meat, left.Metal, left.Mustard };
            var parcels = new List<ItemDef>();
            foreach (var (item, kind, amount) in packs)
                for (; amounts[kind] >= amount; amounts[kind] -= amount) parcels.Add(item);
            if (squad == 0) machine.InternalCurrency = default; else pools.Remove(squad);
            if (parcels.Count == 0) return;
            // Those who have a backpack come first, and those who are awake before the others. No shopkeepers.
            var living = Singleton<AIManager>.I.sosigs.Where(s => s && !s.Dead && s.body && !SosigNPCSpawner.All.Any(n => n && n.Sosig == s))
                .OrderBy(s => s.isActiveAndEnabled ? 0 : 1).ThenBy(s => Pack(s) ? 0 : 1).ThenBy(_ => UnityEngine.Random.value).ToList();
            // Spread out, so that no single one has it all.
            var bags = new Queue<Sosig>(living.Take(Mathf.Clamp(parcels.Count, 1, 8)));
            var spare = new Queue<Sosig>(living.Skip(bags.Count));
            int lost = 0;
            foreach (var parcel in parcels)
            {
                bool stored = false;
                while (!stored && (bags.Count > 0 || spare.Count > 0))
                {
                    var carrier = bags.Count > 0 ? bags.Dequeue() : spare.Dequeue();
                    stored = Give(carrier, parcel);
                    if (stored) bags.Enqueue(carrier);
                }
                if (!stored) lost++;
            }
            Debug.Log($"[Raid] Squad {number} is gone. {parcels.Count - lost} of {parcels.Count} resource packs went to {Carriers.Count} living enemies.");
        }

        private static Bag Pack(Sosig body)
        {
            foreach (var worn in body.body.wearing) if (worn && worn.TryGetComponent<Bag>(out var bag)) return bag;
            return null;
        }

        private bool Give(Sosig carrier, ItemDef parcel)
        {
            var bag = Pack(carrier);
            var at = carrier.body.links[1] ? carrier.body.links[1].transform.position : carrier.transform.position;
            if (!bag)
            {
                var item = ItemDb.GetAllItems().Concat(ContentLoadManager.GetAssetsOfType<ItemDef>()).FirstOrDefault(i => i && i.name == "SosigBackpack_WorkPack");
                var made = item ? Items.SpawnItem(item, at, Quaternion.identity) : null;
                if (!made || !made.TryGetComponent<SosigWearable>(out var worn)) return false;
                carrier.body.WearWearable(worn);
                if (!worn.Wearing) { UnityEngine.Object.Destroy(made); return false; }
                bag = Pack(carrier);
                if (!bag) return false;
            }
            var thing = Items.SpawnItem(parcel, at, Quaternion.identity);
            if (!thing) return false;
            if (!thing.TryGetComponent<Storable>(out var storable) || !bag.TryDump(storable, false)) { UnityEngine.Object.Destroy(thing); return false; }
            Packed++;
            if (!Carriers.Contains(carrier)) Carriers.Add(carrier);
            return true;
        }

        public void Dispose()
        {
            if (active == this) active = null;
            patch.UnpatchSelf();
        }
    }
}
