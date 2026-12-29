using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.PCG;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Profiling;

namespace RetubedCoop
{
    // Lab only. Joins three facilities, loads the result, checks it and quits.
    [BepInPlugin("local.retubed.raidprobe", "Raid Probe", "1.0.0")]
    public sealed class RaidProbe : BaseUnityPlugin
    {
        static RaidMap map;
        static Action restore;
        static int[][] sections;
        static BepInEx.Logging.ManualLogSource log;
        int next, errors;
        bool loading;
        float at, started, settle;
        long before;
        readonly List<float> frames = new List<float>();
        int phase, standing;
        readonly List<GameObject> sleepers = new List<GameObject>();
        string step = "";
        float stepAt;
        string cost;
        string[] cases;
        Facility last, found;
        readonly List<string> faults = new List<string>();

        void Awake()
        {
            log = Logger;
            // "seed:stage*pieces/stage*pieces/stage*pieces", one group for each section
            cases = Environment.GetEnvironmentVariable("RAID_PROBE").Split(';');
            new Harmony("local.retubed.raidprobe").PatchAll(typeof(RaidProbe).Assembly);
            // RAID_OLD=1 leaves the game's own pace, for comparison.
            if (Environment.GetEnvironmentVariable("RAID_OLD") == "1")
                foreach (var method in Harmony.GetAllPatchedMethods().ToArray())
                {
                    var known = Harmony.GetPatchInfo(method);
                    foreach (var one in known.Prefixes.Concat(known.Postfixes).Concat(known.Transpilers).Where(x => x.PatchMethod.DeclaringType.DeclaringType == typeof(RaidLoad)))
                        new Harmony("local.retubed.raidprobe").Unpatch(method, one.PatchMethod);
                }
            Watch();
            if (int.TryParse(Environment.GetEnvironmentVariable("RAID_FPS"), out int fps)) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = fps; Application.runInBackground = true; }
            Application.logMessageReceived += (text, stack, type) => {
                if (!loading || type != LogType.Exception && type != LogType.Error) return;
                errors++;
                if (faults.Count < 12 && !stack.Contains("Dissolve") && !stack.Contains("WaitAndGive") && !text.Contains("MeleeBlade")) faults.Add(text + " @ " + string.Join(" < ", stack.Split('\n').Take(4)));
            };
        }

        [HarmonyPatch(typeof(Facility), "Start")]
        static class Begin
        {
            static void Prefix()
            {
                var levels = Facility.Run.bakedCampaign[0].levels.Select(l => l.GetLevel()).ToArray();
                log.LogInfo("RAID campaign " + string.Join(", ", levels.Select((l, i) => $"{i}={l.displayName}/{l.layout.GetType().Name.Replace("LevelLayoutCreator", "")}")));
                // Stage 6 is Infected Reach, which is not a stage of the campaign.
                var infected = ContentLoadManager.GetAssetsOfType<FacilityLevel>().Where(l => l && l.name.IndexOf("infect", StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
                try { Exits(); } catch (Exception ex) { log.LogWarning("RAID exit list failed. " + ex); }
                log.LogInfo("RAID infected " + string.Join(", ", infected.Select(l => $"{l.name}/{l.displayName}/{l.layout?.GetType().Name}")));
                if (sections.Length == 1) return;
                map = RaidMap.Install(Facility.Run.GetCurrentLevel().GetLevel(), sections.Select(s => (s[0] == 6 ? infected[0] : levels[s[0]], s[1])).ToArray(), out restore);
            }
        }

        // Every room with a way out, and the pools that hold it.
        static bool listed;
        static void Exits()
        {
            if (listed) return;
            listed = true;
            var pools = ContentLoadManager.GetAssetsOfType<RoomPool>().Where(p => p && p.rooms != null).ToArray();
            foreach (var room in ContentLoadManager.GetAssetsOfType<RoomProfile>().OrderBy(r => r.name))
            {
                GameObject prefab = null;
                try { prefab = room.prefab.GetHandle().Object; } catch { }
                var exits = prefab ? prefab.GetComponentsInChildren<FacilityLevelExit>(true) : null;
                if (exits != null && exits.Length == 0) continue;
                if (exits == null && room.name.IndexOf("ex", StringComparison.OrdinalIgnoreCase) < 0) continue;
                log.LogInfo($"RAID exit room {room.name} ref={room.RefId} pools={string.Join(",", pools.Where(p => p.rooms.Any(r => r.RefId == room.RefId.RefId)).Select(p => p.name))} prefab={(bool)prefab} size={room.gridSize} doors={string.Join(",", room.entrances.Select(e => $"{e.position}@{e.verticalPosition}/{e.shape}"))} exits={(exits == null ? "?" : string.Join(",", exits.Select(e => $"{AccessTools.Field(typeof(FacilityLevelExit), "destination").GetValue(e)}:{(bool)(UnityEngine.Object)AccessTools.Field(typeof(FacilityLevelExit), "door").GetValue(e)}:{e.name}")))}");
            }
            foreach (var type in new[] { "SosigSquadDef", "SecLockDef" })
                log.LogInfo($"RAID assets {type}: " + string.Join(", ", ContentLoadManager.GetAssetsOfType<ReferencableAsset>().Where(x => x.GetType().Name == type).Select(x => x.RefId.ToString())));
        }

        bool quiet;
        void Update()
        {
            // Everything is mixed, nothing is played aloud.
            if (!quiet && Environment.GetEnvironmentVariable("RAID_SPAN") != null && FMODUnity.RuntimeManager.IsInitialized) { quiet = true; Logger.LogInfo("RAID quiet " + FMODUnity.RuntimeManager.CoreSystem.setOutput(FMOD.OUTPUTTYPE.NOSOUND)); }
            try { Tick(); }
            catch (Exception ex) { Logger.LogError(ex); foreach (var f in faults) Logger.LogInfo("RAID fault " + f); Application.Quit(1); enabled = false; }
        }

        void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (!loading)
            {
                if (next == 0 && !UnityEngine.Object.FindFirstObjectByType<HubManager>()) return;
                if (at == 0) at = now + 6;
                if (now < at) return;
                if (planning) return;
                if (int.TryParse(Environment.GetEnvironmentVariable("RAID_PLANS"), out int plans) && plans > 0) { planning = true; Plans(plans); return; }
                if (int.TryParse(Environment.GetEnvironmentVariable("RAID_SPAN"), out int span) && span > 0) { planning = true; Span(span); return; }
                if (next == cases.Length) { Logger.LogInfo("RAID done"); Application.Quit(0); enabled = false; return; }
                restore?.Invoke(); restore = null; map = null;
                errors = 0; faults.Clear(); loading = true; at = now + 200; started = now;
                before = Profiler.GetTotalAllocatedMemoryLong();
                Load(cases[next]);
                return;
            }
            if (float.IsPositiveInfinity(settle)) return;
            // A search takes milliseconds on a big map, so do it only until the level is found.
            if (!found || found == last) found = UnityEngine.Object.FindFirstObjectByType<Facility>();
            var facility = found;
            string doing = facility ? facility.levelGen.statusText : "opening";
            if (doing != step) { if (now - stepAt > .7f) Logger.LogInfo($"RAID time {step}: {now - stepAt:0.0}s"); step = doing; stepAt = now; }
            if (faults.Any(f => f.Contains("No room for") || f.StartsWith("Error during level") && faults.Count > 1)) throw new InvalidOperationException("The map was not built.");
            if (now > at) throw new TimeoutException($"Not finished: {(facility ? facility.State + " " + facility.levelGen.statusText : "none")}");
            if (!facility || facility == last || facility.State != Facility.GameState.Playing || !facility.levelGen.DoneGenerating) return;
            if (settle == 0)
            {
                Logger.LogInfo($"RAID loaded in {now - started:0.0}s");
                Times("loaded");
                Stock(facility, "early");
                foreach (var door in UnityEngine.Object.FindObjectsByType<NavMeshObstacle>(FindObjectsSortMode.None)) door.enabled = false;
                settle = now + 8; frames.Clear(); phase = 0; cost = "";
                return;
            }
            // Median and average frame time, with far things asleep and then awake again.
            if (now > settle - 2) frames.Add(Time.unscaledDeltaTime * 1000);
            if (now < settle) return;
            cost += $" {new[] { "all", "far npcs asleep", "far items asleep", "all awake" }[phase]}={frames.OrderBy(f => f).ElementAt(frames.Count / 2):0.0}/{frames.Average():0.0}ms";
            frames.Clear();
            if (phase == 0) Report(facility);
            if (phase < 3 && Environment.GetEnvironmentVariable("RAID_COST") != "1")
            {
                var eye = Singleton<Player>.I.transform.position;
                bool Far(Component c) => c && c.gameObject.activeInHierarchy && (c.transform.position - eye).sqrMagnitude > 90 * 90;
                if (phase == 0)
                {
                    sleepers.Clear(); standing = 0;
                    foreach (var s in Singleton<AIManager>.I.sosigs.Where(s => s && Far(s)).ToArray()) { sleepers.Add(s.gameObject); s.gameObject.SetActive(false); }
                    standing = sleepers.Count;
                }
                else if (phase == 1) foreach (var s in UnityEngine.Object.FindObjectsByType<Storable>(FindObjectsSortMode.None)) { if (Far(s) && !s.GetComponentInParent<Sosig>()) { sleepers.Add(s.gameObject); s.gameObject.SetActive(false); } }
                else foreach (var o in sleepers) if (o) o.SetActive(true);
                phase++; settle = now + 5;
                return;
            }
            Logger.LogInfo($"RAID woke {sleepers.Count(o => o && o.activeInHierarchy)}/{sleepers.Count}, npcs {sleepers.Take(standing).Count(o => o)}/{standing}, alive {Singleton<AIManager>.I.sosigs.Count(x => x && x.Alive)}/{Singleton<AIManager>.I.sosigs.Count}");
            Logger.LogInfo($"RAID cost {cases[next]}: {cost}");
            settle = 0;
            last = facility;
if (Environment.GetEnvironmentVariable("RAID_COST") == "1") { at = now + 60; settle = float.PositiveInfinity; StartCoroutine(Stages()); return; }
            Stock(facility, "late");
            loading = false; next++; at = now + .5f;
        }

