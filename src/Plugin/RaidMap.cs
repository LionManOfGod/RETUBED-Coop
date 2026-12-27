using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Footlong;
using Footlong.Content;
using Footlong.PCG;
using Footlong.ProcGen;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Several facilities joined into one level. Each section is one facility
    // in up to three fused pieces, with three ways on to the next. The Stilts
    // have one door in and one out, so everybody passes there. Each
    // facility's own creator plans and fills its part. This class packs the
    // plans together and joins them.
    // The game builds a doorway by itself where two hallway styles meet.
    internal sealed class RaidMap : LevelLayoutCreator
    {
        internal sealed class Part
        {
            internal int Index, Lane, Tier;
            // How good the loot is. A section behind the Stilts counts like them.
            internal int Depth => System.Math.Min(Tier, 2);
            // The facility's usual level, from 0 to 4. Its guns follow that level's rules.
            internal int Worth => Tier > 2 ? 4 : Level.displayName switch { "Offices" => 1, "Warehouses" => 2, "Habs" => 3, "Stilts" => 4, _ => 0 };
            // Its facility also has another section, so each keeps only what it is known for.
            internal bool Shared;
            internal bool Funnel => Creator is LevelLayoutCreatorStilts;
            internal FacilityLevel Level;
            // The facility's own rooms, and the copy this map trimmed from it.
            internal LevelLayoutCreator Creator, Full;
            internal LevelLayout Plan;
            internal RoomPlan Start;
            internal RectInt Box;
            internal (Vector2Int at, int height) Exit;
            internal readonly Dictionary<int, HashSet<Vector2Int>> Solid = new Dictionary<int, HashSet<Vector2Int>>();
            internal string Name => $"{Level.displayName} {Lane + 1}";
        }

        internal sealed class Link
        {
            internal Part From, To;
            internal int Height;
            internal List<Vector2Int> Path;
            internal bool Crossing => From.Tier == To.Tier;
        }

        // Cells are 6 m. Hallways bend after this many cells where they can.
        private const int Straight = 5, Clear = 1, Half = 400;
        private static readonly Vector2Int[] Ways = { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left };
        private static readonly AccessTools.FieldRef<GeneratedLevel.Layer, List<HallChunk>> Chunks =
            AccessTools.FieldRefAccess<GeneratedLevel.Layer, List<HallChunk>>("hallChunks");
        private static RaidMap current;
        internal static bool Building => current != null;

        internal readonly Part[] Parts;
        internal readonly List<Link> Links = new List<Link>();
        internal readonly List<string> Missing = new List<string>();
        internal readonly List<FacilitySpawnRoom> Starts = new List<FacilitySpawnRoom>();
        private LevelLayout whole;
        // One more than the index of the part that owns a cell. Zero is free.
        private int[,] owner;
        private bool[,] near;
        private Part filling;
        internal Part Filling => filling;
        internal float CellSize => Parts[0].Plan.cellSize;
        // Set for a real raid. The lab builds maps without one.
        internal RaidMode Raid;
        // What the game would add to each facility, such as a trapped shopkeeper's room.
        internal readonly (FacilityLevel Level, LevelLayoutModifier[] Mods)[] Mods;
        internal static RoomPlan EndRoom(Part part) => Room(part, "endRoom");

        // Each section is one facility made of one to three pieces.
        internal RaidMap((FacilityLevel level, int pieces)[] sections)
        {
            var copy = AccessTools.Method(typeof(object), "MemberwiseClone");
            // A creator holds one plan at a time, so every piece gets its own copy.
            Parts = sections.SelectMany((s, tier) => (s.pieces == 1 ? new[] { 1 } : Enumerable.Range(0, s.pieces))
                .Select(lane => new Part { Lane = lane, Tier = tier, Level = s.level, Creator = (LevelLayoutCreator)copy.Invoke(s.level.layout, null) })).ToArray();
            for (int i = 0; i < Parts.Length; ++i) Parts[i].Index = i;
            foreach (var part in Parts) part.Shared = Parts.Any(p => p.Level == part.Level && p.Tier != part.Tier);
            Mods = sections.Select(s => s.level).Distinct().Select(l => (l, l.layoutMods ?? Array.Empty<LevelLayoutModifier>())).ToArray();
            // One squad arrives in the Reach's own cavern, the others the way later levels do.
            // Which squad it is changes with the seed.
            var cavern = Parts.FirstOrDefault(p => p.Creator is LevelLayoutCreatorSimpleBranch);
            var arrival = Parts.FirstOrDefault(p => !(p.Creator is LevelLayoutCreatorSimpleBranch))?.Creator;
            if (arrival != null)
                foreach (var part in Parts.Where(p => p != cavern && p.Creator is LevelLayoutCreatorSimpleBranch))
                    Arrival(part.Creator).SetValue(part.Creator, Arrival(arrival).GetValue(arrival));
            profile = Parts[0].Creator.profile;
        }

        private static FieldInfo Arrival(LevelLayoutCreator creator) => AccessTools.Field(creator.GetType(), "startRoomPool");

        // Puts the joined map in place of a level's own layout until the
        // returned action is called.
        internal static RaidMap Install(FacilityLevel host, (FacilityLevel level, int pieces)[] sections, out Action restore)
        {
            var layout = host.layout;
            var mods = host.layoutMods;
            var map = new RaidMap(sections);
            float cell = map.profile.GetAsset().cellSize;
            foreach (var part in map.Parts)
                if (part.Creator.profile.GetAsset().cellSize != cell)
                    throw new InvalidOperationException($"Invalid cell size in {part.Level.displayName}. Expected {cell}.");
            host.layout = map;
            host.layoutMods = Array.Empty<LevelLayoutModifier>();
            current = map;
            restore = () => { host.layout = layout; host.layoutMods = mods; if (current == map) current = null; };
            return map;
        }

        private static readonly MethodInfo Copy = AccessTools.Method(typeof(object), "MemberwiseClone");

        // Whole facilities make a raid too long. The rooms a facility is known for always
        // stay: the stilts cavern, the Habs hub and quarters, a warehouse with a pit and the
        // stairs between them, the sunken and raised offices, one two-story Reach room and its
        // checkpoint, shops and ways out. Every other room may be missing. No bathrooms.
        private static void Trim(Part part, int seed)
        {
            part.Full ??= part.Creator;
            var random = new System.Random(unchecked(seed ^ 0x5452494D));
            var c = part.Creator = (LevelLayoutCreator)Copy.Invoke(part.Full, null);
            FieldInfo Field(string name) => AccessTools.Field(c.GetType(), name) ?? throw new InvalidOperationException("Map setting changed: " + name);
            int Some(int count) => part.Shared ? 0 : Enumerable.Range(0, System.Math.Max(0, count)).Count(_ => random.Next(2) == 0);
            void Rooms(string name, int always)
            {
                int count = (int)Field(name).GetValue(c);
                Field(name).SetValue(c, System.Math.Min(count, always) + Some(count - always));
            }
            Field("roomSpacing").SetValue(c, (float)Field("roomSpacing").GetValue(c) * (c is LevelLayoutCreatorHabs ? .7f : .6f));
            Rooms("supplyRoomCount", 0);
            if (Field("bathroomGenerator").GetValue(c) is LevelLayoutUtils.BathroomGenerator baths)
            {
                baths = (LevelLayoutUtils.BathroomGenerator)Copy.Invoke(baths, null);
                // Only along these halls, and there are none.
                baths.restrictToCertainHallTilesets = true;
                baths.validHallTilesets = Array.Empty<ExternalReference<HallwayTileset>>();
                Field("bathroomGenerator").SetValue(c, baths);
            }
            switch (c)
            {
                case LevelLayoutCreatorLoop: Rooms("loopRoomCount", 3); break;
                case LevelLayoutCreatorLinear2Layer:
                    // Every room pair keeps its own staircase.
                    Rooms("linearRoomCount", 1);
                    Field("connectionLocations").SetValue(c, Enumerable.Range(1, (int)Field("linearRoomCount").GetValue(c) - 1).ToArray());
                    break;
                case LevelLayoutCreatorStilts:
                    Rooms("stiltRoomCount", 1);
                    // Its other rooms are the Offices' checkpoints. The section behind it has better ones.
                    foreach (var name in new[] { "startIntermediateRoomChance", "middleIntermediateRoomChance", "endIntermediateRoomChance", "intermediateSupplyRoomChance" })
                        Field(name).SetValue(c, 0f);
                    break;
                case LevelLayoutCreatorSimpleBranch:
                    foreach (var (name, always) in new[] { ("branchRoomPoolsRight", part.Lane == 1 ? 2 : 1), ("branchRoomPoolsLeft", 0) })
                    {
                        var pools = (ExternalReference<RoomPool>[])Field(name).GetValue(c);
                        Field(name).SetValue(c, pools.Where((_, i) => i < always || random.Next(2) == 0).ToArray());
                    }
                    break;
            }
        }

        internal Part At(Vector2Int c)
        {
            int x = c.x + Half, y = c.y + Half;
            return x < 0 || y < 0 || x >= Half * 2 || y >= Half * 2 || owner[x, y] == 0 ? null : Parts[owner[x, y] - 1];
        }

        // Plans a few maps and keeps the best woven one. The same seed always
        // gives the same map, so host and guests agree.
        public override async Awaitable<LevelLayout> CreateLevelLayout(LevelProfile level, int seed, bool debugStep, IProgress<float> progress)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int best = -1;
            Kept kept = null;
            float lowest = float.MaxValue;
            Exception failure = null;
            for (int i = 0; i < Tries; ++i)
            {
                try
                {
                    await Weave(level, unchecked(seed + i * 104729), debugStep, progress);
                    float cost = Cost();
                    if (cost < lowest) { lowest = cost; best = i; kept = new Kept(this); }
                }
                catch (NoRoomException ex) { failure = ex; }
            }
            if (best < 0) throw failure;
            kept.Restore(this);
            Chosen = (best, lowest, Cost());
            whole = Merge(level);
            Raid?.PlaceExits(whole, seed);
            Debug.Log($"[Raid] Planned the map in {clock.ElapsedMilliseconds} ms.");
            try { LightPoints.Ahead(40); } catch (Exception error) { Debug.LogWarning("[Raid] Light points load later: " + error.Message); }
            return whole;
        }

        // The best map so far. Every try makes new plans and new copies of the creators,
        // so remembering them is enough.
        private sealed class Kept
        {
            private readonly (LevelLayoutCreator creator, LevelLayout plan, RoomPlan start, RectInt box, (Vector2Int, int) exit, Dictionary<int, HashSet<Vector2Int>> solid)[] parts;
            private readonly Link[] links;
            private readonly string[] missing;
            private readonly int[,] owner;
            private readonly bool[,] near;

            internal Kept(RaidMap map)
            {
                parts = map.Parts.Select(p => (p.Creator, p.Plan, p.Start, p.Box, p.Exit, new Dictionary<int, HashSet<Vector2Int>>(p.Solid))).ToArray();
                links = map.Links.ToArray();
                missing = map.Missing.ToArray();
                owner = map.owner;
                near = map.near;
            }

            internal void Restore(RaidMap map)
            {
                for (int i = 0; i < parts.Length; ++i)
                {
                    var part = map.Parts[i];
                    (part.Creator, part.Plan, part.Start, part.Box, part.Exit, _) = parts[i];
                    part.Solid.Clear();
                    foreach (var height in parts[i].solid) part.Solid[height.Key] = height.Value;
                }
                map.Links.Clear();
                map.Links.AddRange(links);
                map.Missing.Clear();
                map.Missing.AddRange(missing);
                map.owner = owner;
                map.near = near;
            }
        }

        private const int Tries = 8;
        internal (int attempt, float cost, float again) Chosen;
        private sealed class NoRoomException : Exception { internal NoRoomException(string text) : base(text) { } }

        // Long hallways and missing crossings cost, extra crossings pay.
        private float Cost()
        {
            var size = Bound(Parts.SelectMany(p => new[] { p.Box.min, p.Box.max })).size;
            return Missing.Count * 150 + (size.x + size.y) * .5f + Links.Sum(l => l.Crossing ? Mathf.Max(0, l.Path.Count - 8) - 8 : Mathf.Max(0, l.Path.Count - 8) * 1.5f);
        }

        private async Awaitable Weave(LevelProfile level, int seed, bool debugStep, IProgress<float> progress)
        {
            foreach (var part in Parts) { part.Plan = null; part.Box = default; part.Solid.Clear(); }
            Links.Clear();
            Missing.Clear();
            Starts.Clear();
            owner = new int[Half * 2, Half * 2];
            near = new bool[Half * 2, Half * 2];
            int tiers = Parts.Max(p => p.Tier) + 1;
            for (int tier = 0; tier < tiers; ++tier)
            {
                var section = Parts.Where(p => p.Tier == tier).ToArray();
                var last = Parts.Where(p => p.Tier == tier - 1).ToArray();
                // The middle piece goes first and the others close in around it.
                foreach (var part in section.OrderBy(p => p.Lane == 1 ? 0 : 1))
                {
                    Trim(part, unchecked(seed + part.Index * 7919));
                    part.Plan = await part.Creator.CreateLevelLayout(level, unchecked(seed + part.Index * 7919), debugStep, progress);
                    var start = Room(part, "startRoom");
                    if (tier == 0) part.Start = start; else Remove(part, start);
                    bool leads = tier < tiers - 1;
                    if (leads)
                    {
                        var end = Room(part, "endRoom");
                        part.Exit = Openings(end).First();
                        Remove(part, end);
                    }
                    Settle(part, last, start);
                    if (!leads) continue;
                    part.Exit = (part.Exit.at + moved, part.Exit.height + raised);
                }
                // Fuse the pieces with as many short openings as fit.
                for (int round = 0; round < 5; ++round)
                    for (int i = 1; i < section.Length; ++i)
                        for (int k = 0; k < i; ++k)
                        {
                            var seam = Cross(new[] { section[k] }, new[] { section[i] }, round == 0 && (section[k].Lane == 1 || section[i].Lane == 1) ? 120 : 40, 5);
                            if (seam != null) Add(seam);
                        }
                foreach (var part in section.Where(p => section.Length > 1 && !Links.Any(l => l.Crossing && (l.From == p || l.To == p)))) Missing.Add($"way across to {part.Name}");
                // Three ways from every section into the next, well apart. The Stilts have
                // one door on each side, so there one way is enough.
                bool funnel = last.Concat(section).Any(p => p.Funnel);
                if (tier == 0) continue;
                while (Links.Count(l => l.From.Tier == tier - 1 && l.To.Tier == tier) < 3)
                {
                    var way = Cross(last, section, 200, 12) ?? Cross(last, section, 200, 6) ?? Cross(last, section, 200, 3) ?? Cross(last, section, 200, 6, 1);
                    if (way == null && funnel) break;
                    if (way == null) { Missing.Add($"third way into {section[0].Level.displayName}"); break; }
                    Add(way);
                }
                foreach (var part in last) Trim(part);
            }
        }

        // Takes back the hallway that led to a removed end room when no way
        // starts there.
        private void Trim(Part part)
        {
            var layer = part.Plan.layers.First(l => l.verticalPosition == part.Exit.height);
            var cut = new HashSet<Vector2Int>();
            var at = part.Exit.at;
            while (layer.grid.ReadCell(at).value == GridValue.Hallway && !Links.Any(l => l.Height == part.Exit.height && l.Path.Contains(at)))
            {
                int edges = layer.grid.ReadCell(at).edges;
                int way = Enumerable.Range(0, 4).FirstOrDefault(i => (edges & 0x80 >> i) != 0);
                if (edges != 0x80 >> way) break;
                layer.grid.WriteCell(at, new Cell(GridValue.Empty));
                cut.Add(at);
                at += Ways[way];
                var next = layer.grid.ReadCell(at);
                next.edges &= (byte)~(0x80 >> (way + 2) % 4);
                layer.grid.WriteCell(at, next);
            }
            if (cut.Count > 0) foreach (var cells in Remembered(part)) cells.RemoveAll(cut.Contains);
        }

        private Vector2Int moved;
        private int raised;

        // Finds the best free spot for a part and joins it to the tier before.
        private void Settle(Part part, Part[] last, RoomPlan start)
        {
            var cells = Cells(part.Plan);
            var box = Bound(cells);
            var entries = Openings(start).ToArray();
            moved = Vector2Int.zero;
            raised = 0;
            List<Vector2Int> path = null;
            var middle = Parts.FirstOrDefault(p => p.Tier == part.Tier && p != part && p.Plan != null && p.Box.width > 0);
            int side = part.Lane == 0 ? -1 : 1;
            // How far a piece would lie from the middle one, and on its own side.
            float Apart(Vector2Int by)
            {
                var gap = box.center + by - middle.Box.center;
                return gap.magnitude + (gap.x * side < 6 ? 20 : 0);
            }
            bool Fits(Vector2Int by)
            {
                foreach (var c in cells) if (near[c.x + by.x + Half, c.y + by.y + Half]) return false;
                return true;
            }
            int floor = last.Length > 0 ? last[0].Exit.height : 0;
            // A way may start at any hallway of the section before.
            var doors = new HashSet<Vector2Int>(last.SelectMany(p => p.Plan.layers).Where(l => l.verticalPosition == floor).SelectMany(l => Halls(l.grid)));
            if (last.Length == 0)
            {
                if (middle != null)
                    // Against the middle piece, as close as it goes.
                    moved = Around(Vector2Int.zero, 60).OrderBy(Apart).First(Fits);
            }
            else
            {
                raised = floor - entries[0].height;
                // How far the exit's surroundings reach over free cells.
                var far = Flood(doors, c => Open(c, floor), 100);
                int edge = last.Max(p => p.Box.yMax);
                float across = last.Average(p => p.Box.center.x);
                var walls = new[] { Walls(part.Plan, entries[0].height), Walls(part.Plan, entries[0].height, false) };
                float Score(Vector2Int by)
                {
                    int walk = far[entries[0].at + by];
                    // Forward, out of the section before, and against its own section.
                    float ahead = Mathf.Max(0, edge - 5 - (box.yMin + by.y)) * 1.5f;
                    return Mathf.Max(0, walk - 5) * .6f + ahead + (middle == null ? Mathf.Abs(box.center.x + by.x - across) * .5f : Apart(by) * 1.5f);
                }
                // Rooms close together can shut the entrance in. Then the hallway may
                // touch their walls.
                foreach (var (reach, solid) in walls.SelectMany(w => new[] { (24, w), (50, w), (100, w) }))
                {
                    int tries = 0;
                    foreach (var by in far.Where(f => f.Value <= reach).Select(f => f.Key - entries[0].at).OrderBy(Score).Where(Fits))
                    {
                        if (++tries > 80) break;
                        var goal = entries[0].at + by;
                        // A quick look first. The search with bends is slow when there is no way.
                        if (!Flood(new[] { goal }, c => Open(c, floor) && !solid.Contains(c - by), reach, doors).Keys.Any(doors.Contains)) continue;
                        path = Route(doors, c => c == goal, c => !Open(c, floor) || solid.Contains(c - by), reach * 4);
                        if (path == null) continue;
                        moved = by;
                        break;
                    }
                    if (path != null) break;
                }
                if (path == null) throw new NoRoomException($"No room for {part.Name}. Reachable {far.Count}, fitting {far.Keys.Count(k => Fits(k - entries[0].at))}, entry {entries[0].at} in {box}");
            }
            Move(part, moved, raised);
            foreach (var c in cells) Take(c + moved, part);
            part.Box = new RectInt(box.min + moved, box.size);
            if (last.Length == 0) return;
            var from = At(path[0]);
            Add(new Link { From = from, To = part, Height = floor, Path = path });
            // A start room can have led to several halls.
            foreach (var entry in entries.Skip(1))
            {
                var goal = entry.at + moved;
                var more = Route(path, c => c == goal, c => !Open(c, entry.height + raised));
                if (more == null) Missing.Add($"second way into {part.Name}");
                else Add(new Link { From = from, To = part, Height = entry.height + raised, Path = more });
            }
        }

        // The shortest free way between two groups of pieces that keeps its ends
        // away from the ways they already have.
        private Link Cross(Part[] from, Part[] to, int limit, int spread, int near = 0)
        {
            var used = Links.Where(l => from.Contains(l.From) && to.Contains(l.To)).SelectMany(l => new[] { l.Path[0], l.Path.Last() }).ToArray();
            HashSet<Vector2Int> Ends(Part[] parts, int height, int apart) => new HashSet<Vector2Int>(parts.SelectMany(p => p.Plan.layers)
                .Where(l => l.verticalPosition == height).SelectMany(l => Halls(l.grid)).Where(c => used.All(u => (u - c).sqrMagnitude >= apart * apart)));
            List<Vector2Int> best = null;
            int height = 0;
            foreach (int h in from.SelectMany(p => p.Plan.layers).Select(l => l.verticalPosition).Distinct())
            {
                var goals = Ends(to, h, near > 0 ? near : spread);
                if (goals.Count == 0) continue;
                var path = Route(Ends(from, h, spread), goals.Contains, c => !Open(c, h), limit);
                if (path == null || best != null && best.Count <= path.Count) continue;
                best = path;
                height = h;
            }
            return best == null ? null : new Link { From = At(best[0]), To = At(best.Last()), Height = height, Path = best };
        }

        private void Add(Link link)
        {
            Links.Add(link);
            foreach (var c in link.Path)
            {
                if (Free(c)) Take(c, link.From);
                // Over another part's lower floor, that part has to know.
                for (int h = link.Height - 1; h <= link.Height + 1; ++h) Solid(At(c), h).Add(c);
            }
        }

        private bool Free(Vector2Int c) => owner[c.x + Half, c.y + Half] == 0;

        // Nothing at this height, though there may be rooms far above or below.
        private bool Open(Vector2Int c, int height) => Free(c) || !Solid(At(c), height).Contains(c);

        private static HashSet<Vector2Int> Solid(Part part, int height) =>
            part.Solid.TryGetValue(height, out var solid) ? solid : part.Solid[height] = Walls(part.Plan, height);

        // Everything a plan has at one height. Hallways also need the next
        // height up to be free.
        private static HashSet<Vector2Int> Walls(LevelLayout plan, int height, bool borders = true)
        {
            var solid = new HashSet<Vector2Int>();
            foreach (var room in plan.rooms.Where(r => Reaches(r, height) || Reaches(r, height + 1)))
            {
                var b = room.Bounds2D;
                for (int x = b.Min.x; x <= b.Max.x; ++x) for (int y = b.Min.y; y <= b.Max.y; ++y) solid.Add(new Vector2Int(x, y));
            }
            foreach (var layer in plan.layers.Where(l => l.verticalPosition == height || l.verticalPosition == height + 1))
                solid.UnionWith(layer.grid.AllCoords().Where(c => layer.grid.ReadCell(c).value != GridValue.Empty && (borders || layer.grid.ReadCell(c).value != GridValue.RoomBorder)));
            return solid;
        }

        private void Take(Vector2Int c, Part part)
        {
            owner[c.x + Half, c.y + Half] = part.Index + 1;
            for (int x = -Clear; x <= Clear; ++x) for (int y = -Clear; y <= Clear; ++y) near[c.x + x + Half, c.y + y + Half] = true;
        }

        // Steps over open cells, until one of the wanted cells is reached.
        private static Dictionary<Vector2Int, int> Flood(IEnumerable<Vector2Int> from, Func<Vector2Int, bool> open, int depth, HashSet<Vector2Int> until = null)
        {
            var far = new Dictionary<Vector2Int, int>();
            var queue = new Queue<Vector2Int>();
            bool found = false;
            foreach (var c in from) { far[c] = 0; queue.Enqueue(c); }
            while (queue.Count > 0 && !found)
            {
                var c = queue.Dequeue();
                foreach (var way in Ways)
                {
                    var next = c + way;
                    bool wanted = until != null && until.Contains(next);
                    if (far[c] >= depth || far.ContainsKey(next) || !wanted && !open(next)) continue;
                    far[next] = far[c] + 1;
                    queue.Enqueue(next);
                    found |= wanted;
                }
            }
            return far;
        }

        private static IEnumerable<Vector2Int> Around(Vector2Int middle, int reach)
        {
            for (int x = -reach; x <= reach; ++x) for (int y = -reach; y <= reach; ++y) yield return middle + new Vector2Int(x, y);
        }

        private static IEnumerable<Vector2Int> Halls(Grid<Cell> grid) => grid.AllCoords().Where(c => grid.ReadCell(c).value == GridValue.Hallway);

        // The shortest hallway over free cells that prefers a bend to a long
        // straight. The first and last cells may be taken.
        private List<Vector2Int> Route(IEnumerable<Vector2Int> from, Func<Vector2Int, bool> goal, Func<Vector2Int, bool> blocked, int limit = 100)
        {
            search.Begin();
            var open = new List<int>[limit + 16];
            void Push(int slot, int price) { search.Cost[slot] = price; (open[price] ??= new List<int>()).Add(slot); }
            foreach (var c in from)
            {
                int slot = search.Slot(Search.Pack(c, -1, 0), out _);
                search.Back[slot] = -1;
                Push(slot, 0);
            }
            for (int price = 0; price < limit; ++price)
                for (int i = 0; open[price] != null && i < open[price].Count; ++i)
                {
                    int slot = open[price][i];
                    if (search.Cost[slot] < price) continue;
                    var (here, facing, straight) = Search.Unpack(search.Keys[slot]);
                    var known = search.Look(here, goal, blocked);
                    if (known.goal && facing >= 0)
                    {
                        var path = new List<Vector2Int>();
                        for (int step = slot; step >= 0; step = search.Back[step]) path.Add(Search.Unpack(search.Keys[step]).at);
                        path.Reverse();
                        return path;
                    }
                    if (facing >= 0 && known.blocked && search.Cost[slot] > 0) continue;
                    for (int way = 0; way < 4; ++way)
                    {
                        if (facing >= 0 && way == (facing + 2) % 4) continue;
                        var at = here + Ways[way];
                        var ahead = search.Look(at, goal, blocked);
                        if (ahead.blocked && !ahead.goal) continue;
                        int run = way == facing ? Mathf.Min(straight + 1, Straight + 1) : 1;
                        int sum = price + 2 + (run > Straight ? 5 : 0) + (facing >= 0 && way != facing ? 1 : 0);
                        int next = search.Slot(Search.Pack(at, way, run), out bool seen);
                        if (seen && search.Cost[next] <= sum) continue;
                        search.Back[next] = slot;
                        Push(next, sum);
                    }
                }
            return null;
        }

        // What a search knows: the price of each state, where it came from, and which
        // cells are taken or wanted. One map plans hundreds of hallways, so it is kept.
        private static readonly Search search = new Search();
        private sealed class Search
        {
            internal int[] Keys = new int[1 << 16], Cost = new int[1 << 16], Back = new int[1 << 16];
            private int[] table = new int[1 << 18];
            private int count;
            private readonly byte[] cells = new byte[Half * Half * 4];
            private readonly List<int> looked = new List<int>();

            internal void Begin()
            {
                if (count > 0) Array.Clear(table, 0, table.Length);
                foreach (int cell in looked) cells[cell] = 0;
                looked.Clear();
                count = 0;
            }

            internal static int Pack(Vector2Int at, int way, int run) => (((at.x + Half) * Half * 2 + at.y + Half) * 5 + way + 1) * 8 + run;
            internal static (Vector2Int at, int way, int run) Unpack(int key)
            {
                int cell = key / 40;
                return (new Vector2Int(cell / (Half * 2) - Half, cell % (Half * 2) - Half), key / 8 % 5 - 1, key % 8);
            }

            internal (bool goal, bool blocked) Look(Vector2Int at, Func<Vector2Int, bool> goal, Func<Vector2Int, bool> blocked)
            {
                int cell = (at.x + Half) * Half * 2 + at.y + Half, known = cells[cell];
                if (known == 0)
                {
                    known = 1 | (goal(at) ? 2 : 0) | (blocked(at) ? 4 : 0);
                    cells[cell] = (byte)known;
                    looked.Add(cell);
                }
                return ((known & 2) != 0, (known & 4) != 0);
            }

            internal int Slot(int key, out bool seen)
            {
                int place = Find(key);
                seen = table[place] != 0;
                if (seen) return table[place] - 1;
                if (count == Keys.Length)
                {
                    int more = count * 2;
                    Array.Resize(ref Keys, more);
                    Array.Resize(ref Cost, more);
                    Array.Resize(ref Back, more);
                    table = new int[more * 4];
                    for (int i = 0; i < count; ++i) table[Find(Keys[i])] = i + 1;
                    place = Find(key);
                }
                Keys[count] = key;
                table[place] = ++count;
                return count - 1;
            }

            // The place of a key, or the free one where it belongs.
            private int Find(int key)
            {
                int place = (int)((uint)key * 2654435769u >> 8) & table.Length - 1;
                while (table[place] != 0 && Keys[table[place] - 1] != key) place = place + 1 & table.Length - 1;
                return place;
            }
        }

        public override async Awaitable PreBakeHallLighting(GeneratedLevel level, int seed, bool debugStep, IProgress<float> progress, CancellationToken cancel)
        {
            Adopt();
            foreach (var part in Parts)
            {
                var restore = Narrow(level, part);
                try { await part.Creator.PreBakeHallLighting(level, unchecked(seed + part.Index * 7919), debugStep, progress, cancel); }
                finally { restore(); }
            }
        }

        // Every raid has the same amount of loot, whichever facilities it got: what the game gives levels 1, 2 or 3, and 4.
        // Sections behind each other at the end share theirs by the size of their rooms.
        private int Money(Part part)
        {
            if (part.Tier == 0) return 15000;
            if (part.Tier == 1) return 20000 / Parts.Count(p => p.Tier == 1);
            float Room(Part p) => System.Math.Max(1, p.Plan.rooms.Sum(r => r.profile.lootBudgetWeight));
            return (int)(22000 * Room(part) / Parts.Where(p => p.Tier > 1).Sum(Room));
        }

        public override async Awaitable PostGenerateLevel(GeneratedLevel level, FacilityLootTableDef loot, LootBudget budget, int seed, bool debugStep, IProgress<float> progress, CancellationToken cancel)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var part in Parts)
            {
                // The first part keeps the table the game chose for this visit,
                // with the weather's extra loot.
                bool chosen = part.Index == 0 && Raid == null;
                var table = chosen ? loot : part.Level.lootTable.GetAsset();
                var money = chosen ? budget : new LootBudget { RemainingBudget = table.TotalBudget, BaseBudgetValue = table.BaseBudgetValue };
                if (Raid != null) money.RemainingBudget = Money(part);
                var restore = Narrow(level, part);
                try { await part.Creator.PostGenerateLevel(level, table, money, unchecked(seed + part.Index * 7919), debugStep, progress, cancel); }
                finally { restore(); }
            }
            if (Raid == null) return;
            Raid.Populate(whole, seed);
            EveryStart.Use(Raid.OwnStart(this));
            Debug.Log($"[Raid] Loot worth {string.Join(", ", Parts.Select(p => $"{p.Name} {Money(p)}"))}.");
            Debug.Log($"[Raid] Filled the map in {clock.ElapsedMilliseconds} ms.");
        }

        public override void Cleanup()
        {
            foreach (var part in Parts) part.Creator.Cleanup();
        }

        private static RoomPlan Room(Part part, string name) =>
            AccessTools.Field(part.Creator.GetType(), name)?.GetValue(part.Creator) as RoomPlan ??
            throw new InvalidOperationException($"Missing {name} in {part.Level.displayName}.");

        private static IEnumerable<(Vector2Int at, int height)> Openings(RoomPlan room) =>
            room.profile.entrances.Where(room.IsEntranceOpen).Select(e => (room.GetEntranceCoord(e), room.verticalPosition + e.verticalPosition));

        private static HashSet<Vector2Int> Cells(LevelLayout plan)
        {
            var cells = new HashSet<Vector2Int>();
            foreach (var room in plan.rooms)
            {
                var b = room.ExpandedBounds(1);
                for (int x = b.Min.x; x <= b.Max.x; ++x) for (int y = b.Min.y; y <= b.Max.y; ++y) cells.Add(new Vector2Int(x, y));
            }
            foreach (var layer in plan.layers) cells.UnionWith(Halls(layer.grid));
            return cells;
        }

        private static RectInt Bound(IEnumerable<Vector2Int> cells)
        {
            var low = cells.Aggregate(Vector2Int.Min);
            return new RectInt(low, cells.Aggregate(Vector2Int.Max) - low + Vector2Int.one);
        }

        private static void Move(Part part, Vector2Int by, int up)
        {
            foreach (var room in part.Plan.rooms) { room.position += by; room.verticalPosition += up; }
            foreach (var layer in part.Plan.layers)
            {
                var old = layer.grid;
                layer.grid = new Grid<Cell>(old.size, old.offset + by);
                foreach (var c in old.AllCoords()) layer.grid.WriteCell(c + by, old.ReadCell(c));
                layer.verticalPosition += up;
            }
            part.Plan.heightMin += up;
            part.Plan.heightMax += up;
            foreach (var cells in Remembered(part)) for (int i = 0; i < cells.Count; ++i) cells[i] += by;
        }

        // The lists of hallway cells a creator keeps for patrols.
        private static List<List<Vector2Int>> Remembered(Part part)
        {
            var lists = new List<List<Vector2Int>>();
            void Note(List<Vector2Int> cells) { if (cells != null && !lists.Any(l => ReferenceEquals(l, cells))) lists.Add(cells); }
            foreach (var field in part.Creator.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                switch (field.GetValue(part.Creator))
                {
                    case List<Vector2Int> cells: Note(cells); break;
                    case List<LevelLayoutUtils.PatrolHall> halls: foreach (var hall in halls) Note(hall.path); break;
                }
            return lists;
        }

        private static bool Reaches(RoomPlan room, int height) =>
            height >= room.verticalPosition + room.profile.gridOffset.y && height <= room.verticalPosition + room.profile.GridMax.y;

        private LevelLayout Merge(LevelProfile level)
        {
            var all = Bound(Parts.SelectMany(p => new[] { p.Box.min, p.Box.max }).Concat(Links.SelectMany(l => l.Path)));
            var min = all.min - Vector2Int.one * 3;
            var size = all.size + Vector2Int.one * 6;
            var result = new LevelLayout(level) {
                rooms = Parts.SelectMany(p => p.Plan.rooms).ToList(),
                heightMin = Parts.Min(p => p.Plan.heightMin), heightMax = Parts.Max(p => p.Plan.heightMax)
            };
            result.layers = Parts.SelectMany(p => p.Plan.layers).Select(l => l.verticalPosition).Distinct().OrderByDescending(h => h)
                .Select(h => new LevelLayout.Layer(h) { grid = new Grid<Cell>(size, min) }).ToArray();
            foreach (var layer in result.layers)
                // Tall rooms also stand in the way of other facilities' floors.
                foreach (var room in result.rooms.Where(r => Reaches(r, layer.verticalPosition)))
                {
                    var b = room.Bounds2D;
                    for (int x = b.Min.x; x <= b.Max.x; ++x) for (int y = b.Min.y; y <= b.Max.y; ++y) layer.grid.WriteCell(x, y, new Cell(GridValue.Room));
                }
            foreach (var source in Parts.SelectMany(p => p.Plan.layers))
            {
                var grid = result.layers.Single(l => l.verticalPosition == source.verticalPosition).grid;
                foreach (var c in source.grid.AllCoords())
                {
                    var cell = source.grid.ReadCell(c);
                    if (cell.value != GridValue.Empty) grid.WriteCell(c, cell);
                }
            }
            foreach (var link in Links)
            {
                var grid = result.layers.Single(l => l.verticalPosition == link.Height).grid;
                LevelLayoutUtils.WriteHallway(link.Path, grid, grid.ReadCell(link.Path[0]).hallTileset, false);
            }
            Spread(new RectInt(min, size));
            return result;
        }

        // Gives every free cell to the closest part.
        private void Spread(RectInt area)
        {
            var queue = new Queue<Vector2Int>();
            foreach (var c in area.allPositionsWithin) if (!Free(c)) queue.Enqueue(c);
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                foreach (var way in Ways)
                {
                    var next = c + way;
                    if (!area.Contains(next) || !Free(next)) continue;
                    owner[next.x + Half, next.y + Half] = owner[c.x + Half, c.y + Half];
                    queue.Enqueue(next);
                }
            }
        }

        // Takes a room out of a plan and closes the doorways that led to it.
        private static void Remove(Part part, RoomPlan room)
        {
            part.Plan.rooms.Remove(room);
            var inner = room.Bounds2D;
            var outer = room.ExpandedBounds(1);
            foreach (var layer in part.Plan.layers.Where(l => Reaches(room, l.verticalPosition)))
                for (int x = outer.Min.x; x <= outer.Max.x; ++x)
                    for (int y = outer.Min.y; y <= outer.Max.y; ++y)
                    {
                        var at = new Vector2Int(x, y);
                        var cell = layer.grid.ReadCell(at);
                        if (cell.value == GridValue.Hallway)
                        {
                            for (int i = 0; i < 4; ++i)
                                if (inner.Contains(at + Ways[i])) cell.edges &= (byte)~(8 >> i);
                            layer.grid.WriteCell(at, cell);
                        }
                        else if (inner.Contains(at) || cell.value == GridValue.RoomBorder) layer.grid.WriteCell(at, new Cell(GridValue.Empty));
                    }
        }

        // The game adds small rooms along the halls after the layout is made.
        private void Adopt()
        {
            var known = new HashSet<RoomPlan>(Parts.SelectMany(p => p.Plan.rooms));
            foreach (var room in whole.rooms.Where(r => !known.Contains(r))) At(room.position)?.Plan.rooms.Add(room);
        }

        // Shows a creator only its own part of the finished level.
        private Action Narrow(GeneratedLevel level, Part part)
        {
            var layers = level.layers;
            var layout = level.layout;
            var own = part.Plan.layers.Select(l => level.layerLookup[l.verticalPosition]).ToArray();
            var saved = own.Select(l => (layer: l, l.grid, chunks: Chunks(l))).ToArray();
            foreach (var layer in own)
            {
                var full = layer.grid;
                var mine = full.AllCoords().Where(c => At(c) == part).ToArray();
                var box = Bound(mine);
                layer.grid = new Grid<Cell>(box.size, box.min);
                foreach (var c in mine)
                {
                    var cell = full.ReadCell(c);
                    // Two parts see a doorway on their border. One builds the door.
                    if (cell.value == GridValue.Hallway)
                        for (int i = 0; i < 4; ++i)
                            if ((cell.edges & 8 >> i) != 0 && full.ReadCell(c + Ways[i]).value == GridValue.Hallway && At(c + Ways[i])?.Index < part.Index)
                                cell.edges &= (byte)~(8 >> i);
                    layer.grid.WriteCell(c, cell);
                }
                Chunks(layer) = Chunks(layer).Where(h => At(h.bounds.Min) == part).ToList();
            }
            level.layers = own;
            level.layout = part.Plan;
            filling = part;
            return () => {
                filling = null;
                level.layers = layers;
                level.layout = layout;
                foreach (var s in saved) { s.layer.grid = s.grid; Chunks(s.layer) = s.chunks; }
            };
        }

        // Machines are looked up in the whole scene, so keep each facility to
        // its own.
        [HarmonyPatch(typeof(LevelLayoutUtils.VendoSpawner), nameof(LevelLayoutUtils.VendoSpawner.Spawn))]
        internal static class OwnMachines
        {
            private static void Prefix(ref LevelLayoutUtils.VendoSpawner.VendoPointFilter filter)
            {
                var map = current;
                var part = map?.filling;
                if (part == null) return;
                var asked = filter;
                float cell = part.Plan.cellSize;
                filter = p => map.At(LevelLayoutUtils.WorldPosToGridCoord(p.transform.position, cell)) == part && (asked == null || asked(p));
            }
        }

        // The game destroys a second start room. Make it forget the last one
        // before each room is created, and give it back the first at the end.
        [HarmonyPatch]
        internal static class EveryStart
        {
            private static readonly FieldInfo Known = AccessTools.Field(typeof(Singleton<FacilitySpawnRoom>), "_instance");

            private static MethodBase TargetMethod() => AccessTools.Method(AccessTools.Inner(typeof(GridLevelGenerator), "RoomLoader"), "Load");

            internal static void Use(FacilitySpawnRoom room) => Known.SetValue(null, room);

            private static void Prefix() { if (current != null) Known.SetValue(null, null); }

            private static void Postfix()
            {
                if (current == null) return;
                if (Known.GetValue(null) is FacilitySpawnRoom room && room && !current.Starts.Contains(room)) current.Starts.Add(room);
                if (current.Starts.Count > 0) Known.SetValue(null, current.Starts[0]);
            }
        }
    }
}
