using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.PCG;
using Footlong.ProcGen;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Starts, the three exits, the boss, the hot rooms and the alarms.
    internal sealed partial class RaidMode
    {
        private static readonly System.Reflection.FieldInfo endRoomLock = AccessTools.Field(typeof(LevelLayoutCreatorLinear2Layer), "endRoomLock"),
            bossSquad = AccessTools.Field(typeof(LevelLayoutCreatorLinear2Layer), "bossSquad"),
            bossPatrol = AccessTools.Field(typeof(LevelLayoutCreatorLinear2Layer), "bossPatrolBehavior"),
            exitGrinder = AccessTools.Field(typeof(FacilityLevelExit), "grinder"), exitIcon = AccessTools.Field(typeof(FacilityLevelExit), "mapIcon"),
            exitDoor = AccessTools.Field(typeof(FacilityLevelExit), "door"), exitTarget = AccessTools.Field(typeof(FacilityLevelExit), "destination"),
            secLocks = AccessTools.Field(typeof(Door), "secLocks");
        private ExternalReference<SecLockDef> card;
        private SosigSquadDef boss;
        private SosigBehaviorPatrol patrol;

        private void FindBoss(IEnumerable<FacilityLevel> levels)
        {
            foreach (var layout in levels.Where(l => l).Select(l => l.layout).OfType<LevelLayoutCreatorLinear2Layer>())
            {
                if (!((ExternalReference<SosigSquadDef>)bossSquad.GetValue(layout)).TryGetAsset(out var squad)) continue;
                boss = squad;
                card = (ExternalReference<SecLockDef>)endRoomLock.GetValue(layout);
                patrol = ((ExternalReference<SosigBehaviorPatrol>)bossPatrol.GetValue(layout)).GetAsset();
                return;
            }
            throw new InvalidOperationException("The game has no boss for a raid.");
        }

        // Called by the map while its plan can still grow: two small stations beside the halls.
        internal RoomPlan HiddenRoom, BossRoom, AlarmRoom;
        internal RaidMap.Part AlarmPart, BossPart;
        internal void PlaceExits(LevelLayout whole, int seed)
        {
            var random = new System.Random(unchecked(seed ^ 0x45584954));
            var station = ExternalReference<RoomProfile>.Create("extref://footlong.base/Room_Bunker_TrainstationWin").GetAsset();
            RoomPlan Place(int[] sections, string what)
            {
                foreach (var part in sections.SelectMany(s => map.Parts.Where(p => p.Tier == s).OrderBy(_ => random.Next())).ToArray())
                    foreach (var layer in whole.layers.Where(l => part.Plan.layers.Any(p => p.verticalPosition == l.verticalPosition)).OrderBy(_ => random.Next()).ToArray())
                    {
                        var halls = layer.grid.AllCoords().Where(c => layer.grid.ReadCell(c).value == GridValue.Hallway && map.At(c) == part).ToList();
                        if (halls.Count == 0 || !LevelLayoutUtils.TryPlaceSideRoom(halls, whole, layer, station, true, random.Next(), out var room)) continue;
                        whole.rooms.Add(room);
                        Debug.Log($"[Raid] {what} exit in {part.Name} at {room.position}.");
                        return room;
                    }
                throw new InvalidOperationException($"No room for the {what} exit.");
            }
            HiddenRoom = Place(random.Next(2) == 0 ? new[] { 0, 1, 2 } : new[] { 1, 0, 2 }, "hidden");
            BossRoom = Place(new[] { 1, 2, 0 }, "boss");
            // Only the last section still has its own way out.
            int end = map.Parts.Max(p => p.Tier);
            var deep = map.Parts.Where(p => p.Tier == end).ToArray();
            AlarmPart = deep[random.Next(deep.Length)];
            // Its creator forgets the room once the level stands.
            AlarmRoom = RaidMap.EndRoom(AlarmPart);
            // The boss is where the best loot is.
            BossPart = deep[random.Next(deep.Length)];
            PlaceCaptives(whole, seed);
            PlaceStarts(whole, seed);
        }

        // With more squads than the first section has starts, the others get the same kind of start room along the halls,
        // each as far from all the others as the map allows.
        internal readonly List<RoomPlan> MoreStarts = new List<RoomPlan>();
        private void PlaceStarts(LevelLayout whole, int seed)
        {
            MoreStarts.Clear();
            var first = map.Parts.Where(p => p.Start != null).Select(p => p.Start).ToList();
            int more = session.RaidStarts - first.Count;
            if (more <= 0) return;
            var random = new System.Random(unchecked(seed ^ 0x53544152));
            var profile = first.OrderBy(r => { var b = r.Bounds2D; return (b.Max.x - b.Min.x + 1) * (b.Max.y - b.Min.y + 1); }).First().profile;
            var others = new[] { HiddenRoom, BossRoom, AlarmRoom };
            Vector2 Middle(RoomPlan room) { var b = room.Bounds2D; return new Vector2(b.Min.x + b.Max.x, b.Min.y + b.Max.y) * .5f; }
            foreach (int apart in new[] { 12, 10, 8, 6, 5, 4 })
            {
                bool placed = true;
                while (more > 0 && placed)
                {
                    placed = false;
                    var taken = first.Concat(MoreStarts).ToArray();
                    foreach (var part in map.Parts.OrderBy(p => taken.Count(t => map.At(Vector2Int.RoundToInt(Middle(t))) == p)).ThenBy(p => p.Tier).ToArray())
                    {
                        foreach (var layer in whole.layers.Where(l => part.Plan.layers.Any(p => p.verticalPosition == l.verticalPosition)).OrderBy(_ => random.Next()).ToArray())
                        {
                            var halls = layer.grid.AllCoords().Where(c => layer.grid.ReadCell(c).value == GridValue.Hallway && map.At(c) == part &&
                                taken.All(t => (Middle(t) - c).sqrMagnitude >= apart * apart) && others.All(t => t == null || (Middle(t) - c).sqrMagnitude >= 16)).ToList();
                            if (halls.Count == 0 || !LevelLayoutUtils.TryPlaceSideRoom(halls, whole, layer, profile, true, random.Next(), out var room)) continue;
                            whole.rooms.Add(room);
                            MoreStarts.Add(room);
                            more--;
                            placed = true;
                            Debug.Log($"[Raid] Another start in {part.Name} at {room.position}, {taken.Min(t => (Middle(t) - Middle(room)).magnitude) * map.CellSize:F0} m from the next one.");
                            break;
                        }
                        if (placed) break;
                    }
                }
            }
            // Then some squads begin together.
            if (more > 0) Debug.LogWarning($"[Raid] No space for {more} more starts.");
        }

        // The level is built. Everybody does this the same way, before they compare doors.
        private FacilityLevelExit hidden, guarded, alarmed;
        private Door[] alarmDoors = Array.Empty<Door>(), bossDoors = Array.Empty<Door>();
        internal void Prepare()
        {
            if (map == null) return;
            FacilityLevelExit Hub(RoomPlan room) => room.instance.GetComponentsInChildren<FacilityLevelExit>(true)
                .FirstOrDefault(e => (FacilityLevelExit.Destination)exitTarget.GetValue(e) == FacilityLevelExit.Destination.Hub);
            var end = AlarmRoom;
            hidden = Hub(HiddenRoom);
            guarded = Hub(BossRoom);
            alarmed = Hub(end);
            if (!hidden || !guarded || !alarmed) throw new InvalidOperationException("A raid exit has no way out.");
            foreach (var exit in UnityEngine.Object.FindObjectsByType<FacilityLevelExit>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (exit == hidden || exit == guarded || exit == alarmed) { exit.SetDestinationHub(); continue; }
                exit.SetUnused();
                if (exitIcon.GetValue(exit) is FacilityMapIcon icon && icon) icon.gameObject.SetActive(false);
            }
            if (exitIcon.GetValue(hidden) is FacilityMapIcon secret && secret) secret.gameObject.SetActive(false);
            foreach (var exit in new[] { hidden, guarded, alarmed }) ((SosigGrinder)exitGrinder.GetValue(exit)).Locked = false;
            var every = UnityEngine.Object.FindObjectsByType<Door>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            Door[] Ways(RoomPlan room, FacilityLevelExit exit) => (room.entranceDoors ?? Array.Empty<Door>()).Append((Door)exitDoor.GetValue(exit))
                .Concat(room.profile.entrances.Select(e => Shared(every, room, e))).Where(d => d).Distinct().ToArray();
            bossDoors = Ways(BossRoom, guarded);
            alarmDoors = Ways(end, alarmed);
            foreach (var door in bossDoors) { door.SetSecLockDef(card); door.SetCoinLockCost(null); door.Lock(); }
            foreach (var door in alarmDoors) { door.SetSecLockDef(null); door.SetCoinLockCost(null); door.Lock(); }
            foreach (var door in Ways(HiddenRoom, hidden)) { door.SetSecLockDef(null); door.SetCoinLockCost(null); }
            int readers = bossDoors.Sum(d => secLocks.GetValue(d) is SecLockGroup group && group ? group.locks.Count(l => l && l.gameObject.activeInHierarchy) : 0);
            Debug.Log($"[Raid] Exits ready. Boss doors {bossDoors.Length} locked {bossDoors.Count(d => d.IsLocked)} readers {readers}. " +
                $"Alarm doors {alarmDoors.Length} locked {alarmDoors.Count(d => d.IsLocked)} in {AlarmPart.Name}. Loot tiers {Tiers()}. Vests {loot.Vests}, left out {loot.VestsTaken}. Hot rooms {hot.Count}.");
            if (!bossDoors.Any(d => d.IsLocked) || !alarmDoors.Any(d => d.IsLocked)) throw new InvalidOperationException("A raid exit cannot be locked.");
            if (readers == 0) throw new InvalidOperationException("The boss exit has no card reader.");
            foreach (var room in hot) Mark(room);
            FindGates();
        }

        // An entrance beside another doorway shares that one's door, and the room does not know it.
        private Door Shared(Door[] every, RoomPlan room, RoomProfile.Entrance entrance)
        {
            if (!room.IsEntranceOpen(entrance) || room.entranceDoors != null && room.entranceDoors[entrance.index]) return null;
            var at = room.GetEntranceCoordPrecise(entrance) * map.CellSize;
            float height = room.instance.transform.position.y;
            var near = every.Where(d => Mathf.Abs(d.transform.position.y - height) < 2.5f).OrderBy(d => (new Vector2(d.transform.position.x, d.transform.position.z) - at).sqrMagnitude).FirstOrDefault();
            float away = near ? (new Vector2(near.transform.position.x, near.transform.position.z) - at).magnitude : 99;
            Debug.Log($"[Raid] Shared door at an exit: {(near ? near.name : "none")} {away:0.00} m away.");
            return away < 1.5f ? near : null;
        }

        private string Tiers() => string.Join(" ", Enumerable.Range(0, 3).Select(s => string.Join("/", Enumerable.Range(0, 5).Select(t => loot.Rolled[s, t]))));

        // Each squad begins in another piece of the first section.
        internal static int StartOf(int squad, int seed, int starts) => (squad - 1 + (seed & 0xffff)) % starts;
        private static FacilitySpawnRoom[] InOrder(RaidMap level) =>
            level.Starts.Where(s => s).OrderBy(s => level.At(LevelLayoutUtils.WorldPosToGridCoord(s.transform.position, level.CellSize))?.Index ?? 99).ThenBy(s => s.transform.position.x).ThenBy(s => s.transform.position.z).ToArray();
        internal FacilitySpawnRoom OwnStart(RaidMap level)
        {
            var starts = InOrder(level);
            if (starts.Length < Mathf.Min(3, session.RaidStarts)) throw new InvalidOperationException($"Only {starts.Length} starts in this raid.");
            return starts[StartOf(Mathf.Max(1, session.OwnSquad), Facility.Run.seed, starts.Length)];
        }

        // Once everything stands. Guests remove enemies again and follow the host's.
        internal void Populate(LevelLayout whole, int seed)
        {
            PlayerView.WarmRaid();
            LockCaptives();
            // A guest would open every gun at the first bot it sees.
            if (guest) Debug.Log($"[Bots] Knows {BotGear.Arms.Count}, {BotGear.Big.Count} and {BotGear.Plain.Count} guns.");
            var random = new System.Random(unchecked(seed ^ 0x424f5353));
            var rooms = BossPart.Plan.rooms.Where(r => r.instance && r != HiddenRoom && r != BossRoom && r != BossPart.Start && !IsCaptive(r)).OrderBy(_ => random.Next()).Take(6).ToArray();
            LevelLayoutUtils.SpawnSquad(boss, patrol, LevelLayoutUtils.GetPatrolRouteThroughRooms(rooms, whole, 3, random.Next()), random.Next());
            foreach (var room in hot)
            {
                var part = map.At(room.position);
                if (part == null || !part.Level.alertResponseSosigs.TryGetAsset(out var pool)) continue;
                var points = LevelLayoutUtils.GetPatrolRouteThroughRooms(new[] { room }, whole, 4, random.Next());
                for (int i = 0; i < 2; i++)
                {
                    var guard = Singleton<AIManager>.I.SpawnSosig(pool.GetProfile(random.Next()).GetAsset(), points[i % points.Length], Quaternion.identity, part.Level.alertResponseTeam, false, random.Next());
                    ((SosigBehaviorPatrol)guard.brain.AddBehavior(patrol)).patrolRoute = LevelLayoutUtils.CreatePatrolRoute(points);
                }
            }
            Debug.Log($"[Raid] The boss walks through {BossPart.Name}.");
        }

        // The first section always has a few simple guns, so nobody is long without one.
        private const int Basics = 4;
        private int basics;
        private void StockBasics(RaidMap.Part part)
        {
            var random = new System.Random(unchecked(Facility.Run.seed + 7411 * (part.Index + 1)));
            var section = map.Parts.Where(p => p.Tier == 0).ToArray();
            int behind = section.Count(p => p.Index > part.Index), wanted = Mathf.CeilToInt(Basics / (float)section.Length);
            // The last piece makes up for the others.
            int goal = behind == 0 ? Basics : Mathf.Min(Basics, basics + wanted);
            var rooms = part.Plan.rooms.Where(r => r.instance && r != HiddenRoom && r != BossRoom && !IsCaptive(r)).OrderBy(_ => random.Next()).ToArray();
            // One in each room first.
            for (int round = 0; round < 3 && basics < goal; round++)
                foreach (var room in rooms)
                {
                    if (basics >= goal) break;
                    var points = room.instance.GetComponentsInChildren<LootPoint>().Where(p => p.Type == LootPointType.Loot && (p.lootClass == LootClass.Any || (p.lootClass & (LootClass.Firearm | LootClass.Weapon)) != 0)).OrderBy(_ => random.Next()).ToArray();
                    if (points.Length == 0) continue;
                    var context = new LootGenerationContext(random.Next()) { MaterialBudgetTotal = 100000, MaterialBudgetTarget = 1200 };
                    if (!loot.Generate(context, 1 + random.Next(2))) continue;
                    var gun = context.GeneratedLoot[0];
                    if (!points.Any(p => p.TryAddLootItem(gun))) continue;
                    foreach (var item in context.GeneratedLoot.Skip(1)) if (points.Any(p => p.TryAddLootItem(item))) { }
                    basics++;
                }
            Debug.Log($"[Raid] {basics} simple guns in the first section so far, after {part.Name}.");
        }

        // One room in each section rolls a tier higher and is guarded.
        private readonly List<RoomPlan> hot = new List<RoomPlan>();
        private static void StockHotRoom(GeneratedLevel __0)
        {
            var raid = Current;
            var part = raid?.map?.Filling;
            if (part != null && part.Tier == 0) raid.StockBasics(part);
            if (part == null || part.Lane != (Facility.Run.seed >> 4 & 0xff) % raid.map.Parts.Count(p => p.Tier == part.Tier) + raid.map.Parts.Where(p => p.Tier == part.Tier).Min(p => p.Lane) ||
                raid.hot.Any(r => raid.map.At(r.position)?.Tier == part.Tier)) return;
            var random = new System.Random(unchecked(Facility.Run.seed + 977 * part.Tier));
            foreach (var room in part.Plan.rooms.Where(r => r.instance && r != part.Start && r != raid.HiddenRoom && r != raid.BossRoom && !raid.IsCaptive(r)).Where(r => !r.profile.name.Contains("HallwayBreak") && !r.profile.name.Contains("Bathroom")).OrderBy(r => r.profile.name.Contains("Supply") ? 0 : 1).ThenBy(_ => random.Next()))
            {
                var points = room.instance.GetComponentsInChildren<LootPoint>().Where(p => p.Type == LootPointType.Loot && p.lootClass is LootClass.Any or LootClass.Firearm).ToArray();
                if (points.Length < 2) continue;
                int placed = 0;
                for (int i = 0; i < 2; i++)
                {
                    var context = new LootGenerationContext(random.Next());
                    raid.loot.Generate(context, raid.loot.Roll(part.Depth, context.Random, true));
                    foreach (var item in context.GeneratedLoot) if (points.OrderBy(_ => random.Next()).Any(p => p.TryAddLootItem(item))) placed++;
                }
                if (placed == 0) continue;
                raid.hot.Add(room);
                Debug.Log($"[Raid] Hot room {room.profile.name} in {part.Name}, {placed} items.");
                return;
            }
            Debug.LogWarning($"[Raid] No hot room in {part.Name}.");
        }

        private void Mark(RoomPlan room)
        {
            var icons = ContentLoadManager.GetAssetsOfType<MapIconDef>().Where(i => i).OrderBy(i => i.name, StringComparer.Ordinal).ToArray();
            // The game has no icon for this. Its own copy of the ammo icon gets a star.
            if (!hotIcon)
            {
                var usual = icons.FirstOrDefault(i => i.name == "MapIcon_Ammo") ?? icons.FirstOrDefault();
                if (!usual) return;
                hotIcon = UnityEngine.Object.Instantiate(usual);
                hotIcon.name = "MapIcon_HotRoom";
                star = Star();
            }
            var icon = hotIcon;
            var mark = new GameObject("Co-op hot room");
            mark.SetActive(false);
            mark.transform.SetParent(room.instance.transform, false);
            mark.transform.position = room.instance.GetComponentsInChildren<LootPoint>()[0].transform.position;
            var shown = mark.AddComponent<FacilityMapIcon>();
            AccessTools.Property(typeof(FacilityMapIcon), nameof(FacilityMapIcon.IconDef)).SetValue(shown, icon);
            var redraw = FacilityMapIcon.OnIconsChanged;
            FacilityMapIcon.OnIconsChanged = null;
            try { mark.SetActive(true); }
            finally { FacilityMapIcon.OnIconsChanged = redraw; }
            AccessTools.Property(typeof(FacilityMapIcon), nameof(FacilityMapIcon.Tex)).SetValue(shown, star);
            redraw?.Invoke();
            Debug.Log($"[Raid] Hot room on the map: {FacilityMapIcon.All.Contains(shown)} with {shown.Tex.name}.");
        }

        private static MapIconDef hotIcon;
        private static Texture2D star;
        private static Texture2D Star()
        {
            const int size = 128;
            var picture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "Hot room star", wrapMode = TextureWrapMode.Clamp };
            var dots = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + .5f) / size * 2 - 1, dy = (y + .5f) / size * 2 - 1;
                    // How far the edge of a five-pointed star is in this direction.
                    float turn = Mathf.Abs(Mathf.Repeat(Mathf.Atan2(dx, dy) / (Mathf.PI * .4f) + .5f, 1) - .5f) * Mathf.PI * .4f;
                    const float tip = .95f, notch = .38f, step = Mathf.PI * .2f;
                    float edge = tip * notch * Mathf.Sin(step) / (tip * Mathf.Sin(turn) + notch * Mathf.Sin(step - turn));
                    float inside = Mathf.Clamp01((edge - Mathf.Sqrt(dx * dx + dy * dy)) * size / 3 + .5f);
                    dots[y * size + x] = new Color32(255, 255, 255, (byte)(255 * inside));
                }
            picture.SetPixels32(dots);
            picture.Apply();
            return picture;
        }

        internal RaidMap TrialMap => map;
        // Each section calls its own people.
        private int alarmSection = -1;
        private object usualPool;
        private static void ChooseResponders(SecuritySystem __instance, Vector3? __0, float ___lastAlertStartTime, ref ExternalReference<SosigProfilePool> ___responseSosigs,
            ref int ___firstResponderCount, ref int ___maxResponderCount, ref AIManager.Team ___sosigTeam)
        {
            var raid = Current;
            if (raid?.map == null || Time.timeSinceLevelLoad < ___lastAlertStartTime + 5) return;
            var at = __0 ?? Singleton<Player>.I.transform.position;
            var part = raid.map.At(LevelLayoutUtils.WorldPosToGridCoord(at, raid.map.CellSize));
            if (part == null) return;
            raid.usualPool ??= ___responseSosigs;
            ___responseSosigs = part.Level.alertResponseSosigs.TryGetAsset(out _) ? part.Level.alertResponseSosigs : (ExternalReference<SosigProfilePool>)raid.usualPool;
            ___firstResponderCount = part.Level.firstAlertResponderCount;
            ___maxResponderCount = part.Level.maxAlertResponderCount;
            ___sosigTeam = part.Level.alertResponseTeam;
            if (raid.alarmSection != part.Tier && SecuritySystem.AlertActive) __instance.CancelAlert();
            raid.alarmSection = part.Tier;
            Debug.Log($"[Raid] Alarm in {part.Name}, up to {part.Level.maxAlertResponderCount} responders.");
        }

        // The last exit: its button starts a siren, and the door opens when that ends.
        internal static int UnlockMs = 60000;
        internal Door TrialDoor => alarmDoors[0];
        internal SosigGrinder TrialExit(bool last) => (SosigGrinder)exitGrinder.GetValue(last ? alarmed : hidden);
        internal bool SirenPlays => siren && siren.isPlaying;
        private long unlockAt, nextCall;
        private AudioSource siren;
        internal static bool Alarmed(Door door) => Current is { } raid && door && raid.alarmDoors.Contains(door) && door.IsLocked;
        internal static void Touched(Door door) { if (Alarmed(door)) current.StartExit(); }
        private void StartExit()
        {
            if (guest || unlockAt != 0 || session.ExitAlarm.State != 0) return;
            unlockAt = -1;
            Debug.Log("[Raid] Somebody called the last exit.");
        }

        // Since the Hub was last open. The game only counts its own exits as a finished level.
        internal static bool Visited;
        private long nextWarm;
        internal void Tick(long now)
        {
            if (map == null || !session.Playing) return;
            Visited = true;
            HoldGates(now);
            // Who came last had no time for it.
            if (guest && now >= nextWarm) nextWarm = BotGear.Warm(true) ? long.MaxValue : now + 300;
            if (!guest)
            {
                if (unlockAt == -1) { unlockAt = now + UnlockMs; nextCall = now; }
                if (unlockAt > 0)
                {
                    bool open = now >= unlockAt;
                    session.SetExitAlarm(open ? 2u : 1u, (uint)System.Math.Max(0, unlockAt - now), 2);
                    if (open)
                    {
                        unlockAt = -2;
                        foreach (var door in alarmDoors) if (door) { door.Unlock(); door.Open(); }
                        Debug.Log("[Raid] The last exit is open.");
                    }
                    else if (now >= nextCall && Singleton<SecuritySystem>.I)
                    {
                        // Whoever waits here gets company.
                        nextCall = now + 20000;
                        Singleton<SecuritySystem>.I.Alert(alarmDoors[0].transform.position);
                    }
                }
                LagLog.Step("raid exits");
                Rest(now);
                LagLog.Step("raid sleepers");
                TickBots(now);
                LagLog.Step("raid bots");
            }
            Sound();
        }

        // Every squad is in every raid, each in another section, and in another one than in the raid before.
        // One after another, so that nobody's picture stops for all of them at once.
        private int botsNext;
        private bool AllMade => botsNext >= RaidBots.Kinds;
        internal int SquadsHere => RaidBots.Kinds;
        // Where each squad began in the last raid of this host.
        private static readonly Dictionary<RaidBots.Kind, string> lastHomes = new Dictionary<RaidBots.Kind, string>();
        private static bool IsHabs(RaidMap.Part part) => part.Level.displayName == "Habs";
        // The Breakers stay in the Habs when there are any.
        private RaidMap.Part[] Home(RaidBots.Kind kind) => kind == RaidBots.Kind.Breaker && map.Parts.Any(IsHabs) ? map.Parts.Where(IsHabs).ToArray() : map.Parts.ToArray();
        private RaidMap.Part PartOf(Vector3 at) => map.At(LevelLayoutUtils.WorldPosToGridCoord(at, map.CellSize));

        internal bool BotsReady => AllMade && Bots.All(b => b.Complete);
        private Vector3? BotStart(int number, RaidBots.Kind kind)
        {
            var starts = InOrder(map);
            var random = new System.Random(unchecked(Facility.Run.seed ^ 0x57414954 + number * 7919));
            var path = new UnityEngine.AI.NavMeshPath();
            lastHomes.TryGetValue(kind, out string last);
            // The emptiest section first. The Habs count as taken by the Breakers, also before they are there.
            var home = Home(kind).OrderBy(p => Bots.Count(b => PartOf(b.Start) == p) + (kind != RaidBots.Kind.Breaker && IsHabs(p) ? 1 : 0))
                .ThenBy(p => p.Name == last ? 1 : 0).ThenBy(_ => random.Next()).ToArray();
            var rooms = home.SelectMany(p => BotRooms(new[] { p }).OrderBy(_ => random.Next())).ToArray();
            // Nobody meets the hard ones in the first minute.
            float clear = kind == RaidBots.Kind.Timmy || kind == RaidBots.Kind.Magpie ? 45 : 65;
            bool leads = UnityEngine.AI.NavMesh.SamplePosition(starts[0].transform.position, out var from, 4, UnityEngine.AI.NavMesh.AllAreas);
            Vector3? spare = null;
            // A small map may have no room that far from everybody. Then a little closer will do.
            foreach (var (apart, off) in new[] { (35f, clear), (20f, 45f), (12f, 45f) })
            {
                foreach (var room in rooms)
                {
                    if (eyes.Any(e => (e - room).sqrMagnitude < off * off) || Bots.Any(b => (b.Start - room).sqrMagnitude < apart * apart) ||
                        starts.Any(s => (s.transform.position - room).sqrMagnitude < Mathf.Min(25, apart) * Mathf.Min(25, apart))) continue;
                    if (!UnityEngine.AI.NavMesh.SamplePosition(room, out var floor, 4, UnityEngine.AI.NavMesh.AllAreas)) continue;
                    spare = spare ?? floor.position;
                    if (!leads || !UnityEngine.AI.NavMesh.CalculatePath(from.position, floor.position, UnityEngine.AI.NavMesh.AllAreas, path) || path.status != UnityEngine.AI.NavMeshPathStatus.PathComplete) continue;
                    lastHomes[kind] = PartOf(floor.position)?.Name;
                    return floor.position;
                }
                if (spare.HasValue) break;
            }
            return spare;
        }
        private IEnumerable<Vector3> BotRooms(RaidMap.Part[] parts = null) => (parts ?? map.Parts).SelectMany(p => p.Plan.rooms)
            .Where(r => r.instance && r != HiddenRoom && r != BossRoom && r != AlarmRoom && !IsCaptive(r)).Select(r => r.instance.transform.position);

        internal readonly List<RaidBots> Bots = new List<RaidBots>();
        // An alarm calls another squad.
        internal RaidBots Send(RaidBots.Kind kind, Vector3 start)
        {
            if (!WithBots || !AllMade) return null;
            var squad = new RaidBots(kind, Bots.Count + RaidBots.Kinds, start, BotRooms(), Facility.Run.seed);
            Bots.Add(squad);
            return squad;
        }
        internal static bool WithBots = true;
        internal Dictionary<RaidBots.Kind, (int Number, Vector3 At)[]> Returning;
        internal void ResumeAlarm(uint state, uint remaining, long now)
        {
            if (state == 0) return;
            unlockAt = state == 2 ? -2 : now + remaining;
            session.SetExitAlarm(state, remaining, 2);
        }
        private bool botsTried;
        private long botsAt;
        private int botErrors;
        private void TickBots(long now)
        {
            if (!botsTried)
            {
                botsTried = true;
                botsAt = now + 3000;
            }
            if (botsAt != 0 && now >= botsAt)
            {
                if (WithBots && !BotGear.Warm(false)) return;
                botsAt = AllMade ? 0 : now + 1500;
                if (!WithBots || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RAID") == "rates") { botsAt = 0; return; }
                if (AllMade) { botsAt = 0; return; }
                int number = botsNext++;
                try
                {
                    var kind = RaidBots.Drawn(Facility.Run.seed)[number];
                    // Breakers walk about in the Habs. The others go where they like.
                    if (Returning != null && Returning.TryGetValue(kind, out var previous))
                    {
                        if (previous.Length != 0)
                        {
                            Bots.Add(new RaidBots(kind, number, previous[0].At, BotRooms(kind == RaidBots.Kind.Breaker ? Home(kind) : null), Facility.Run.seed, returning: previous));
                            Debug.Log($"[InPlace] Restored {previous.Length} surviving members of {kind}.");
                        }
                    }
                    else if (BotStart(number, kind) is { } start)
                    {
                        Bots.Add(new RaidBots(kind, number, start, BotRooms(kind == RaidBots.Kind.Breaker ? Home(kind) : null), Facility.Run.seed));
                        Debug.Log($"[Raid] The {kind} squad starts in {map.At(LevelLayoutUtils.WorldPosToGridCoord(start, map.CellSize))?.Name}.");
                    }
                    else Debug.LogWarning($"[Bots] Nowhere for the {kind} squad to start.");
                }
                // A raid works without them.
                catch (Exception error) { Debug.LogError("[Bots] A squad is missing in this raid: " + error); }
            }
            // Something wrong with a bot must not end the raid for everybody.
            if (TrialPlans) foreach (var squad in Bots)
                try { squad.Tick(); }
                catch (Exception error) { if (botErrors++ < 20) Debug.LogError($"[Bots] The {squad.Squad} squad: " + error); }
        }

        private void Sound()
        {
            bool on = session.ExitAlarm.State == 1;
            if (!on) { if (siren && siren.isPlaying) siren.Stop(); return; }
            if (!siren)
            {
                siren = new GameObject("Co-op exit siren").AddComponent<AudioSource>();
                siren.transform.position = alarmDoors[0].transform.position + Vector3.up * 2;
                siren.clip = Siren();
                siren.loop = true;
                siren.spatialBlend = 1;
                siren.dopplerLevel = 0;
                siren.rolloffMode = AudioRolloffMode.Linear;
                siren.minDistance = 8;
                siren.maxDistance = 220;
                siren.volume = .5f;
            }
            // It rises toward the end.
            siren.pitch = Mathf.Lerp(1.25f, .9f, session.ExitAlarm.Remaining / (float)UnlockMs);
            siren.volume = .5f * GameSound.Volume(false);
            if (!siren.isPlaying) siren.Play();
        }

        // A slow two-tone horn, unlike the facility's own bell.
        private static AudioClip Siren()
        {
            const int rate = 22050;
            var samples = new float[rate * 2];
            double phase = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = i / (float)rate, within = t % 1;
                phase += (t < 1 ? 233 : 175) / (double)rate;
                double p = phase % 1;
                float body = (float)(p < .5 ? 4 * p - 1 : 3 - 4 * p) * .7f + (p < .5 ? .2f : -.2f);
                samples[i] = body * Mathf.Clamp01(within * 30) * Mathf.Clamp01((.86f - within) * 20) * .8f;
            }
            var clip = AudioClip.Create("Co-op exit siren", samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        // Host: enemies and loose items far from every player stand still, or three
        // facilities at once would be too much.
        private const float Far = 90, Near = 80;
        internal Func<IEnumerable<Vector3>> Players;
        private readonly HashSet<GameObject> sleeping = new HashSet<GameObject>();
        private int cursor;
        private long nextList, nextActors;
        internal int Sleeping => sleeping.Count;
        private readonly List<Vector3> eyes = new List<Vector3>();
        private readonly HashSet<GameObject> called = new HashSet<GameObject>(), resting = new HashSet<GameObject>();
        // For trials: all bots awake, or none.
        internal static int TrialAwake;
        internal static bool TrialPlans = true;
        private void Rest(long now)
        {
            eyes.Clear();
            if (Players != null) eyes.AddRange(Players());
            if (eyes.Count == 0) return;
            float Closest(Vector3 at) { float best = float.MaxValue; foreach (var eye in eyes) best = Mathf.Min(best, (eye - at).sqrMagnitude); return best; }
            void Judge(GameObject thing, Vector3 at)
            {
                bool rests = sleeping.Contains(thing);
                float away = Closest(at);
                if (called.Contains(thing)) away = 0;
                else if (resting.Contains(thing)) away = float.MaxValue;
                if (rests && away < Near * Near) { sleeping.Remove(thing); EnemyRest.Wake(thing); }
                // Whatever the game itself put away stays the game's business.
                else if (!rests && away > Far * Far && thing.activeInHierarchy) { sleeping.Add(thing); EnemyRest.Sleep(thing); }
            }
            if (now >= nextActors)
            {
                nextActors = now + 500;
                called.Clear();
                resting.Clear();
                foreach (var squad in Bots)
                {
                    // All of them or none.
                    var bodies = squad.Members.Where(m => m.Body && m.Alive).Select(m => m.Body).ToList();
                    if (bodies.Count == 0) continue;
                    float limit = bodies.Any(b => sleeping.Contains(b.gameObject)) ? Near : Far;
                    bool up = TrialAwake > 0 || TrialAwake == 0 && (RaidBots.Turn(Bots, squad) || bodies.Any(b => Closest(b.transform.position) < limit * limit));
                    foreach (var body in bodies) (up ? called : resting).Add(body.gameObject);
                }
                foreach (var actor in Singleton<AIManager>.I.sosigs.ToArray()) if (actor) Judge(actor.gameObject, actor.body && actor.body.links.Length > 1 && actor.body.links[1] ? actor.body.links[1].transform.position : actor.transform.position);
            }
            if (now >= nextList)
            {
                nextList = now + 15000;
                sleeping.RemoveWhere(s => !s);
            }
            for (int i = 0; i < 40 && cursor < LooseItems.Count; i++, cursor++)
            {
                var thing = LooseItems.At(cursor);
                if (!thing || !sleeping.Contains(thing.gameObject) && (!thing.gameObject.activeInHierarchy || thing.IsInStorage || thing.GetComponentInParent<Sosig>() || GrenadeSense.Live(thing))) continue;
                Judge(thing.gameObject, thing.transform.position);
            }
            if (cursor >= LooseItems.Count) cursor = 0;
        }
    }
}