        // Times every stage of the engine's frame over 300 frames.
        System.Collections.IEnumerator Stages()
        {
            var old = UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop();
            var spent = new Dictionary<string, long>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            long mark = 0;
            var loop = old;
            loop.subSystemList = old.subSystemList.Select(group => {
                var list = new List<UnityEngine.LowLevel.PlayerLoopSystem>();
                foreach (var step in group.subSystemList ?? new UnityEngine.LowLevel.PlayerLoopSystem[0])
                {
                    string name = group.type.Name + "." + step.type.Name;
                    spent[name] = 0;
                    list.Add(new UnityEngine.LowLevel.PlayerLoopSystem { type = typeof(RaidProbe), updateDelegate = () => mark = clock.ElapsedTicks });
                    list.Add(step);
                    list.Add(new UnityEngine.LowLevel.PlayerLoopSystem { type = typeof(RaidProbe), updateDelegate = () => spent[name] += clock.ElapsedTicks - mark });
                }
                group.subSystemList = list.ToArray();
                return group;
            }).ToArray();
            UnityEngine.LowLevel.PlayerLoop.SetPlayerLoop(loop);
            yield return null;
            foreach (var key in spent.Keys.ToArray()) spent[key] = 0;
            float from = Time.realtimeSinceStartup;
            for (int i = 0; i < 300; ++i) yield return null;
            float each = (Time.realtimeSinceStartup - from) / 300 * 1000;
            UnityEngine.LowLevel.PlayerLoop.SetPlayerLoop(old);
            // Then every script's own Update.
            const System.Reflection.BindingFlags own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
            var timer = new Harmony("local.retubed.raidprobe.timer");
            var methods = new HashSet<System.Reflection.MethodInfo>();
            foreach (var type in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).Select(x => x.GetType()).Distinct())
                for (var t = type; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
                {
                    var m = t.GetMethod("Update", own, null, Type.EmptyTypes, null);
                    if (m != null && !m.IsAbstract && !t.ContainsGenericParameters && t != typeof(RaidProbe)) { methods.Add(m); break; }
                }
            foreach (var m in methods)
                try { timer.Patch(m, new HarmonyMethod(typeof(RaidProbe), nameof(Tock)), new HarmonyMethod(typeof(RaidProbe), nameof(Tick2))); }
                catch (Exception ex) { Logger.LogInfo($"RAID not timed {m.DeclaringType.Name}: {ex.Message}"); }
            yield return null;
            Script.Clear();
            for (int i = 0; i < 200; ++i) yield return null;
            var scripts = Script.OrderByDescending(x => x.Value.time).Take(16).Select(x => $"{x.Value.calls / 200}x {x.Key.DeclaringType.Name}={x.Value.time * 1000.0 / System.Diagnostics.Stopwatch.Frequency / 200:0.00}").ToArray();
            Logger.LogInfo($"RAID scripts total={Script.Sum(x => x.Value.time) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / 200:0.0}ms " + string.Join(", ", scripts));
            timer.UnpatchSelf();
            Logger.LogInfo($"RAID stages {cases[next]}: frame={each:0.0}ms " + string.Join(", ", spent.OrderByDescending(x => x.Value).Take(14)
                .Select(x => $"{x.Key}={x.Value * 1000.0 / System.Diagnostics.Stopwatch.Frequency / 300:0.00}")));
            loading = false; next++; at = Time.realtimeSinceStartup + .5f; settle = 0;
        }

