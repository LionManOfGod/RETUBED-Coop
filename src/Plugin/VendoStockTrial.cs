using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    // A matching seed can conceal missing replication. Make one guest socket
    // disagree before the first host snapshot, including a cached replay.
    internal static class VendoStockTrial
    {
        private static uint expectedStation;
        private static int expectedPort;
        private static CHIPSocket target;
        private static ItemDef[] expected;
        private static uint retiredStation;
        private static int retiredPort;
        private static CHIPSocket retiredSocket;
        private static CHIP original;
        private static ItemDef[] saved;

        internal static void Disturb(PoseSession session, Dictionary<uint,CHIPSocket[]> stations)
        {
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_VENDO_STOCK") != "1" ||
                session.HostEndpoint == null || !session.Playing || session.Sandbox || session.StageNumber != 0 ||
                !FieldVendos.TrialProfile("Guest")) return;
            bool replacement = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_VENDO_REPLACEMENT") == "1";
            if (replacement && session.CampaignSeed != 313005737)
                throw new InvalidOperationException("VendO replacement trial requires the Warehouses fixture.");
            foreach (var station in stations.OrderBy(pair => pair.Key))
            {
                for (int i = 0; i < station.Value.Length; i++)
                {
                    var socket = station.Value[i];
                    if (!socket || !socket.HasLockedChip || socket.CurrentChip.StoredItems.Count == 0) continue;
                    expectedStation = station.Key;
                    expectedPort = i;
                    target = socket;
                    var items = socket.CurrentChip.StoredItems;
                    expected = items.ToArray();
                    if (expected.Any(item => !item))
                        throw new InvalidOperationException("Missing VendO trial item definition.");
                    if (replacement) SignalReplacement(stations);
                    items.Clear();
                    Debug.Log($"[FieldVendos] Cleared guest stock station={expectedStation:X8} port={i} items={expected.Length}");
                    return;
                }
            }
            throw new InvalidOperationException("VendO stock trial requires a stocked guest socket at stage zero.");
        }

        private static void SignalReplacement(Dictionary<uint,CHIPSocket[]> stations)
        {
            foreach (var pair in stations.OrderBy(pair => pair.Key))
            {
                if (pair.Key == expectedStation) continue;
                int occupied = Array.FindIndex(pair.Value,s => s && s.HasLockedChip && s.CurrentChip.StoredItems.Count > 0);
                int adjacent = Array.FindIndex(pair.Value,s => s && !s.HasChip);
                if (occupied < 0 || adjacent < 0) continue;
                retiredStation = pair.Key;
                retiredPort = occupied;
                retiredSocket = pair.Value[occupied];
                original = retiredSocket.CurrentChip;
                saved = original.StoredItems.ToArray();
                var signal = pair.Value[adjacent].OnCHIPInserted;
                if (signal == null || saved.Any(item => !item))
                    throw new InvalidOperationException("Missing VendO insertion listener or stock.");
                // Exercise station-wide retirement without touching the physical
                // chip or invoking OnCHIPRemoved, which triggers the native alarm.
                signal();
                original.StoredItems.Clear();
                Debug.Log($"[FieldVendos] Signaled guest insertion station={retiredStation:X8} port={adjacent} protected={occupied} items={saved.Length}");
                return;
            }
            throw new InvalidOperationException("Missing second stocked VendO with an empty socket.");
        }

        internal static void VerifyRetired(VendoStock stock, CHIPSocket[] sockets, CombatItems items)
        {
            if (saved == null || stock.Station != retiredStation) return;
            var port = stock.Ports[retiredPort];
            if (sockets[retiredPort] != retiredSocket || !retiredSocket.HasLockedChip ||
                !ReferenceEquals(retiredSocket.CurrentChip,original) || original.StoredItems.Count != 0 ||
                port.Chip == 0 || port.Locked != retiredSocket.SocketLocked || port.Seed != 0 ||
                port.Broken != original.IsBroken || !port.Apps.SequenceEqual(original.StoredApps) ||
                port.Items.Count != saved.Length)
                throw new InvalidOperationException("Changed guest station did not retain the original empty test chip.");
            for (int i = 0; i < saved.Length; i++)
                if (!items.TryGetValue(port.Items[i],out var def) || def != saved[i])
                    throw new InvalidOperationException("Retired station did not receive the original host stock.");
            original.StoredItems.AddRange(saved);
            Debug.Log($"[FieldVendos] PASS suppressed guest repair station={retiredStation:X8} port={retiredPort} items={saved.Length}");
            saved = null;
            original = null;
            retiredSocket = null;
        }

        internal static void Verify(uint station, CHIPSocket[] sockets)
        {
            if (saved != null && station == retiredStation)
                throw new InvalidOperationException("Retired VendO accepted a stock update.");
            if (expected == null || station != expectedStation) return;
            if (expectedPort >= sockets.Length || !target || sockets[expectedPort] != target || !target.HasLockedChip ||
                !target.CurrentChip.StoredItems.SequenceEqual(expected))
                throw new InvalidOperationException($"VendO repair failed station={station:X8} port={expectedPort}.");
            Debug.Log($"[FieldVendos] PASS restored guest stock station={station:X8} port={expectedPort} items={expected.Length}");
            expected = null;
            target = null;
        }
    }
}
