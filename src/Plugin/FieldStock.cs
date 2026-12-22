using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Reconcile blueprints only on matching, seated, generated chips.
    // Physical replacement, ownership and alarms are separate interactions.
    internal sealed class FieldStock : IDisposable
    {
        private static readonly System.Reflection.FieldInfo Sockets = AccessTools.Field(typeof(Vendo), "_chipSockets");
        private static readonly System.Reflection.FieldInfo Seed = AccessTools.Field(typeof(SerializableObjectRoot), "_instanceSeed");
        private static readonly System.Reflection.MethodInfo Refresh = AccessTools.Method(typeof(Vendo), "UpdateChips");
        private readonly Dictionary<uint,CHIPSocket[]> stations = new();
        private readonly Dictionary<uint,Vendo> machines;
        private readonly Dictionary<uint,VendoStock> last = new();
        private readonly Dictionary<uint,CHIP[]> originals = new();
        private readonly Dictionary<uint,Action> retire = new();
        private readonly HashSet<uint> retired = new();
        private readonly Dictionary<uint,VendoStock> pending = new();
        private readonly SharedItems shared;
        private readonly HashSet<uint> warned = new();
        private readonly PoseSession session;
        private readonly CombatItems items;
        private readonly bool guest;
        private long next;

        internal FieldStock(PoseSession session, CombatItems items, SharedItems shared, bool guest, Dictionary<uint,Vendo> machines)
        {
            this.session = session;
            this.shared = shared;
            this.items = items;
            this.guest = guest;
            this.machines = machines;
            foreach (var pair in machines)
                if (Sockets.GetValue(pair.Value) is CHIPSocket[] sockets && sockets.Length > 0 &&
                    sockets.Length <= VendoStock.MaxPorts && sockets.All(s => s))
                {
                    uint id = pair.Key;
                    stations.Add(id,sockets);
                    originals.Add(id,sockets.Select(s => s.CurrentChip).ToArray());
                    Action stop = () => retired.Add(id);
                    retire.Add(id,stop);
                    foreach (var socket in sockets)
                    {
                        socket.OnCHIPRemoved += stop;
                        socket.OnCHIPInserted += stop;
                    }
                }
            if (!guest) return;
            VendoStockTrial.Disturb(session,stations);
            session.VendoStockReceived += Apply;
        }

        private bool Identify(CHIP chip,out uint id,out int seed)
        {
            var root = chip.GetComponent<SerializableObjectRoot>();
            seed = root ? (int)Seed.GetValue(root) : 0;
            id = 0;
            return root && root.ItemDef.TryGetAsset(out var def) && def && items.TryGetId(def,out id);
        }

        private VendoStock.Port Capture(CHIPSocket socket)
        {
            if (!socket) return null;
            var chip = socket.CurrentChip;
            if (!chip) return new VendoStock.Port(socket.SocketLocked);
            if (!socket.HasLockedChip || !Identify(chip,out var id,out var seed) || seed != 0) return null;
            var stock = new uint[chip.StoredItems.Count];
            for (int i=0;i<stock.Length;i++)
                if (!chip.StoredItems[i] || !items.TryGetId(chip.StoredItems[i],out stock[i])) return null;
            return new VendoStock.Port(socket.SocketLocked,id,seed,chip.IsBroken,stock,chip.StoredApps.ToArray());
        }

        private static bool Same(VendoStock.Port a, VendoStock.Port b) =>
            a.Locked == b.Locked && a.Chip == b.Chip && a.Seed == b.Seed && a.Broken == b.Broken &&
            a.Items.SequenceEqual(b.Items) && a.Apps.SequenceEqual(b.Apps);

        internal void Update(long now)
        {
            if (now < next) return;
            if (guest)
            {
                next = now + 100;
                if (pending.Count == 0) return;
                foreach (var stock in pending.Values.ToArray()) Apply(stock);
                return;
            }
            next = now + 1000;
            foreach (var pair in stations)
            {
                try
                {
                    if (!Ready(pair.Key)) continue;
                    var ports = pair.Value.Select(Capture).ToArray();
                    if (ports.Any(p => p == null)) continue;
                    last.TryGetValue(pair.Key,out var stock);
                    if (stock == null || !stock.Ports.Zip(ports,Same).All(equal => equal))
                    {
                        uint revision = unchecked((stock?.Revision ?? 0) + 1);
                        stock = new VendoStock(pair.Key,revision == 0 ? 1u : revision,ports);
                        last[pair.Key] = stock;
                    }
                    session.PublishVendoStock(stock);
                }
                catch (ArgumentException)
                {
                    if (warned.Add(pair.Key)) Debug.LogWarning($"[FieldStock] Unsupported station {pair.Key:X8}");
                }
            }
        }

        private bool Ready(uint id)
        {
            if (retired.Contains(id)) return false;
            var sockets = stations[id];
            for (int i=0;i<sockets.Length;i++)
            {
                var socket = sockets[i];
                if (!socket || !ReferenceEquals(socket.CurrentChip,originals[id][i]))
                {
                    retired.Add(id);
                    return false;
                }
                var chip = socket.CurrentChip;
                if (!chip) continue;
                var grip = chip.Interactable;
                if (!socket.HasLockedChip || !grip || grip.IsBeingHeld || !grip.Root ||
                    grip.Root.IsBeingHeld || shared.LooseId(grip) != 0) return false;
            }
            return true;
        }

        private void Apply(VendoStock stock)
        {
            pending.Remove(stock.Station);
            if (!stations.TryGetValue(stock.Station,out var sockets) || sockets.Length != stock.Ports.Count ||
                !machines[stock.Station]) return;
            if (!Ready(stock.Station))
            {
                if (!retired.Contains(stock.Station)) pending[stock.Station] = stock;
                else VendoStockTrial.VerifyRetired(stock,sockets,items);
                return;
            }
            // Validate the whole station before changing any list. Never replace
            // an unknown item, a loose chip or one carrying a player's seed.
            for (int i=0;i<sockets.Length;i++)
            {
                var port = stock.Ports[i];
                var socket = sockets[i];
                if (!socket || socket.SocketLocked != port.Locked) return;
                var chip = socket.CurrentChip;
                if (!chip && port.Chip == 0) continue;
                if (!chip || !socket.HasLockedChip || !Identify(chip,out var id,out var seed) ||
                    id != port.Chip || seed != 0 || port.Seed != 0 || chip.IsBroken != port.Broken ||
                    !chip.StoredApps.SequenceEqual(port.Apps) ||
                    port.Items.Any(key => !items.TryGetValue(key,out var def) || !def)) return;
            }
            bool changed = false;
            for (int i=0;i<sockets.Length;i++)
            {
                var chip = sockets[i].CurrentChip;
                if (!chip) continue;
                var defs = stock.Ports[i].Items.Select(key => items[key]).ToArray();
                if (chip.StoredItems.SequenceEqual(defs)) continue;
                chip.StoredItems.Clear();
                chip.StoredItems.AddRange(defs);
                changed = true;
            }
            if (changed) Refresh.Invoke(machines[stock.Station],new object[] { false });
            retired.Add(stock.Station);
            VendoStockTrial.Verify(stock.Station,sockets);
        }

        public void Dispose()
        {
            if (guest) session.VendoStockReceived -= Apply;
            foreach (var pair in stations)
                foreach (var socket in pair.Value)
                {
                    if (!socket) continue;
                    socket.OnCHIPRemoved -= retire[pair.Key];
                    socket.OnCHIPInserted -= retire[pair.Key];
                }
            pending.Clear();
        }
    }
}