        static readonly Dictionary<System.Reflection.MethodBase, (long time, int calls)> Script = new Dictionary<System.Reflection.MethodBase, (long, int)>();
        static void Tock(out long __state) => __state = System.Diagnostics.Stopwatch.GetTimestamp();
        static void Tick2(System.Reflection.MethodBase __originalMethod, long __state)
        {
            long spent = System.Diagnostics.Stopwatch.GetTimestamp() - __state;
            Script.TryGetValue(__originalMethod, out var x);
            Script[__originalMethod] = (x.time + spent, x.calls + 1);
        }

        // RAID_TIMES=1 logs what each step of planning and laying out costs.
        static void Watch()
        {
            if (Environment.GetEnvironmentVariable("RAID_TIMES") != "1") return;
            var harmony = new Harmony("local.retubed.raidtimes");
            void All(Type type, params string[] names)
            {
                foreach (var method in type.GetMethods(AccessTools.allDeclared).Where(m => names.Contains(m.Name) && !m.IsAbstract && !m.ContainsGenericParameters))
                    try { harmony.Patch(method, new HarmonyMethod(typeof(RaidProbe), nameof(Tock)), new HarmonyMethod(typeof(RaidProbe), nameof(Tick2))); }
                    catch (Exception ex) { log.LogWarning($"RAID no time for {method.Name}: {ex.Message}"); }
            }
            All(typeof(RaidMap), "CreateLevelLayout", "Weave", "Settle", "Cross", "Route", "Walls", "Flood", "Cells", "Trim", "Merge", "Move", "Add", "Halls", "Spread");
            foreach (var type in new[] { typeof(LevelLayoutCreatorHabs), typeof(LevelLayoutCreatorLoop), typeof(LevelLayoutCreatorLinear2Layer), typeof(LevelLayoutCreatorStilts), typeof(LevelLayoutCreatorSimpleBranch) }) All(type, "CreateLevelLayout");
            All(typeof(LevelLayoutUtils), "Pathfind", "DepenetrateRooms", "CompressRooms", "TryPlaceSideRoomInternal", "StampRoomFootprint", "FinalizeRooms", "MakeGridEncapsulateRooms", "EdgesToHallways");
            All(typeof(GridLevelGenerator), "PlaceHallInsertRooms", "CreateHallChunks", "FixHallTransitions", "PopulateHallTiles", "CreateHallChunk");
            All(typeof(HallwayTileset), "LoadAssets", "GetPermutation");
            All(typeof(HallChunk), "AddHallTile");
            // Filling the level.
            All(typeof(LevelLayoutUtils.DoorSpawner), "Spawn");
            All(typeof(LevelLayoutUtils.VendoSpawner), "Spawn");
            All(typeof(LevelLayoutUtils), "SpawnEnemyEncounter", "SpawnHallPatrol", "SpawnPatrollingEnemies", "SpawnSquad");
            All(typeof(LevelLayoutUtils.GenericLootSpawner), "GetAllLootRooms", "TryToSpawnItemInContainer");
            All(typeof(LootPatternDef), "GenerateLoot");
            All(typeof(LootPoint), "TryAddLootItem");
            All(typeof(AIManager), "SpawnSosig");
            All(typeof(HallwayContents), "SpawnAmbientEnemies", "SpawnStatic");
            foreach (var inner in typeof(LevelLayoutUtils.GenericLootSpawner).GetNestedTypes(AccessTools.all).Where(t => t.Name.Contains("Spawn"))) All(inner, "MoveNext");
        }

        static void Times(string what)
        {
            if (Script.Count > 0) log.LogInfo($"RAID times {what}: " + string.Join(", ", Script.OrderByDescending(x => x.Value.time).Take(32)
                .Select(x => $"{x.Key.DeclaringType.Name}.{x.Key.Name} {x.Value.time * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0}ms/{x.Value.calls}")));
            Script.Clear();
        }

