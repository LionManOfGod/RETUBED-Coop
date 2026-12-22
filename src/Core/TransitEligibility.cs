using System;

namespace RetubedCoop
{
    // Json.NET validates token types. These are the cross-field checks after
    // deserialization and before loading a run or promoting a staged file.
    internal static class TransitEligibility
    {
        internal static bool Valid(int version,bool? rescue,uint? rooms,bool guest,uint? hostRooms)
        {
            if (version < 1 || version > 4 || (version >= 3) != rescue.HasValue ||
                (version == 4) != rooms.HasValue) return false;
            if (rooms is uint mask && (mask > PoseSession.RoomEligibilityMask ||
                rescue != ((mask & 1u) != 0))) return false;
            if (!guest || version < 3) return true;
            if (!hostRooms.HasValue || hostRooms.Value > PoseSession.RoomEligibilityMask) return false;
            // v3 guests can only compare Canned Meat. Other bits come from Load.
            return rooms.HasValue ? rooms == hostRooms : rescue == ((hostRooms.Value & 1u) != 0);
        }

        internal static uint Restore(bool? rescue,uint? rooms,Func<uint> capture)
        {
            // A v4 checkpoint freezes every flag, including a zero mask.
            if (rooms.HasValue) return rooms.Value;
            uint live = capture();
            if (!rescue.HasValue) return live;
            return (live & ~1u) | (rescue.Value ? 1u : 0u);
        }
    }
}
