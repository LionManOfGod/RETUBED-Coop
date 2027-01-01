using System.Collections.Generic;
using UnityEngine;

namespace RetubedCoop
{
    // Where the players have been in this level. When it starts again on another PC, the boxes there stay empty and most
    // of the enemies there stay away: nobody loots a level twice because a host left.
    internal sealed class Trail
    {
        private const float Cell = 2;
        private readonly HashSet<Vector3Int> cells = new HashSet<Vector3Int>();
        internal int Count => cells.Count;
        internal void Clear() => cells.Clear();

        private static Vector3Int Of(Vector3 at) => Vector3Int.FloorToInt(at / Cell);

        // The place of the head, so that every floor has its own cells.
        internal void Note(Vector3 head)
        {
            if (cells.Count < 20000) cells.Add(Of(head));
        }

        internal bool Near(Vector3 at, float reach)
        {
            int far = Mathf.CeilToInt(reach / Cell);
            var middle = Of(at);
            // A shelf can be lower than the head and a box can lie on the floor.
            for (int y = -1; y <= 1; y++)
                for (int x = -far; x <= far; x++)
                    for (int z = -far; z <= far; z++)
                    {
                        var cell = new Vector3Int(middle.x + x, middle.y + y, middle.z + z);
                        if (!cells.Contains(cell)) continue;
                        float dx = (cell.x + .5f) * Cell - at.x, dz = (cell.z + .5f) * Cell - at.z;
                        if (dx * dx + dz * dz <= reach * reach) return true;
                    }
            return false;
        }
    }
}
