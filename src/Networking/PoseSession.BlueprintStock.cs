using System;
using System.Collections.Generic;
using System.Linq;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        internal const int BlueprintHeader = 8;
        private static uint MarkBytes(byte[] report)
        {
            uint mark = 2166136261;
            for (int i = BlueprintHeader; i < report.Length; ++i) mark = unchecked((mark ^ report[i])*16777619);
            return mark == 0 ? 1 : mark;
        }

        // The first four bytes identify the ordered catalog. The next four
        // acknowledge the host's result. Only common unlocks are excluded.
        internal bool ExchangeBlueprints(byte[] report,HashSet<ulong> reportedParty,out byte[] agreed)
        {
            agreed = null;
            if (report == null || report.Length <= BlueprintHeader || report.Length > WordMost) return false;
            uint catalogMark = BitConverter.ToUInt32(report,0);
            if (Server && host == null) Array.Fill(report,byte.MaxValue,BlueprintHeader,report.Length-BlueprintHeader);
            bool Valid(byte[] data) => data != null && data.Length == report.Length && BitConverter.ToUInt32(data,0) == catalogMark;
            const int channel = BlueprintChannel;
            bool ready = false;
            if (host != null)
            {
                var merged = WordOf(HostId,channel);
                if (Valid(merged) || merged?.Length == BlueprintHeader)
                {
                    agreed = merged.Length == BlueprintHeader ? new byte[report.Length] : merged;
                    BitConverter.GetBytes(MarkBytes(merged)).CopyTo(report,4);
                    ready = true;
                }
                SetWord(channel,report);
            }
            else
            {
                reportedParty.Clear();
                bool sameCatalog = true;
                foreach (var id in Tracks.Keys)
                {
                    var data = WordOf(id,channel);
                    if (data == null || data.Length <= BlueprintHeader) return false;
                    reportedParty.Add(id);
                    if (!Valid(data)) { sameCatalog = false; continue; }
                    for (int i = BlueprintHeader; i < report.Length; i++) report[i] &= data[i];
                }
                // Different item mods must never make a bit refer to a different
                // item or strand the party in the Hub. An empty result keeps all
                // offers eligible when a common catalog cannot be established.
                agreed = sameCatalog ? report : new byte[report.Length];
                var result = sameCatalog ? report : new byte[BlueprintHeader];
                SetWord(channel,result);
                uint mark = MarkBytes(result);
                ready = Tracks.Keys.All(id => BitConverter.ToUInt32(WordOf(id,channel),4) == mark);
            }
            return ready;
        }
    }
}
