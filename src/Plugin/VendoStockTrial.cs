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

        internal static void Disturb(PoseSession session, Dictionary<uint,CHIPSocket[]> stations)
        {
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_VENDO_STOCK") != "1" ||
                session.HostEndpoint == null || !session.Playing || session.Sandbox || session.StageNumber != 0 ||
                !FieldVendos.TrialProfile("Guest")) return;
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
                    items.Clear();
                    Debug.Log($"[FieldVendos] Cleared guest stock station={expectedStation:X8} port={i} items={expected.Length}");
                    return;
                }
            }
            throw new InvalidOperationException("VendO stock trial requires a stocked guest socket at stage zero.");
        }

        internal static void Verify(uint station, CHIPSocket[] sockets)
        {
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