        // One number for everything a plan decides. Equal numbers mean the same map.
        static string Digest(LevelLayout layout)
        {
            var text = new System.Text.StringBuilder();
            foreach (var r in layout.rooms)
                text.Append(r.profile.name).Append(r.position).Append(r.verticalPosition).Append(r.rotation).Append(string.Join("", r.profile.entrances.Select(e => r.IsEntranceOpen(e) ? 1 : 0))).Append(';');
            foreach (var l in layout.layers)
            {
                text.Append(l.verticalPosition).Append(l.grid.size).Append(l.grid.offset);
                foreach (var c in l.grid.AllCoords()) { var x = l.grid.ReadCell(c); text.Append((int)x.value).Append(',').Append(x.edges).Append(x.hallTileset ? x.hallTileset.name : ""); }
            }
            foreach (var l in map.Links) text.Append(l.From.Index).Append(l.To.Index).Append(l.Height).Append(string.Join("", l.Path));
            foreach (var p in map.Parts)
            {
                text.Append(p.Box).Append(p.Exit).Append(p.Start == null ? "" : p.Start.position.ToString()).Append(p.Plan.rooms.Count).Append(p.Plan.heightMin).Append(p.Plan.heightMax);
                foreach (var name in new[] { "startRoom", "endRoom" }) text.Append(((RoomPlan)AccessTools.Field(p.Creator.GetType(), name).GetValue(p.Creator))?.position);
                foreach (var cells in (List<List<Vector2Int>>)AccessTools.Method(typeof(RaidMap), "Remembered").Invoke(null, new object[] { p })) text.Append(string.Join("", cells)).Append('|');
                foreach (var l in p.Plan.layers) { text.Append(l.verticalPosition).Append(l.grid.offset); foreach (var x in l.grid.AllCells()) text.Append((int)x.value).Append(',').Append(x.edges); }
            }
            var owner = (int[,])AccessTools.Field(typeof(RaidMap), "owner").GetValue(map);
            foreach (int o in owner) text.Append(o);
            text.Append(string.Join(",", map.Missing));
            using (var md5 = System.Security.Cryptography.MD5.Create()) return BitConverter.ToString(md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text.ToString()))).Replace("-", "");
        }

        static readonly System.Reflection.FieldInfo spread = AccessTools.Field(typeof(LootPoint), "_currentLayout");
        static string Holds(LootPoint point) => point.name + " " + string.Join(" ", ((System.Collections.IEnumerable)spread.GetValue(point) ?? new object[0]).Cast<object>().Select(item => {
            var field = item.GetType().GetFields(AccessTools.all).FirstOrDefault(f => f.FieldType == typeof(LootItem));
            var loot = field?.GetValue(item) as LootItem;
            return loot == null ? "?" : $"{loot.ItemDef.RefId.ObjectPath}*{loot.FillRoundCount}{loot.FillRound?.name}";
        })) + " ";

        // Everything that was put into the level: what, and in which cell.
        static void Stock(Facility facility, string when)
        {
            float cell = facility.levelGen.level.layout.cellSize;
            string All<T>(Func<T, string> name) where T : Component
            {
                var list = UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                    .Select(x => name(x) + LevelLayoutUtils.WorldPosToGridCoord(x.transform.position, cell)).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                File.WriteAllLines(Path.Combine(Folder, $"{typeof(T).Name}-{when}.txt"), list);
                using (var md5 = System.Security.Cryptography.MD5.Create()) return $"{typeof(T).Name} {list.Length} {BitConverter.ToString(md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(string.Join(";", list)))).Replace("-", "").Substring(0, 8)}";
            }
            log.LogInfo($"RAID stock {when} map={Digest(facility.levelGen.level.layout)} {All<Storable>(x => x.name)}, {All<LootPoint>(Holds)}, {All<Door>(x => x.name)}, {All<Vendo>(x => x.name)}, {All<Sosig>(x => "")}");
        }

        bool planning;

        // How far apart two places of one map can be, and what is left of a shot over a distance and behind walls.
        async void Span(int seconds)
        {
            try { await Fade(); } catch (Exception ex) { Logger.LogError(ex); }
            try
            {
                var names = new[] { "Upper Reach", "Offices", "Warehouses", "Habs", "Stilts", "Bridge", "Infected Reach" };
                var levels = names.Select(n => ContentLoadManager.GetAssetsOfType<FacilityLevel>().First(l => l && l.displayName == n)).ToArray();
                (float far, float flat, float high) Measure(LevelLayout layout)
                {
                    float cell = layout.cellSize;
                    var spots = new List<Vector3>();
                    foreach (var layer in layout.layers)
                        foreach (var c in layer.grid.AllCoords())
                            if ((int)layer.grid.ReadCell(c).value != 0) spots.Add(new Vector3(c.x, layer.verticalPosition, c.y) * cell);
                    // Only the outermost ones of each row can be the farthest.
                    var edge = spots.GroupBy(s => (s.x, s.y)).SelectMany(g => new[] { g.OrderBy(s => s.z).First(), g.OrderBy(s => s.z).Last() }).ToArray();
                    float best = 0;
                    foreach (var a in edge) foreach (var b in edge) best = Mathf.Max(best, (a - b).sqrMagnitude);
                    return (Mathf.Sqrt(best), Mathf.Max(spots.Max(s => s.x) - spots.Min(s => s.x), spots.Max(s => s.z) - spots.Min(s => s.z)), spots.Max(s => s.y) - spots.Min(s => s.y));
                }
                void Tell(string name, List<(float far, float flat, float high, int seed)> all, int failed, float cell)
                {
                    if (all.Count == 0) { Logger.LogInfo($"RAID span {name}: none, failed={failed}"); return; }
                    var far = all.OrderBy(a => a.far).ToArray();
                    Logger.LogInfo($"RAID span {name}: maps={all.Count} failed={failed} cell={cell} shortest={far[0].far:0} middle={far[far.Length / 2].far:0} nine of ten={far[far.Length * 9 / 10].far:0} longest={far.Last().far:0} m seed={far.Last().seed} side={all.Max(a => a.flat):0} high={all.Max(a => a.high):0}");
                }
                for (int i = 0; i < levels.Length; ++i)
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var all = new List<(float, float, float, int)>();
                    int failed = 0; float cell = 0; string why = "";
                    for (int seed = 1; clock.Elapsed.TotalSeconds < seconds && seed <= 1000; ++seed)
                    {
                        var profile = new RaidMap(new[] { (levels[0], 3), (levels[1], 3), (levels[3], 2) }).profile.GetAsset();
                        try
                        {
                            var layout = await levels[i].layout.CreateLevelLayout(profile, seed * 7919, false, new Progress<float>());
                            var m = Measure(layout); cell = layout.cellSize;
                            all.Add((m.far, m.flat, m.high, seed));
                        }
                        catch (Exception ex) { failed++; why = ex.Message; }
                    }
                    Tell(names[i] + (why == "" ? "" : " (" + why + ")"), all, failed, cell);
                }
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var all = new List<(float, float, float, int)>();
                    int failed = 0; float cell = 0;
                    for (int seed = 1; clock.Elapsed.TotalSeconds < seconds * 4; ++seed)
                    {
                        var plan = RaidMode.Sections(seed).Select((s, i) => (s, pieces: RaidMode.Pieces(i, 3))).ToArray();
                        map = new RaidMap(plan.Select(l => (levels[l.s], l.pieces)).ToArray());
                        try
                        {
                            var layout = await map.CreateLevelLayout(map.profile.GetAsset(), seed * 1000, false, new Progress<float>());
                            var m = Measure(layout); cell = layout.cellSize;
                            all.Add((m.far, m.flat, m.high, seed));
                        }
                        catch { failed++; }
                        map.Cleanup();
                    }
                    Tell("Raid", all, failed, cell);
                }
            }
            catch (Exception ex) { Logger.LogError(ex); }
            map = null; next = cases.Length; planning = false;
            Logger.LogInfo("RAID case span");
            Environment.SetEnvironmentVariable("RAID_SPAN", "0");
        }

        // The guards' guns are not loaded in the Hub, but their sounds are.
        (string, FMODUnity.EventReference)[] Guards()
        {
            var all = new List<(string path, FMOD.GUID id)>();
            FMODUnity.RuntimeManager.StudioSystem.getBankList(out var banks);
            foreach (var bank in banks)
            {
                if (bank.getEventList(out var events) != FMOD.RESULT.OK) continue;
                foreach (var e in events) { e.getPath(out string path); e.getID(out var id); if (path != null) all.Add((path, id)); }
            }
            Logger.LogInfo($"RAID sounds {all.Count}: " + string.Join(" ", all.Select(x => x.path).Where(x => x.IndexOf("fire", StringComparison.OrdinalIgnoreCase) >= 0 || x.IndexOf("explo", StringComparison.OrdinalIgnoreCase) >= 0 || x.IndexOf("shot", StringComparison.OrdinalIgnoreCase) >= 0).Take(120)));
            var list = new List<(string, FMODUnity.EventReference)>();
            var seen = new HashSet<FMOD.GUID>();
            foreach (var item in ContentLoadManager.GetAssetsOfType<ItemDef>().Where(i => i && i.TryGetProperty<ItemSosigHoldableDef>(out _)))
            {
                if (list.Count >= 40) break;
                try
                {
                    using (var handle = item.Prefab.GetHandle())
                    {
                        var gun = handle.Object ? handle.Object.GetComponentInChildren<SosigGun>(true) : null;
                        if (gun && !gun.ShotSound.IsNull && seen.Add(gun.ShotSound.Guid)) list.Add(("guard " + item.name, gun.ShotSound));
                    }
                }
                catch { }
            }
            Logger.LogInfo($"RAID guard guns {list.Count}: " + string.Join(", ", list.Select(l => l.Item1 + "=" + all.FirstOrDefault(a => a.id.Equals(l.Item2.Guid)).path)));
            var door = Resources.FindObjectsOfTypeAll<Door>().Select(d => AccessTools.Field(typeof(Door), "sound").GetValue(d)).FirstOrDefault(d => d != null);
            foreach (string part in new[] { "dstr_JuicyExplosion", "Footstep", "Impact" })
                list.AddRange(all.Where(x => x.path.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0).Take(1).Select(x => ("control " + x.path, new FMODUnity.EventReference { Guid = x.id })));
            Logger.LogInfo("RAID bot sounds " + string.Join(" ", all.Select(x => x.path).Where(x => x.Contains("/Bot/")).OrderBy(x => x)));
            var only = new[] { "bwpn_RifleIntermediate_Shot_A", "bwpn_Pistol_Shot_A", "bwpn_Shotgun_Shot_A", "bwpn_Suppressed_IntermediateRifle_Shot", "bwpn_Suppressed_Pistol_Shot" };
            if (Environment.GetEnvironmentVariable("RAID_GUNS") == "1") return all.Where(x => only.Any(o => x.path.EndsWith(o))).Select(x => (x.path, new FMODUnity.EventReference { Guid = x.id })).ToArray();
            if (Environment.GetEnvironmentVariable("RAID_GUNS") == "2")
            {
                var other = all.Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.path, "turret|gren|expl|blast|frag|stun|cryo|volt|chaff|launch|blancher|gravsink|cleanse|force", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).OrderBy(x => x.path).ToArray();
                Logger.LogInfo("RAID blast sounds " + string.Join(" ", other.Select(x => x.path)));
                return other.Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.path, "turret.*(shot|fire|shoot)|(gren|frag|stun|cryo|volt|chaff|gravsink|cleanse|force|wpn).*expl|blancher.*shot|launch.*shot", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Take(16)
                    .Select(x => (x.path, new FMODUnity.EventReference { Guid = x.id })).ToArray();
            }
            return list.Take(3).Concat(list.Skip(System.Math.Max(3, list.Count - 3))).ToArray();
