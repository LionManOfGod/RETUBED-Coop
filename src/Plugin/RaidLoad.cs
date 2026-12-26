using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using Footlong;
using Footlong.Content;
using Footlong.PCG;
using HarmonyLib;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace RetubedCoop
{
    // Steps of the game's level building that suit one facility and take most of a
    // minute with a raid's eight. The results are the same, only sooner.
    internal static class RaidLoad
    {
        // The game waits for the next frame after every piece of loot it tries to place,
        // about a thousand times in a raid. The same count on every PC, whatever its speed.
        [HarmonyPatch]
        internal static class Loot
        {
            private const int PerFrame = 16;
            private static int tries;

            private static MethodBase TargetMethod()
            {
                var spawn = AccessTools.Method(typeof(LevelLayoutUtils.GenericLootSpawner), "Spawn");
                return AccessTools.Method(spawn.GetCustomAttribute<AsyncStateMachineAttribute>().StateMachineType, "MoveNext");
            }

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
            {
                int found = 0;
                foreach (var step in code)
                {
                    if (step.operand is MethodInfo { Name: nameof(Awaitable.NextFrameAsync) } method && method.DeclaringType == typeof(Awaitable))
                    {
                        step.operand = AccessTools.Method(typeof(Loot), nameof(Next));
                        found++;
                    }
                    yield return step;
                }
                if (found != 1) throw new InvalidOperationException($"Found {found} waits in the loot step.");
            }

            private static Awaitable Next(CancellationToken cancel) =>
                !RaidMap.Building || ++tries % PerFrame == 0 ? Awaitable.NextFrameAsync(cancel) : Now();

#pragma warning disable CS1998
            private static async Awaitable Now() { }
#pragma warning restore CS1998
        }

        // Every room asks the graphics card how bright its doorways are and waits several
        // frames for the answer. Asking for it right away takes a moment.
        [HarmonyPatch(typeof(GridLightmap), nameof(GridLightmap.SampleHallLightmap))]
        internal static class Doorways
        {
            private const int PerFrame = 12;
            private static int asked;
            private static void Postfix() { if (RaidMap.Building && ++asked % PerFrame != 0) AsyncGPUReadback.WaitAllRequests(); }
        }

        // The game lists every small room at every cell of the map in all four directions,
        // over a million objects, sorts them and tries each. This does the same with plain
        // numbers and draws the same random values in the same order.
        [HarmonyPatch(typeof(GridLevelGenerator), "PlaceHallInsertRooms")]
        internal static class SmallRooms
        {
            private readonly struct Spot : IComparable<Spot>
            {
                internal readonly float Order;
                internal readonly int Kind, Cell;
                internal Spot(float order, int kind, int cell) { Order = order; Kind = kind; Cell = cell; }
                public int CompareTo(Spot other) => Order.CompareTo(other.Order);
            }

            private sealed class Kind
            {
                internal HallwayTileset Hall;
                internal HallwayTileset.HallInsertRoom Room;
                internal RoomProfile Profile;
                internal int Rotation, Style;
                internal Vector2Int Min, Max;
                internal bool Placed;
            }

            private static bool Prefix(LevelLayout __0, int __1)
            {
                if (!RaidMap.Building) return true;
                Place(__0, __1);
                return false;
            }

            private static void Place(LevelLayout layout, int seed)
            {
                var random = new DeterministicRandom(seed);
                var placed = new HashSet<RoomProfile>();
                foreach (var layer in layout.layers)
                {
                    var grid = layer.grid;
                    Vector2Int low = grid.min, high = grid.max;
                    int wide = high.x - low.x + 1, tall = high.y - low.y + 1;
                    var styles = new List<HallwayTileset>();
                    // What a cell holds here. Hallways that lie free on every other floor also have their style.
                    var what = new GridValue[wide * tall];
                    var style = new int[wide * tall];
                    void Look()
                    {
                        for (int x = 0; x < wide; x++)
                            for (int y = 0; y < tall; y++)
                            {
                                var cell = grid.ReadCell(low.x + x, low.y + y);
                                int i = x * tall + y;
                                what[i] = cell.value;
                                style[i] = -1;
                                if (cell.value != GridValue.Hallway) continue;
                                int known = styles.IndexOf(cell.hallTileset);
                                if (known < 0) { known = styles.Count; styles.Add(cell.hallTileset); }
                                bool free = true;
                                foreach (var other in layout.layers)
                                    if (other != layer && other.grid.ReadCell(low.x + x, low.y + y).value != GridValue.Empty) { free = false; break; }
                                if (free) style[i] = known;
                            }
                    }
                    Look();

                    var kinds = new List<Kind>();
                    var spots = new List<Spot>();
                    for (int s = 0; s < styles.Count; s++)
                        foreach (var room in styles[s].hallRooms)
                        {
                            var profile = room.room.GetAsset();
                            if (!profile) continue;
                            for (int turn = 0; turn < 4; turn++)
                            {
                                var bounds = new RoomPlan(profile, Vector2Int.zero, layer.verticalPosition, turn).Bounds2D;
                                var kind = new Kind { Hall = styles[s], Style = s, Room = room, Profile = profile, Rotation = turn, Min = bounds.Min, Max = bounds.Max };
                                var size = bounds.size;
                                float area = size.y * size.x;
                                for (int x = low.x - kind.Min.x; x <= high.x - kind.Max.x; x++)
                                    for (int y = low.y - kind.Min.y; y <= high.y - kind.Max.y; y++)
                                        spots.Add(new Spot(random.Value * 1.5f + area, kinds.Count, (x - low.x) * tall + y - low.y));
                                kinds.Add(kind);
                            }
                        }
                    foreach (var kind in kinds) kind.Placed = placed.Contains(kind.Profile);
                    spots.Sort();
                    // From the last to the first, which is the game's order after it turns the list around.
                    for (int n = spots.Count - 1; n >= 0; n--)
                    {
                        var kind = kinds[spots[n].Kind];
                        if (kind.Placed || kind.Room.abundance * kind.Hall.hallRoomAbundanceMultiplier < random.Value) continue;
                        int at = spots[n].Cell;
                        bool fits = true;
                        for (int x = kind.Min.x; fits && x <= kind.Max.x; x++)
                            for (int y = kind.Min.y; y <= kind.Max.y; y++)
                                if (style[at + x * tall + y] != kind.Style) { fits = false; break; }
                        if (!fits) continue;
                        // The cell is that of the room's origin, which may lie outside of the map.
                        int row = Origin(at, tall, kind, out int column);
                        var plan = new RoomPlan(kind.Profile, new Vector2Int(low.x + row, low.y + column), layer.verticalPosition, kind.Rotation);
                        if (!Doors(plan, kind, grid, out var open)) continue;
                        foreach (var door in open) plan.SetEntranceOpen(door, true);
                        layout.rooms.Add(plan);
                        LevelLayoutUtils.StampRoomFootprint(plan, layout, 0);
                        placed.Add(kind.Profile);
                        foreach (var other in kinds) if (other.Profile == kind.Profile) other.Placed = true;
                        Look();
                    }
                }
            }

            // The lowest corner is always inside, so it tells the row.
            private static int Origin(int at, int tall, Kind kind, out int column)
            {
                int corner = at + kind.Min.x * tall + kind.Min.y;
                column = corner % tall - kind.Min.y;
                return corner / tall - kind.Min.x;
            }

            // Hallways may only touch the room at its doorways, and other rooms not at all.
            private static bool Doors(RoomPlan plan, Kind kind, Grid<Cell> grid, out List<RoomProfile.Entrance> open)
            {
                var ways = new Dictionary<Vector2Int, RoomProfile.Entrance>();
                foreach (var way in kind.Profile.GetEntrances(0)) ways.Add(plan.GetEntranceCoord(way), way);
                open = new List<RoomProfile.Entrance>();
                for (int x = kind.Min.x - 1; x <= kind.Max.x + 1; x++)
                    for (int y = kind.Min.y - 1; y <= kind.Max.y + 1; y++)
                    {
                        bool sideX = x < kind.Min.x || x > kind.Max.x, sideY = y < kind.Min.y || y > kind.Max.y;
                        if (!sideX && !sideY) continue;
                        var at = plan.position + new Vector2Int(x, y);
                        var value = grid.ReadCell(at).value;
                        if (value == GridValue.Room) return false;
                        if (value != GridValue.Hallway || sideX && sideY) continue;
                        if (!ways.TryGetValue(at, out var way)) return false;
                        open.Add(way);
                    }
                return true;
            }
        }
    }
}
