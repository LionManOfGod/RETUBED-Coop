using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using Footlong;
using Footlong.Content;
using Footlong.PCG;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    // The raid's squads in the game's normal levels. Each facility has its own squad, easy ones
    // first. They are nobody's friends: they fight the players and whoever works there.
    internal static class RunSquads
    {
        // A trial keeps them awake.
        internal static float Far = 90;
        private const float Near = 80, Away = 45;
        internal static ConfigEntry<bool> On;
        internal static ConfigEntry<int> Others;
        // The boss of each level of a run, easy ones first.
        internal static readonly (RaidBots.Kind Kind, string Name)[] Bosses =
        {
            (RaidBots.Kind.Timmy, "Timmies"), (RaidBots.Kind.Magpie, "Magpies"), (RaidBots.Kind.Warden, "Wardens"), (RaidBots.Kind.Breaker, "Breakers"), (RaidBots.Kind.Stalker, "Stalker")
        };
        internal static readonly ConfigEntry<int>[] Chances = new ConfigEntry<int>[Bosses.Length];
        internal static bool Any => On.Value && (Others.Value > 0 || Chances.Any(c => c.Value > 0));

        internal static void Bind(ConfigFile file)
        {
            var range = new AcceptableValueRange<int>(0, 100);
            On = file.Bind("Bosses", "Bosses in normal levels", false, "Whether the squads from the raids are in normal levels at all, when you host or play alone. Raids have them either way.");
            for (int i = 0; i < Bosses.Length; i++)
                Chances[i] = file.Bind("Bosses", $"Level {i + 1} {Bosses[i].Name}", 100, new ConfigDescription($"How often, in percent, the {Bosses[i].Name} are in level {i + 1} of a run. In a room the host's setting counts.", range));
            Others = file.Bind("Bosses", "Additional squads", 100, new ConfigDescription("How often other squads come along, in percent of the usual. At 100 each one's chance is 10 percent on level 1 and 30 percent on level 5. The Wardens and the Stalker, who comes without his crew, start on level 3, and the Breakers stay in the Habs. In a room the host's setting counts.", range));
        }

        private static bool TrialAll;
        internal static void TrialOdds(int own, int others)
        {
            foreach (var chance in Chances) chance.Value = own;
            Others.Value = others;
            TrialAll = others >= 100;
        }
        internal static readonly List<RaidBots> Bots = new List<RaidBots>();
        private static readonly HashSet<GameObject> sleeping = new HashSet<GameObject>();
        private static int errors;
        private static Harmony patch;
        private static float next;

        internal static RaidBots.Kind? Of(string level) => level switch
        {
            "Upper Reach" or "Infected Reach" => RaidBots.Kind.Timmy,
            "Offices" => RaidBots.Kind.Magpie,
            "Warehouses" => RaidBots.Kind.Warden,
            "Habs" => RaidBots.Kind.Breaker,
            "Stilts" => RaidBots.Kind.Stalker,
            _ => null
        };

        internal static RaidBots.Kind? Here(out string level)
        {
            level = Facility.Run?.GetCurrentLevel()?.GetLevel()?.displayName;
            // Everybody's daily run has to be the same.
            var mode = Facility.Run?.config?.GetMode();
            var usual = mode && mode.name.IndexOf("Daily", StringComparison.OrdinalIgnoreCase) < 0 ? Of(level) : null;
            // The boss goes with the level's number, also when the maps come in another order. A single map has its usual one.
            var run = Facility.Run;
            if (usual == null || run.bakedCampaign == null || run.bakedCampaign.Length == 0 || run.config.isMultiLevelRun == false) return usual;
            int number = run.bakedCampaign.Take(run.currentStage.biome).Sum(b => b.levels.Length) + run.currentStage.stage;
            if (number < 0 || number >= Bosses.Length) return usual;
            // The Breakers live in the Habs. Whoever would be there takes their level.
            if (usual == RaidBots.Kind.Breaker) return usual;
            if (Bosses[number].Kind != RaidBots.Kind.Breaker) return Bosses[number].Kind;
            var levels = run.bakedCampaign.SelectMany(b => b.levels).ToList();
            int habs = levels.FindIndex(l => l.GetLevel()?.displayName == "Habs");
            return habs >= 0 && habs < Bosses.Length ? Bosses[habs].Kind : usual;
        }

        // From 1 to 5. A map on its own counts as its usual level.
        private static int Number(string level)
        {
            var run = Facility.Run;
            int number = run.bakedCampaign == null || run.bakedCampaign.Length == 0 || run.config.isMultiLevelRun == false ? Array.FindIndex(Bosses, b => b.Kind == Of(level)) :
                run.bakedCampaign.Take(run.currentStage.biome).Sum(b => b.levels.Length) + run.currentStage.stage;
            return Mathf.Clamp(number + 1, 1, Bosses.Length);
        }

        // Percent, for a squad that is not this level's own.
        internal static int Odds(RaidBots.Kind kind, int number)
        {
            if (kind == RaidBots.Kind.Breaker || number < 3 && kind != RaidBots.Kind.Timmy && kind != RaidBots.Kind.Magpie) return 0;
            return Mathf.Min(100, (5 + 5 * number) * Others.Value / 100);
        }

        internal static void Spawn(Facility facility, bool alone, List<Vector3> eyes)
        {
            if (!(Here(out string level) is { } kind)) return;
            int seed = Facility.Run.seed;
            foreach (char letter in level) seed = unchecked(seed * 31 + letter);
            var random = new System.Random(unchecked(seed ^ 0x52554e53));
            var kinds = new List<RaidBots.Kind>();
            if (On.Value && random.Next(100) < Chances[Array.FindIndex(Bosses, b => b.Kind == kind)].Value) kinds.Add(kind);
            // Everybody who is not there yet rolls once, each with their own luck. All of them can be.
            foreach (var other in Enumerable.Range(0, RaidBots.Kinds).Select(k => (RaidBots.Kind)k).Where(k => !kinds.Contains(k)).OrderBy(_ => random.Next()).ToArray())
                if (On.Value && (TrialAll || random.Next(100) < Odds(other, Number(level)))) kinds.Add(other);
            if (kinds.Count == 0) { Debug.Log($"[Bots] No squad in {level} this time."); return; }
            var rooms = facility.levelGen.level.layout.rooms.Where(r => r.instance && !Closed(r.instance)).Select(r => r.instance.transform.position).ToList();
            if (alone) Prepare();
            Debug.Log($"[Bots] Bosses in {level}: {string.Join(", ", kinds)}.");
            foreach (var one in kinds) waiting.Enqueue(() => Spawn(one, level, eyes, rooms, random, seed, one == kind || TrialAll ? 9 : 1));
        }

        // A room brings these along.
        private static void Prepare()
        {
            if (patch != null) return;
            patch = new Harmony("lionmanofgod.coop.squads");
            Hush.Start(patch, false);
            GrenadeSense.Start(patch);
            TwinGuns.Start(patch);
            Mercy.Start(patch);
        }

        // An alarm calls another squad, whoever is in this level already.
        internal static RaidBots Send(RaidBots.Kind kind, Vector3 start, bool alone)
        {
            var facility = Present.First<Facility>();
            if (!facility) return null;
            if (alone) Prepare();
            var rooms = facility.levelGen.level.layout.rooms.Where(r => r.instance && !Closed(r.instance)).Select(r => r.instance.transform.position).ToList();
            var squad = new RaidBots(kind, Bots.Count, start, rooms, unchecked(Facility.Run.seed + 7 * (Bots.Count + 1)));
            Bots.Add(squad);
            starts.Add(squad.Start);
            return squad;
        }

        // One squad after the other, each once the one before is whole.
        private static readonly Queue<Action> waiting = new Queue<Action>();
        private static readonly List<Vector3> starts = new List<Vector3>();
        internal static void Spawn(RaidBots.Kind kind, string level, List<Vector3> eyes, List<Vector3> rooms, System.Random random, int seed, int members = 9)
        {
            var path = new NavMeshPath();
            Vector3? start = null, spare = null;
            float most = 0;
            // Five squads do not always fit at that distance from each other.
            foreach (float apart in new[] { 25f, 12f })
            {
            if (start != null || most > 25) break;
            foreach (var room in rooms.OrderBy(_ => random.Next()))
            {
                float away = eyes.Min(e => (e - room).magnitude);
                // Not in the middle of another squad.
                if (starts.Any(s => (s - room).sqrMagnitude < apart * apart)) continue;
                if (away <= most && away < Away || !NavMesh.SamplePosition(room, out var floor, 4, NavMesh.AllAreas) || !NavMesh.SamplePosition(eyes[0], out var here, 4, NavMesh.AllAreas) ||
                    !NavMesh.CalculatePath(here.position, floor.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                if (away >= Away) { start = floor.position; break; }
                most = away;
                spare = floor.position;
            }
            }
            if (start == null && most > 25) start = spare;
            if (start == null) { Debug.LogWarning($"[Bots] Nowhere to start in {level}."); return; }
            var squad = new RaidBots(kind, Bots.Count, start.Value, rooms, seed, kind == RaidBots.Kind.Stalker ? members : 9);
            Bots.Add(squad);
            starts.Add(squad.Start);
            Debug.Log($"[Bots] {kind} in {level}, {eyes.Min(e => (e - squad.Start).magnitude):F0} m away.");
        }

        // Ways in and out, and whoever is locked up, stay as they are.
        private static bool Closed(RoomInstance room) => room.GetComponentInChildren<FacilitySpawnRoom>(true) || room.GetComponentInChildren<FacilityLevelExit>(true) ||
            room.GetComponentInChildren<TrappedNPC>(true);

        internal static void Tick(List<Vector3> eyes)
        {
            if (patch != null) { Hush.Tick(); GrenadeSense.Tick(); }
            if (waiting.Count > 0 && Bots.All(b => b.Complete))
                try { waiting.Dequeue()(); }
                catch (Exception error) { Debug.LogError("[Bots] A squad is missing in this level: " + error); }
            if (Bots.Count == 0) return;
            if (Time.unscaledTime >= next && eyes.Count > 0)
            {
                next = Time.unscaledTime + .5f;
                foreach (var squad in Bots)
                {
                    // They wake up together.
                    var up = squad.Members.Where(m => m.Body).ToList();
                    if (up.Count == 0) continue;
                    float away = RaidBots.Turn(Bots, squad) ? 0 : up.Min(m => eyes.Min(e => (e - m.Body.transform.position).magnitude));
                    foreach (var body in up.Select(m => m.Body.gameObject))
                        if (sleeping.Contains(body)) { if (away < Near) { sleeping.Remove(body); EnemyRest.Wake(body); } }
                        else if (away > Far && body.activeInHierarchy) { sleeping.Add(body); EnemyRest.Sleep(body); }
                }
            }
            foreach (var squad in Bots)
                try { squad.Tick(); }
                catch (Exception error) { if (errors++ < 20) Debug.LogError($"[Bots] The {squad.Squad} squad: " + error); }
        }

        internal static void TrialClear()
        {
            foreach (var squad in Bots)
            {
                squad.Dispose();
                foreach (var bot in squad.Members) if (bot.Body) UnityEngine.Object.Destroy(bot.Body.gameObject);
            }
            Bots.Clear();
            starts.Clear();
        }

        internal static void Leave()
        {
            foreach (var squad in Bots) squad.Dispose();
            Bots.Clear();
            waiting.Clear();
            sleeping.Clear();
            starts.Clear();
            if (patch == null) return;
            patch.UnpatchSelf();
            patch = null;
            Hush.Clear();
        }
    }
}