#pragma warning disable 0162
            return all.Where(x => x.path.IndexOf("sosig", StringComparison.OrdinalIgnoreCase) >= 0 && (x.path.IndexOf("fire", StringComparison.OrdinalIgnoreCase) >= 0 || x.path.IndexOf("shot", StringComparison.OrdinalIgnoreCase) >= 0)).Take(2)
                .Concat(all.Where(x => x.path.IndexOf("frag", StringComparison.OrdinalIgnoreCase) >= 0 && x.path.IndexOf("explo", StringComparison.OrdinalIgnoreCase) >= 0).Take(1))
                .Select(x => (x.path, new FMODUnity.EventReference { Guid = x.id })).ToArray();
        }

        async Awaitable Fade()
        {
            var audio = Singleton<Audio>.I;
            FMODUnity.RuntimeManager.StudioSystem.getBankList(out var mixers);
            foreach (var bank in mixers)
            {
                if (bank.getBusList(out var buses) == FMOD.RESULT.OK && buses.Length > 0) Logger.LogInfo("RAID blast sounds, buses " + string.Join(" ", buses.Select(b => { b.getPath(out string p); return p; })));
                if (bank.getVCAList(out var levels) == FMOD.RESULT.OK && levels.Length > 0) Logger.LogInfo("RAID blast sounds, levels " + string.Join(" ", levels.Select(b => { b.getPath(out string p); return p; })));
            }
            {
                var heard = FMODUnity.RuntimeManager.CoreSystem.get3DListenerAttributes(0, out var place, out _, out var ahead, out _);
                var self = UnityEngine.Object.FindObjectsByType<FMODUnity.StudioListener>(FindObjectsSortMode.None).First().transform;
                FMODUnity.RuntimeManager.CoreSystem.getSoftwareFormat(out int rate, out var mode, out _);
                Logger.LogInfo($"RAID blast sounds, ears {heard} {place.x:F1} {place.y:F1} {place.z:F1} toward {ahead.x:F1} {ahead.z:F1}, real {self.position:F1} toward {self.forward:F1}, mixes {rate} Hz {mode}");
            }
            foreach (string name in new[] { "_nearOcclusionCurves", "_midOcclusionCurves", "_farOcclusionCurves" })
            {
                var c = AccessTools.Field(typeof(Audio), name).GetValue(audio);
                AnimationCurve Curve(string f) => (AnimationCurve)AccessTools.Field(c.GetType(), f).GetValue(c);
                float Most(string f) => (float)AccessTools.Field(c.GetType(), f).GetValue(c);
                float wall = Most("LinecastMaxDistance"), zone = Most("SoundZoneMaxDistance");
                Logger.LogInfo($"RAID muffle {name} wall over {wall} m, section over {zone} m: " + string.Join(", ", new[] { 0f, 1, 2, 5, 10, 15, 20, 30, 50, 70, 100 }.Select(d => $"{d}m wall={Curve("Linecast").Evaluate(d / wall):0.00} section={Curve("SoundZone").Evaluate(d / zone):0.00}")));
            }
            int mask = ((LayerMask)AccessTools.Field(typeof(Audio), "_occlusionLayerMask").GetValue(audio)).value;
            Logger.LogInfo("RAID muffle layers " + string.Join(", ", Enumerable.Range(0, 32).Where(i => (mask & 1 << i) != 0).Select(LayerMask.LayerToName)));
            foreach (var door in Resources.FindObjectsOfTypeAll<Door>().GroupBy(d => d.name).Take(25).Select(g => g.First()))
                Logger.LogInfo($"RAID muffle door {door.name}: " + string.Join(", ", door.GetComponentsInChildren<Collider>(true).Where(x => !x.isTrigger).GroupBy(x => x.gameObject.layer).Select(g => $"{LayerMask.LayerToName(g.Key)}*{g.Count()} blocks={(mask & 1 << g.Key) != 0}")));

            var ears = UnityEngine.Object.FindObjectsByType<FMODUnity.StudioListener>(FindObjectsSortMode.None).First().transform;
            var shots = ContentLoadManager.GetAssetsOfType<AudioProfileGunShot>().Where(p => p && !p.Shots.IsNull).GroupBy(p => p.Shots.Guid).Select(g => g.First()).ToArray();
            var pick = shots.Where(p => Environment.GetEnvironmentVariable("RAID_GUNS") == null && ( p.name.Contains("AK") || p.name.Contains("M4") || p.name.Contains("1911"))).Take(3).Select(p => (p.name, p.Shots))
                .Concat(Resources.FindObjectsOfTypeAll<SosigGun>().Where(g => !g.ShotSound.IsNull).GroupBy(g => g.ShotSound.Guid).Select(g => ("guard " + g.First().name, g.Key == default ? default : g.First().ShotSound)).Take(2)).Concat(Guards()).ToArray();
            Logger.LogInfo($"RAID fade {shots.Length} gun sounds, tries {string.Join(", ", pick.Select(p => p.Item1))}");
            foreach (var (name, sound) in pick)
            {
                try
                {
                    var known = FMODUnity.RuntimeManager.GetEventDescription(sound.Guid);
                    known.loadSampleData();
                    known.getMinMaxDistance(out float near, out float far);
                    known.getParameterDescriptionCount(out int count);
                    var settings = new List<string>();
                    for (int i = 0; i < count; ++i) { known.getParameterDescriptionByIndex(i, out var p); settings.Add($"{(string)p.name}:{p.minimum}-{p.maximum}({p.type},{p.flags})"); }
                    Logger.LogInfo($"RAID fade {name} {near}-{far} m, settings {string.Join(" ", settings)}, samples {known.getSampleLoadingState(out var state)} {state}, placed {known.is3D(out bool placed)} {placed}, ears {ears.position:F0} listeners {UnityEngine.Object.FindObjectsByType<FMODUnity.StudioListener>(FindObjectsSortMode.None).Length}");
                    await Awaitable.WaitForSecondsAsync(1);
                    foreach (float muffle in Environment.GetEnvironmentVariable("RAID_GUNS") == "2" ? new[] { 0f, .6f } : Environment.GetEnvironmentVariable("RAID_GUNS") == "1" ? new[] { 0f, .3f, .6f, .8f, 1 } : new[] { 0f, .5f, 1 })
                    {
                        var line = new List<string>();
                        foreach (float d in Environment.GetEnvironmentVariable("RAID_GUNS") == "2" ? new[] { 1f, 10, 20, 40, 80, 150 } : Environment.GetEnvironmentVariable("RAID_GUNS") == "1" ? new[] { 1f, 20, 40, 60, 80, 100, 120, 150, 180, 199, 250 } : new[] { 1f, 5, 10, 20, 40, 70, 100, 200 })
                        {
                            float loud = 0, final = 0;
                            FMODUnity.RuntimeManager.CoreSystem.getMasterChannelGroup(out var master); master.getDSP(FMOD.CHANNELCONTROL_DSP_INDEX.HEAD, out var last); last.setMeteringEnabled(false, true);
                            // The recordings differ, so the loudest of a few counts.
                            for (int again = 0; again < 3; ++again)
                            {
                                known.createInstance(out var one);
                                one.set3DAttributes(FMODUnity.RuntimeUtils.To3DAttributes(ears.position + ears.forward * d));
                                var took = one.setParameterByName("occlusion", muffle, true); if (again == 0 && d == 1 && muffle == 1) Logger.LogInfo($"RAID fade {name} has muffling: {took}");
                                one.setParameterByName("MuzzleVelocity", 1, true);
                                one.setParameterByName("Intensity", 1, true);
                                one.start();
                                bool wired = false; FMOD.DSP meter = default;
                                for (float until = Time.realtimeSinceStartup + .35f; Time.realtimeSinceStartup < until;)
                                {
                                    if (!wired && one.getChannelGroup(out var group) == FMOD.RESULT.OK && group.hasHandle() && group.getDSP(FMOD.CHANNELCONTROL_DSP_INDEX.HEAD, out meter) == FMOD.RESULT.OK) { meter.setMeteringEnabled(false, true); wired = true; }
                                    if (wired && meter.getMeteringInfo(IntPtr.Zero, out var output) == FMOD.RESULT.OK) for (int c = 0; c < output.numchannels; ++c) loud = Mathf.Max(loud, output.rmslevel[c]);
                                    if (last.getMeteringInfo(IntPtr.Zero, out var mix) == FMOD.RESULT.OK) for (int c = 0; c < mix.numchannels; ++c) final = Mathf.Max(final, mix.rmslevel[c]);
                                    await Awaitable.NextFrameAsync();
                                }
                                one.stop(FMOD.Studio.STOP_MODE.IMMEDIATE); one.release();
                            }
                            line.Add($"{d}m={(loud <= 0 ? "silent" : (20 * Mathf.Log10(loud)).ToString("0"))}/{(final <= 0 ? "silent" : (20 * Mathf.Log10(final)).ToString("0"))}");
                        }
                        Logger.LogInfo($"RAID fade {name} muffle={muffle}: {string.Join(" ", line)}");
                    }
                }
                catch (Exception ex) { Logger.LogInfo($"RAID fade {name} failed: {ex.Message}"); }
            }
        }

        // Plans many maps without building them, to find seeds that fail.
        async void Plans(int count)
        {
            try
            {
                var names = new[] { "Upper Reach", "Offices", "Warehouses", "Habs", "Stilts", "Bridge", "Infected Reach" };
                var levels = names.Select(n => ContentLoadManager.GetAssetsOfType<FacilityLevel>().First(l => l && l.displayName == n)).ToArray();
                var clock = new System.Diagnostics.Stopwatch();
                for (int seed = 1; seed <= count; ++seed)
                {
                    var plan = RaidMode.Sections(seed).Select((s, i) => (s, pieces: RaidMode.Pieces(i, 3))).ToArray();
                    string text = $"{seed}:{string.Join("/", plan.Select(l => $"{l.s}*{l.pieces}"))}";
                    map = new RaidMap(plan.Select(l => (levels[l.s], l.pieces)).ToArray());
                    clock.Restart();
                    try
                    {
                        var layout = await map.CreateLevelLayout(map.profile.GetAsset(), seed * 1000, false, new Progress<float>());
                        string Lengths(bool crossing) => string.Join("/", map.Links.Where(l => l.Crossing == crossing).Select(l => (l.Path.Count - 1) * 6));
                        Logger.LogInfo($"RAID plan {text} time={clock.Elapsed.TotalSeconds:0.0}s rooms={layout.rooms.Count} size={layout.layers[0].grid.size} links={Lengths(false)} crossings={Lengths(true)} missing={string.Join(",", map.Missing)} chosen={map.Chosen} ms={clock.ElapsedMilliseconds} digest={Digest(layout)}");
                        // The small rooms the game puts into the hallways afterwards.
                        clock.Restart();
                        AccessTools.Field(typeof(RaidMap), "current").SetValue(null, map);
                        AccessTools.Method(typeof(GridLevelGenerator), "PlaceHallInsertRooms").Invoke(null, new object[] { layout, seed * 31 });
                        Logger.LogInfo($"RAID small {text} ms={clock.ElapsedMilliseconds} rooms={layout.rooms.Count} digest={Digest(layout)}");
                        Times(text);
                        Plan(layout, $"seed{seed}.png");
                    }
                    catch (Exception ex) { Logger.LogInfo($"RAID plan {text} FAILED time={clock.Elapsed.TotalSeconds:0.0}s {ex.GetType().Name} {ex.Message} {ex.StackTrace?.Split('\n')[0]}"); }
                    map.Cleanup();
                }
            }
            catch (Exception ex) { Logger.LogError(ex); }
            map = null;
            next = cases.Length;
            planning = false;
            Environment.SetEnvironmentVariable("RAID_PLANS", "0");
        }

        void Load(string text)
        {
            sections = text.Split(':')[1].Split('/').Select(l => (l + "*1").Split('*').Take(2).Select(int.Parse).ToArray()).ToArray();
            const string p = "extref://footlong.base/";
            var mode = ContentLoadManager.GetAssetsOfType<FacilityGameMode>().Single(x => x.RefId.ToString() == p + "FacilityGameMode/FGM_Campaign");
            var campaign = ContentLoadManager.GetAssetsOfType<FacilityCampaign>().Single(x => x.RefId.ToString() == p + "FCampaign_Main");
            var scene = ContentLoadManager.GetAssetsOfType<SceneDef>().Single(x => x.RefId.ToString() == p + "SceneDef_Facility");
            var config = new FacilityRun.Config { mode = mode.RefId, campaign = campaign.RefId, isMultiLevelRun = true,
                seed = int.Parse(text.Split(':')[0]), randomizeSeed = false, disableRepopulation = true };
            config.loadout = mode.GetLoadouts().Select(x => x.GetAsset()).First(x => x && !x.paid && x.IsUnlocked()).RefId;
            Facility.StartRun(config);
            Facility.Run.currentStage = new FacilityRun.StagePointer(0, sections[0][0] % 6);
            FLSceneManager.SceneTransitionAsync(scene, false, false);
        }

        void Report(Facility facility)
        {
            var level = facility.levelGen.level;
            var rooms = level.layout.rooms;
            float cell = level.layout.cellSize;
            var player = Singleton<Player>.I.transform.position;
            bool ground = NavMesh.SamplePosition(player, out var a, 12, NavMesh.AllAreas);
            var path = new NavMeshPath();
            bool Walk(Vector3 to, float reach) => ground && NavMesh.SamplePosition(to, out var b, reach, NavMesh.AllAreas) &&
                NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
            bool Near(RoomPlan room)
            {
                for (int dx = -2; dx <= 2; ++dx) for (int dz = -2; dz <= 2; ++dz) for (int dy = -1; dy <= 1; ++dy)
                    if (Walk(room.instance.transform.position + new Vector3(dx * 4, dy * 3, dz * 4), 2)) return true;
                return false;
            }
            var parts = map == null ? new[] { ("whole", rooms) } : map.Parts.Select(x => (x.Name, x.Plan.rooms)).ToArray();
            var sosigs = Singleton<AIManager>.I.sosigs.Where(s => s).ToArray();
            var doors = UnityEngine.Object.FindObjectsByType<Door>(FindObjectsSortMode.None);
            var machines = UnityEngine.Object.FindObjectsByType<Vendo>(FindObjectsSortMode.None);
            var loot = UnityEngine.Object.FindObjectsByType<Storable>(FindObjectsSortMode.None);
            string Count<T>(IEnumerable<T> all, int i) where T : Component => map == null ? all.Count().ToString() :
                all.Count(x => map.At(LevelLayoutUtils.WorldPosToGridCoord(x.transform.position, cell)) == map.Parts[i]).ToString();
            Vector3 World(RaidMap.Link link, Vector2Int c) => new Vector3(c.x * cell, link.Height * cell, c.y * cell);
            for (int i = 0; i < parts.Length; ++i)
            {
                // The path finder gives up on very long walks, so start at each part's own door.
                if (map != null)
                {
                    var door = map.Links.First(l => l.From == map.Parts[i] || l.To == map.Parts[i]);
                    ground = NavMesh.SamplePosition(World(door, door.From == map.Parts[i] ? door.Path[0] : door.Path.Last()), out a, 4, NavMesh.AllAreas);
                }
                var list = parts[i].Item2;
                var lost = list.Where(r => r.instance && !Near(r)).Select(r => r.profile.name).ToArray();
                Logger.LogInfo($"RAID part {parts[i].Item1}: rooms={list.Count} stairs={string.Join("+", list.Where(r => r.profile.name.Contains("Vert")).Select(r => r.profile.name.Replace("Room_", "")))} missing={list.Count(r => !r.instance)} reached={list.Count - lost.Length}/{list.Count} " +
                    $"npcs={Count(sosigs, i)} doors={Count(doors, i)} machines={Count(machines, i)} items={Count(loot, i)} box={(map == null ? "" : map.Parts[i].Box.ToString())} lost={string.Join(",", lost)}");
            }
            if (map != null)
            {
                foreach (var link in map.Links)
                {
                    var end = new Vector3(link.Path.Last().x * cell, link.Height * cell, link.Path.Last().y * cell);
                    ground = NavMesh.SamplePosition(World(link, link.Path[0]), out a, 4, NavMesh.AllAreas);
                    int run = 0, longest = 0;
                    for (int i = 2; i < link.Path.Count; ++i) longest = Mathf.Max(longest, run = link.Path[i] - link.Path[i - 1] == link.Path[i - 1] - link.Path[i - 2] ? run + 1 : 0);
                    Logger.LogInfo($"RAID {(link.Crossing ? "crossing" : "link")} {link.From.Name} - {link.To.Name} height={link.Height} length={(link.Path.Count - 1) * cell:0}m straight={(longest + 1) * cell:0}m walk={Walk(end, 3)}");
                }
                if (map.Missing.Count > 0) Logger.LogInfo("RAID missing " + string.Join(", ", map.Missing));
                var spots = doors.Select(d => d.transform.position).ToArray();
                int twice = 0;
                for (int i = 0; i < spots.Length; ++i) for (int k = 0; k < i; ++k) if ((spots[i] - spots[k]).sqrMagnitude < .25f) twice++;
                Logger.LogInfo($"RAID starts={map.Starts.Count} alive={map.Starts.Count(x => x)} ways={string.Join("/", map.Parts.Where(p => p.Start != null).Select(p => p.Start.entrancesOpen.Count(o => o)))} doubled doors={twice}");
            }
            var exit = UnityEngine.Object.FindObjectsByType<SosigGrinder>(FindObjectsSortMode.None);
            float far = rooms.Where(r => r.instance && Walk(r.instance.transform.position, 8)).Select(r => Length(path)).DefaultIfEmpty().Max();
            Logger.LogInfo($"RAID case {cases[next]}: rooms={rooms.Count} layers={string.Join("/", level.layers.Select(l => l.verticalPosition + ":" + l.grid.size + ":" + ((List<HallChunk>)AccessTools.Field(typeof(GeneratedLevel.Layer), "hallChunks").GetValue(l)).Count))} " +
                $"npcs={sosigs.Length} tracked={level.sosigs.Count} doors={doors.Length} items={loot.Length} exits={exit.Length} spawnrooms={UnityEngine.Object.FindObjectsByType<FacilitySpawnRoom>(FindObjectsSortMode.None).Length} " +
                $"furthest={far:0}m memory={before >> 20}->{Profiler.GetTotalAllocatedMemoryLong() >> 20}MB errors={errors}");
            foreach (var f in faults) Logger.LogInfo("RAID fault " + f);
            Plan(level.layout, $"plan{next}.png");
            if (map != null) Shoot(level);
        }

        static float Length(NavMeshPath path)
        {
            float total = 0;
            for (int i = 1; i < path.corners.Length; ++i) total += Vector3.Distance(path.corners[i - 1], path.corners[i]);
            return total;
        }

        static string Folder => Environment.GetEnvironmentVariable("RETUBED_LOGS");

        // The whole map from above: halls light, rooms in each facility's colour.
        void Plan(LevelLayout level, string name)
        {
            const int s = 6;
            var min = level.layers.Select(l => l.grid.min).Aggregate(Vector2Int.Min);
            var max = level.layers.Select(l => l.grid.max).Aggregate(Vector2Int.Max);
            var size = max - min + Vector2Int.one;
            var tints = new[] { new Color(.35f, .75f, .45f), new Color(.35f, .6f, .95f), new Color(.95f, .55f, .3f), new Color(.7f, .5f, .95f) };
            var pixels = Enumerable.Repeat(new Color(.08f, .09f, .11f), size.x * size.y * s * s).ToArray();
            void Fill(Vector2Int c, Color tint, int inset)
            {
                for (int x = inset; x < s - inset; ++x) for (int y = inset; y < s - inset; ++y)
                    pixels[((c.y - min.y) * s + y) * size.x * s + (c.x - min.x) * s + x] = tint;
            }
            foreach (var room in level.rooms)
            {
                int part = map == null ? 0 : Array.FindIndex(map.Parts, p => p.Plan.rooms.Contains(room));
                if (part >= 0 && map != null) part = map.Parts[part].Tier;
                var b = room.Bounds2D;
                for (int x = b.Min.x; x <= b.Max.x; ++x) for (int y = b.Min.y; y <= b.Max.y; ++y) Fill(new Vector2Int(x, y), tints[Mathf.Max(part, 0)], 0);
            }
            foreach (var layer in level.layers.OrderBy(l => l.verticalPosition))
                foreach (var c in layer.grid.AllCoords().Where(c => layer.grid.ReadCell(c).value == GridValue.Hallway))
                    Fill(c, Color.white * (layer.verticalPosition == level.layers.Max(l => l.verticalPosition) ? .95f : .6f), 1);
            if (map != null) foreach (var link in map.Links) foreach (var c in link.Path) Fill(c, link.Crossing ? new Color(1, .3f, .8f) : new Color(1, .9f, .1f), 1);
            var picture = new Texture2D(size.x * s, size.y * s, TextureFormat.RGB24, false);
            picture.SetPixels(pixels);
            File.WriteAllBytes(Path.Combine(Folder, name), picture.EncodeToPNG());
            // The same in words, for a drawing with names: tools can read this.
            var lines = new List<string>();
            foreach (var room in level.rooms)
            {
                int part = map == null ? 0 : Array.FindIndex(map.Parts, p => p.Plan.rooms.Contains(room));
                var b = room.Bounds2D;
                lines.Add($"room {(part < 0 || map == null ? -1 : map.Parts[part].Tier)} {b.Min.x} {b.Min.y} {b.Max.x} {b.Max.y} {room.verticalPosition} {(map != null && map.Parts.Any(p => p.Start == room) ? "start" : "room")} {room.profile.name}");
                foreach (var e in room.profile.entrances.Where(room.IsEntranceOpen)) { var c = room.GetEntranceCoord(e); lines.Add($"door {c.x} {c.y} {room.verticalPosition + e.verticalPosition}"); }
            }
            foreach (var layer in level.layers)
                foreach (var c in layer.grid.AllCoords().Where(c => layer.grid.ReadCell(c).value == GridValue.Hallway)) lines.Add($"hall {c.x} {c.y} {layer.verticalPosition}");
            if (map != null) foreach (var link in map.Links) lines.Add($"link {link.From.Tier} {link.To.Tier} {link.Height} {string.Join(" ", link.Path.Select(c => c.x + "," + c.y))}");
            File.WriteAllLines(Path.Combine(Folder, Path.ChangeExtension(name, ".txt")), lines);
        }

        // Looks along each connecting hallway, at both sides of the join.
        void Shoot(GeneratedLevel level)
        {
            float cell = level.layout.cellSize;
            int n = 0;
            foreach (var link in map.Links)
            {
                Vector3 Spot(Vector2Int c) => new Vector3(c.x * cell, link.Height * cell + 1.6f, c.y * cell);
                int i = link.Path.Count / 2;
                if (i > 0) Photo(Spot(link.Path[i]), Spot(link.Path[i - 1]), $"link{next}-{n}.png");
                n++;
            }
            foreach (var part in map.Parts)
            {
                var room = part.Plan.rooms[part.Plan.rooms.Count / 2];
                var entrance = room.profile.entrances.FirstOrDefault(room.IsEntranceOpen);
                if (entrance == null) continue;
                var c = room.GetEntranceCoord(entrance);
                float y = (room.verticalPosition + entrance.verticalPosition) * cell + 1.6f;
                var eye = new Vector3(c.x * cell, y, c.y * cell);
                var middle = room.Bounds2D.Min + room.Bounds2D.Max;
                var to = new Vector3(middle.x * cell / 2, y - .3f, middle.y * cell / 2);
                Photo(Vector3.MoveTowards(eye, to, cell * 1.2f), to, $"room{next}-{part.Index}-{part.Level.displayName.Replace(" ", "")}.png");
            }
        }

        static void Photo(Vector3 eye, Vector3 look, string name)
        {
            var camera = new GameObject("Raid photo").AddComponent<Camera>();
            camera.enabled = false;
            camera.nearClipPlane = .05f;
            camera.fieldOfView = 75;
            camera.useOcclusionCulling = false;
            camera.transform.position = eye;
            camera.transform.LookAt(look);
            if (Camera.main) camera.cullingMask = Camera.main.cullingMask;
            camera.gameObject.AddComponent<Footlong.PROcclusion.PROcclusionCamera>();
            var target = new RenderTexture(960, 640, 24);
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            var picture = new Texture2D(960, 640, TextureFormat.RGB24, false);
            picture.ReadPixels(new Rect(0, 0, 960, 640), 0, 0);
            RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(Folder, name), picture.EncodeToPNG());
            Destroy(camera.gameObject);
            target.Release();
        }
    }
}

namespace RetubedCoop
{
    // The probe builds the map without a raid's rules.
    // The probe looks at maps only.
    internal static class RaidLoot
    {
        internal static FacilityLootTableDef Table(int section) => throw new NotSupportedException();
    }

    internal static class LightPoints { internal static void Ahead(int most) { } }
    internal sealed class RaidMode
    {
        // The same choice as src/Plugin/RaidMode.cs.
        internal static int[] Sections(int seed)
        {
            var random = new System.Random(unchecked(seed ^ 0x52414944));
            int first = random.Next(2) == 0 ? 0 : 6, second = random.Next(2) + 1, third = random.Next(2) + 3;
            return third == 4 ? new[] { first, second, third, second } : new[] { first, second, third };
        }
        internal static int Pieces(int section, int starts) => section == 0 ? starts : 1;
        internal readonly List<RoomPlan> MoreStarts = new List<RoomPlan>();
        internal void PlaceExits(LevelLayout whole, int seed) { }
        internal void Populate(LevelLayout whole, int seed) { }
        internal FacilitySpawnRoom OwnStart(RaidMap map) => null;
    }
}
