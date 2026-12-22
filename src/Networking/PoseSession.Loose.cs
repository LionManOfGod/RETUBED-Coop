using System.Collections.Generic;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Issued only at a committed restart. A probe or a floor item in a
        // normal outfit cannot create an entitlement to a second restoration.
        private readonly Dictionary<ulong,Dictionary<uint,RetainedGear>> looseApprovals = new();
        private readonly byte[] looseExpected = new byte[ExtractedItem.Maximum];
        private readonly byte[] looseActual = new byte[ExtractedItem.Maximum];

        private void ApproveLoose(ulong id,RemoteTrack track)
        {
            var gear = CaptureRetained(id,track);
            looseApprovals.Remove(id);
            foreach (var item in gear)
            {
                if (item?.Snapshot == null || item.Carrier >= 0) continue;
                if (!looseApprovals.TryGetValue(id,out var permitted))
                    looseApprovals.Add(id,permitted = new Dictionary<uint,RetainedGear>());
                permitted.Add(item.Token,item);
            }
        }

        private bool AcceptPlacement(ulong id,Appearance look,int index,PersonalItem item)
        {
            if (!looseApprovals.TryGetValue(id,out var permitted)) return !look.Loose(index);
            if (permitted.ContainsKey(item.Token) && personalGear.TryGetValue(id,out var slots))
                for (int slot=0; slot<slots.Length; slot++)
                    if (slot != index && slots[slot].Token == item.Token && slots[slot].Sequence == item.Sequence &&
                        slots[slot].Stamp == item.Stamp) return false;
            if (!look.Loose(index))
            {
                if (!permitted.TryGetValue(item.Token,out var prior)) return true;
                if (prior.Content != item.Content || (prior.Snapshot.Gun == null) != (item.Snapshot.Gun == null) ||
                    (prior.Snapshot.Gun == null && (prior.Snapshot.Rounds == null) != (item.Snapshot.Rounds == null)))
                    return false;
                if (index >= Appearance.Capacity && item.Snapshot.Gun != null)
                {
                    var frame = tracks[id].Latest;
                    if ((index == Appearance.Capacity ? frame.LeftGun : frame.RightGun).Token != item.Token) return false;
                }
                permitted.Remove(item.Token);
                return true;
            }
            if (!permitted.TryGetValue(item.Token,out var original) || original.Content != item.Content)
                return false;
            int size = original.Snapshot.Write(looseExpected);
            if (item.Snapshot.Write(looseActual) != size) return false;
            for (int i=52; i<size; i++) if (looseExpected[i] != looseActual[i]) return false;
            return true;
        }

        // A complete report can retire omitted pickups. Never interpret an
        // out-of-order or missing personal page as proof of consumption.
        private void TrimLoose(ulong id,Appearance look,PersonalItem[] slots)
        {
            if (look.Count == Appearance.Capacity || look.LooseCount == 0 || !looseApprovals.TryGetValue(id,out var permitted) ||
                permitted.Count <= look.LooseCount) return;
            for (int i=look.Count-look.LooseCount; i<look.Count; i++)
                if (slots[i].Snapshot == null || slots[i].Sequence != look.Sequence[0] ||
                    slots[i].Stamp != look.EquipmentStamp) return;
            foreach (uint token in new List<uint>(permitted.Keys))
            {
                bool present = false;
                for (int i=look.Count-look.LooseCount; i<look.Count; i++)
                    if (slots[i].Token == token) present = true;
                if (!present) permitted.Remove(token);
            }
        }

        private bool StillLoose(ulong id,uint token) =>
            looseApprovals.TryGetValue(id,out var permitted) && permitted.ContainsKey(token);
    }
}
