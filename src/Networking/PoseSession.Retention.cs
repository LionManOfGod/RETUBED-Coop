using System.Collections.Generic;

namespace RetubedCoop
{
    internal sealed class RetainedGear
    {
        internal uint Token, Content;
        internal int Seed, Carrier = -1;
        internal bool Grid;
        internal ExtractedItem Snapshot;
    }

    public sealed partial class PoseSession
    {
        private RetainedGear[] CaptureRetained(ulong id, RemoteTrack track)
        {
            var result = new RetainedGear[Appearance.DropSlots];
            // Compare against the last pose, not the time spent disconnected.
            if (!looks.TryGetValue(id, out var look) || !look.Seen[0] ||
                track.ReceivedAt - look.Received[0] > 1000) return result;

            var seen = new HashSet<uint>();
            bool Available(int slot, uint token) =>
                token != 0 && token <= 1024 && (look.RemovedGear & (1u << slot)) == 0 &&
                !transferredWear.Contains((id, token)) && seen.Add(token);

            for (int i = 0; i < Appearance.PhysicalSlots; i++)
            {
                uint token = look.WearTokens[i];
                if (look.Worn[i] == 0 || !Available(i, token)) continue;
                result[i] = new RetainedGear { Token = token, Content = look.Worn[i], Seed = look.WearSeeds[i] };
            }

            if (!personalGear.TryGetValue(id, out var slots)) return result;
            var frame = track.Latest;
            for (int i = 0; i < slots.Length; i++)
            {
                var item = slots[i];
                int slot = Appearance.PhysicalSlots + i;
                if (item.Snapshot == null || item.Sequence != look.Sequence[0] || item.Content == 0 ||
                    !MatchesPersonal(look, frame, i, item.Content)) continue;

                int carrier = -1;
                if (i >= Appearance.Capacity)
                {
                    // Hand visuals arrive independently. A newer shared grip or rescue
                    // takes precedence over a previously reported personal item.
                    bool left = i == Appearance.Capacity;
                    bool gun = (left ? frame.LeftGun : frame.RightGun).Item != 0;
                    int part = left ? 1 : 2;
                    if (gun != (item.Snapshot.Gun != null) ||
                        (!gun && (!look.Seen[part] || track.ReceivedAt - look.Received[part] > 500))) continue;
                }
                else
                {
                    for (int j = 0; j < Appearance.PhysicalSlots; j++)
                        if ((look.PocketMasks[j] & (1u << i)) != 0) { carrier = j; break; }
                    if (carrier >= 0 && result[carrier] == null) continue;
                }

                if (!Available(slot, item.Token)) continue;
                result[slot] = new RetainedGear
                {
                    Token = item.Token, Content = item.Content, Seed = item.Snapshot.Seed,
                    Carrier = carrier, Grid = i >= look.VisibleCount && i < look.Count,
                    Snapshot = item.Snapshot
                };
            }
            return result;
        }
    }
}
