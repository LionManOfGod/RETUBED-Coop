using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RetubedCoop
{
    // Which other mods the host plays with. Told every two seconds, in one packet.
    public sealed partial class PoseSession
    {
        internal readonly struct ModEntry
        {
            internal readonly string Id, Version, Name;
            internal ModEntry(string id, string version, string name) { Id = Cut(id, 100); Version = Cut(version, 40); Name = Cut(name, 60); }
            // Shown on screens and written to files: plain letters only.
            private static string Cut(string text, int most) => new string((text ?? "").Where(c => c >= 32 && c <= 126 && c != '<' && c != '>').Take(most).ToArray());
        }
        private const byte ModsPacket = 103;
        private const int ModsHeader = 44, ModsMost = 1100;
        private uint modsSequence = (uint)Environment.TickCount;
        private long nextMods;
        private byte[] modsData = new byte[0];
        private uint modsFlags;

        internal IReadOnlyList<ModEntry> HostMods { get; private set; } = new ModEntry[0];
        // The host lets nobody play without them.
        internal bool ModsNeeded { get; private set; }
        // Some did not fit in the packet.
        internal bool ModsCut { get; private set; }

        internal void SetMods(IEnumerable<ModEntry> mods, bool needed)
        {
            if (host != null) return;
            var text = new StringBuilder();
            var kept = new List<ModEntry>();
            bool cut = false;
            foreach (var mod in mods)
            {
                string line = $"{mod.Id}\t{mod.Version}\t{mod.Name}\n";
                if (mod.Id == "" || text.Length + line.Length > ModsMost) { cut |= mod.Id != ""; continue; }
                text.Append(line);
                kept.Add(mod);
            }
            HostMods = kept;
            ModsNeeded = needed;
            ModsCut = cut;
            modsData = Encoding.ASCII.GetBytes(text.ToString());
            modsFlags = (needed ? 1u : 0u) | (cut ? 2u : 0u);
            nextMods = 0;
        }

        private void UpdateMods(long now)
        {
            if (host != null || LocalId == 0 || modsData.Length == 0 || now < nextMods || tracks.Count == 0) return;
            nextMods = now + 2000;
            var data = new byte[ModsHeader + modsData.Length];
            PosePacket.WriteHeader(data, session, room, ModsPacket, LocalId);
            PosePacket.Write(data, 32, ++modsSequence);
            PosePacket.Write(data, 36, modsFlags);
            PosePacket.Write(data, 40, (uint)modsData.Length);
            Buffer.BlockCopy(modsData, 0, data, ModsHeader, modsData.Length);
            Tell(data, data.Length, 0, false);
        }

        private bool ReceiveMods(int length)
        {
            if (host == null || length <= ModsHeader || length > ModsHeader + ModsMost ||
                !PosePacket.ReadHeader(incoming, length, session, room, ModsPacket, length, out ulong player) || player == LocalId) return false;
            uint flags = PosePacket.Read(incoming, 36);
            if (flags > 3 || PosePacket.Read(incoming, 40) != length - ModsHeader) return false;
            if (!Fresh(player, ModsPacket, PosePacket.Read(incoming, 32))) return true;
            var mods = new List<ModEntry>();
            foreach (string line in Encoding.ASCII.GetString(incoming, ModsHeader, length - ModsHeader).Split('\n'))
            {
                var part = line.Split('\t');
                if (part.Length != 3) continue;
                var mod = new ModEntry(part[0], part[1], part[2]);
                if (mod.Id != "") mods.Add(mod);
            }
            HostMods = mods;
            ModsNeeded = (flags & 1) != 0;
            ModsCut = (flags & 2) != 0;
            return true;
        }
    }
}
