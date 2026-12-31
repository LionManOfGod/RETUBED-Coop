using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Ballistics;
using Footlong.Content;
using Footlong.Damage;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The Stalker's crew. The Berserker runs people down and beats them with brass knuckles. The Sniper stays far
    // away and shoots once, slowly. A red laser says where, a second before it.
    internal sealed partial class RaidBots
    {
        internal const int Boss = 1, Brute = 2, Marksman = 3;

        // Host: a fist met this player. Zero is whoever plays alone.
        internal static Action<ulong, Sosig, Vector3, Vector3, float> Beat;
        internal const float FistDamage = 20, FistThrows = 16;
        // The torpedo: he throws himself at somebody, wherever they are.
        internal const float FlyDamage = 50, FlyThrows = 23.2f, FlySpeed = 22;
        // The first blow of a charge that he really ran.
        internal const float RamDamage = 30, RamThrows = 22;

        internal enum Rage { Wait, Hunt, Charge, Breathe, Torpedo, Leap, Rise }
        internal sealed class Fury
        {
            internal Rage State;
            internal bool Angry;
            // Meters a second while he runs. Zero is the game's own speed.
            internal float Rush, Usual, Until, HitAt = -99, PunchAt = -99, StunnedUntil;
            internal int Punches, Landed, Charges, Broken;
            internal float DazedAt = -1, OutAt = -1;
            internal Vector3 Run;
            internal float RanAt = -99;
            // A charge: he plants his feet until GoAt, then it is a straight line. ReadyAt is the earliest next one.
            internal bool Runs;
            internal float GoAt, ReadyAt, Length, ThoughtAt;
            internal Vector3 Way, Start;
            // A friend died or he lost a third of his health. Until when he may still launch himself.
            internal float WishUntil = -99, LaunchAt, FlewAt = -99;
            internal float Lost = 1;
            internal ulong Mark;
            internal bool Flat, Screams;
            internal ObstacleAvoidanceType? Avoids;
            // Who was in his way on this run already.
            internal readonly HashSet<Sosig> Hit = new HashSet<Sosig>();
            // Through the open air: from where, how high above the straight line, since when, how long and how far down he looks.
            internal bool Dives;
            internal Vector3 From, To, Past;
            internal float High, DivesAt, Lasts, Pitch = 80;
            internal int Dove;
            internal float LeanStrength, LeanLimit;
            internal int Flights, Hits;
            internal float ScreamAt;
            // A flight can bend once: down to a doorway, and from there on through the doors.
            internal Vector3? Via;
            // The spot he runs to because he can take off there, and when he looks at it again.
            internal Vector3? Perch;
            internal float PerchAt;
            internal int Looked;
            // Closed doors on his way, and how many he broke so far.
            internal readonly List<Door> Gates = new List<Door>();
            internal int Smashed;
            internal Prey? Prey;
            // Since when he cannot get at somebody, and where he could jump at them from.
            internal float CannotSince = -1, PathAt, LedgeAt;
            internal bool NoWay;
            internal Vector3? Ledge;
            // The last floor he stood on, how his parts stood, and the way back up when he fell from there.
            internal Vector3? Safe;
            internal (Vector3, Quaternion)[] Pose;
            internal bool Dropped, Slams;
            internal float PoseAt, RoseAt, SlowAt, SlamAt = -9, AimAt, DiveAt;
            internal readonly List<(Rigidbody, bool)> Held = new List<(Rigidbody, bool)>();
            // Whom he ran over on this charge already.
            internal readonly HashSet<ulong> Struck = new HashSet<ulong>();
        }

        internal sealed class Scope
        {
            internal bool Laser;
            internal float AimedAt = -1, OpenAt = -99, NextShot, MoveAt;
            internal Vector3 Target;
            internal int Shots, Blocked;
            // Below the eyes. The chest, or the neck when something covers the chest.
            internal float Below = .35f;
            // Why he does not shoot.
            internal string Why = "", Behind = "";
            internal ulong Prey;
            internal Transform Root;
            internal Pose Rest;
        }

        private const float Charging = 10, Jogs = 5, Seeks = 7, Tired = 3, Reach = 1.45f, Blow = .3f, Daze = 3.5f;
        // He warns this long before he runs. Then he turns by so many degrees a second at most, and hits only what is in his lane.
        private const float Plants = .7f, Turns = 12, Lane = .9f;
        // A flight drifts after somebody by this many meters a second. Everybody walks faster.
        private const float Drifts = 1.5f;
        private const float Warns = 1.1f, KeepsAway = 40, TooClose = 15, Leash = 30;

        // ---- Berserker

        // They last like the game's own boss in the Warehouses: more health than a guard's 100, half of every hit, and they
        // bleed slowly. The Berserker has twice their health, and his armor on top.
        private const float BossHealth = 150, BossResists = .5f, BossBleeds = .6f, Health = 300;
        private static void Endure(Bot bot, bool berserker)
        {
            void Set(string name, float value) => AccessTools.Field(typeof(SosigStatsProfile), name).SetValue(bot.Stats, value);
            float health = berserker ? Health : BossHealth;
            Set("_mustardVolume", health);
            Set("_damageResistance", BossResists);
            Set("_bleedingMultiplier", BossBleeds);
            bot.Body.body.SetMustard(health);
            Debug.Log($"[Bots] {bot.Name} has {bot.Body.body.Mustard:F0} health, takes {1 - bot.Stats.DamageResistance:P0} of a hit and bleeds {BossBleeds:P0}.");
        }

        private static void Toughen(Bot bot)
        {
            var parts = Object.Instantiate(bot.Body.linkStats ? bot.Body.linkStats : SosigLinkStatsProfile.Default);
            // Light, so that pistols count.
            Plate(parts, true);
            bot.LinkStats = bot.Body.linkStats = parts;
            bot.Body.body.links[2].UpdateLinkMaterial();
            Upright(bot.Body);
            Debug.Log($"[Bots] The Berserker's chest is {bot.Body.body.links[2].surfaceMaterial.Def?.name}. He wears {string.Join(", ", bot.Body.body.wearing.Select(w => w ? w.name : "nothing"))}.");
            bot.Body.brain.feelsFear = false;
        }

        // An enemy's vest is only for show. What stops bullets is the soft armor the game puts under a uniform,
        // and it is the same that this vest gives a player: good against pistols, not against rifles.
        private static void Plate(SosigLinkStatsProfile parts, bool light = false)
        {
            var uniform = ContentLoadManager.GetAssetsOfType<ItemDef>().FirstOrDefault(i => i && i.name == "SosigClothing_MilitaryUniform");
            if (!uniform || !uniform.TryGetProperty<ItemSosigWearableDef>(out _)) return;
            var chest = AccessTools.Field(typeof(SosigLinkStatsProfile), "_link2");
            var one = (SosigLinkStatsProfile.SosigLinkStats)chest.GetValue(parts);
            one.linkMaterial = (ExternalReference<SurfaceMaterialDef>)AccessTools.Field(typeof(ItemSosigWearableDef), "materialOverrideTorso").GetValue(uniform.GetProperty<ItemSosigWearableDef>());
            if (light)
            {
                object material = default(ExternalReference<SurfaceMaterialDef>);
                AccessTools.Field(typeof(ExternalReference<SurfaceMaterialDef>), "_refId").SetValue(material, "extref://footlong.base/SurfaceMaterial/Sosig_WithKevlarHG1");
                one.linkMaterial = (ExternalReference<SurfaceMaterialDef>)material;
            }
            chest.SetValue(parts, one);
        }

        private static void Armor(Bot bot)
        {
            var parts = Object.Instantiate(bot.Body.linkStats ? bot.Body.linkStats : SosigLinkStatsProfile.Default);
            Plate(parts, bot.Temper.Light);
            bot.LinkStats = bot.Body.linkStats = parts;
            bot.Body.body.links[2].UpdateLinkMaterial();
            Debug.Log($"[Bots] {bot.Name}'s chest is {bot.Body.body.links[2].surfaceMaterial.Def?.name}. He wears {string.Join(", ", bot.Body.body.wearing.Select(w => w ? w.name : "nothing"))}.");
        }

        // Brass knuckles are no gun, so nothing in the game holds them for him. They follow his chest (Swing).
        private void Fists(Bot bot)
        {
            var chest = bot.Body.body.links[2].transform;
            Figure(bot.Main, bot.Arm.Gun, false);
            Figure(bot.Second = new Grip(), BotGear.OtherFist ?? bot.Arm.Gun, true);
            void Figure(Grip hold, ItemDef item, bool left)
            {
                hold.Figure = BotGear.Build(item, chest, true, left);
                items.TryGetId(item, out uint id);
                if (left) bot.SpareId = id; else bot.GunId = id;
            }
            Swing(bot, 0);
            Debug.Log($"[Bots] {bot.Name} has {bot.Arm.Gun.name}, meshes={bot.Figure.Meshes} hands={bot.Figure.Hands}+{bot.Second.Figure.Hands}. {bot.Temper}");
        }

        private void DropFists(Bot bot)
        {
            if (bot.Fury != null) Shut(bot.Fury);
            foreach (var (hold, item) in new[] { (bot.Main, bot.Arm.Gun), (bot.Second, BotGear.OtherFist ?? bot.Arm.Gun) })
            {
                if (hold?.Figure == null) continue;
                var at = hold.Figure.Root ? new Pose(hold.Figure.Root.position, hold.Figure.Root.rotation) : new Pose(bot.Body.transform.position + Vector3.up, Quaternion.identity);
                hold.Figure.Dispose();
                hold.Figure = null;
                hold.Dropped = Items.SpawnItem(item, at.position, at.rotation);
                Drops++;
                if (hold.Dropped.TryGetComponent<Interactable>(out var thing)) Share?.Invoke(thing);
            }
        }

        private void Rest(Bot bot, float now, float stunned, string why)
        {
            var rage = bot.Fury;
            if (rage.State == Rage.Torpedo) BotVoice.Hush(bot);
            Land(bot);
            Shut(rage);
            rage.State = Rage.Breathe;
            rage.StunnedUntil = now + stunned;
            rage.Until = now + stunned + (rage.Angry ? 1 : 2);
            rage.ReadyAt = now + stunned + (rage.Angry ? 6 : 9);
            Later(stunned + .3f, bot, "tired");
            Debug.Log($"[Bots] The Berserker catches his breath, {why}. charges={rage.Charges} punches={rage.Punches} landed={rage.Landed}.");
        }

        private static readonly AccessTools.FieldRef<SosigBody, float> trauma = AccessTools.FieldRefAccess<SosigBody, float>("headTraumaAmount");
        private static readonly AccessTools.FieldRef<SosigBody, float> lies = AccessTools.FieldRefAccess<SosigBody, float>("recoveringFromBallisticTick");
        private static readonly AccessTools.FieldRef<SosigBody, BoolTimer> knockedOut = AccessTools.FieldRefAccess<SosigBody, BoolTimer>("_stunned");

        // How high he can climb on the way to this place. Zero where walls or a ceiling are in the way.
        internal static float Climb(Vector3 from, Vector3 to)
        {
            float far = (to - from).magnitude;
            if (far < 7 || far > 120) return 0;
            for (float high = Mathf.Min(far > 60 ? 13.5f : 9, far * .5f); high >= 3; high -= 1.5f) if (Airway(from, to, high)) return high;
            return 0;
        }

        // Nothing at all between here and there, in one straight line.
        internal static bool Straight(Vector3 from, Vector3 to) => (to - from).magnitude is > 6 and < 80 && Airway(from, to, 0);

        // Closed doors that a straight line goes through, the nearest first.
        private List<(Door Door, Vector3 At, float Far)> Gates(Vector3 from, Vector3 to, float beside = 1)
        {
            var line = Vector3.ProjectOnPlane(to - from, Vector3.up);
            var way = line.normalized;
            var found = new List<(Door, Vector3, float)>();
            foreach (var (gate, one, two) in doors)
            {
                if (!gate || gate.IsFullyOpen || DoorSmash.Is(gate)) continue;
                var middle = (one + two) / 2;
                var through = Vector3.ProjectOnPlane(two - one, Vector3.up).normalized;
                float slant = Vector3.Dot(way, through);
                if (Mathf.Abs(slant) < .35f) continue;
                float far = Vector3.Dot(middle - from, through) / slant;
                if (far < 0 || far > line.magnitude) continue;
                var at = from + way * far;
                at.y = Mathf.Lerp(from.y, to.y, far / line.magnitude);
                if (Mathf.Abs(middle.y - at.y) < 1.8f && Vector3.ProjectOnPlane(middle - at, Vector3.up).magnitude < beside) found.Add((gate, at, far));
            }
            return found.OrderBy(d => d.Item3).ToList();
        }

        // The doors he has to break on a straight way there. Null when there is no such way. The floor plan
        // for walking knows what is behind closed doors.
        internal List<Door> Route(Vector3 from, Vector3 to)
        {
            var gates = Gates(from, to);
            if (gates.Count == 0 || Mathf.Abs(to.y - from.y) > 1.5f || gates.Any(g => !DoorSmash.Breakable(g.Door))) return null;
            var way = Vector3.ProjectOnPlane(to - from, Vector3.up).normalized;
            float all = Vector3.ProjectOnPlane(to - from, Vector3.up).magnitude, done = 0;
            var at = from;
            foreach (var gate in gates)
            {
                if (gate.Far - 1 > done && (!NavMesh.SamplePosition(gate.At - way, out var before, .8f, NavMesh.AllAreas) || NavMesh.Raycast(at, before.position, out _, NavMesh.AllAreas))) return null;
                done = gate.Far + 1;
                if (done >= all) return gates.Select(g => g.Door).ToList();
                if (!NavMesh.SamplePosition(gate.At + way, out var behind, .8f, NavMesh.AllAreas)) return null;
                at = behind.position;
            }
            return NavMesh.Raycast(at, to, out _, NavMesh.AllAreas) ? null : gates.Select(g => g.Door).ToList();
        }

        // Every picture of a charge or a flight: what is shut in front of him bursts.
        private void Smash(Bot bot)
        {
            var rage = bot.Fury;
            bool flies = rage.State == Rage.Torpedo && rage.Dives;
            if (!flies && !(rage.State == Rage.Charge && rage.Runs)) return;
            var way = flies ? Vector3.ProjectOnPlane(Heading(rage, Time.timeSinceLevelLoad), Vector3.up).normalized : rage.Way;
            var here = bot.Body.transform.position;
            // The game would close the way again.
            foreach (var gate in rage.Gates) DoorSmash.Clear(gate, true);
            foreach (var gate in Gates(here - way * .3f, here + way * (flies ? 2.3f : 1.6f), 1.3f))
            {
                if (!DoorSmash.Breakable(gate.Door)) continue;
                DoorSmash.Break(gate.Door, way);
                rage.Smashed++;
            }
        }

        private static void Shut(Fury rage)
        {
            foreach (var gate in rage.Gates) DoorSmash.Clear(gate, false);
            rage.Gates.Clear();
        }

        // How he gets from there to somebody: how high he climbs, and the doorway he dives to when they are behind doors.
        // Less than zero when there is no way through the air.
        internal (float High, Vector3? Via) FlightFrom(Vector3 from, Vector3 to)
        {
            float far = (to - from).magnitude;
            if (far is > 6 and < 80 && Route(from, to) != null) return (0, null);
            float high = Climb(from, to);
            if (high > 0) return (high, null);
            if (Gates(from, to).Count == 0 && Straight(from, to)) return (0, null);
            foreach (var front in Doorways(to))
            {
                if (Vector3.Angle(Vector3.ProjectOnPlane(front - from, Vector3.up), Vector3.ProjectOnPlane(to - front, Vector3.up)) > 60) continue;
                high = Climb(from, front);
                if (high > 0) return (high, front);
                if (Gates(from, front).Count == 0 && Straight(from, front)) return (0, front);
            }
            return (-1, null);
        }

        // The places in front of closed doors from where it is straight on to somebody. Asked for often, so it is kept for a moment.
        private Vector3 doorwaysOf;
        private float doorwaysAt = -99;
        private readonly List<Vector3> doorways = new List<Vector3>();
        private List<Vector3> Doorways(Vector3 to)
        {
            if (Time.timeSinceLevelLoad < doorwaysAt + 1 && Time.timeSinceLevelLoad >= doorwaysAt && (to - doorwaysOf).magnitude < .5f) return doorways;
            doorwaysAt = Time.timeSinceLevelLoad;
            doorwaysOf = to;
            doorways.Clear();
            foreach (var (gate, one, two) in doors)
            {
                if (!gate || gate.IsFullyOpen || !DoorSmash.Breakable(gate)) continue;
                var middle = (one + two) / 2;
                if ((middle - to).magnitude > 35 || Mathf.Abs(middle.y - to.y) > 2) continue;
                var through = Vector3.ProjectOnPlane(two - one, Vector3.up).normalized;
                if (Vector3.Dot(to - middle, through) < 0) through = -through;
                if (NavMesh.SamplePosition(middle - through * 1.3f, out var front, .8f, NavMesh.AllAreas) && Route(front.position, to) != null) doorways.Add(front.position);
            }
            return doorways;
        }

        // Where he can take off to somebody: a few places every time, around him and around them, and the nearest one counts.
        private void Seek(Bot bot, Vector3 here, Vector3 to, float now)
        {
            var rage = bot.Fury;
            if (rage.Perch is { } old && now >= rage.PerchAt)
            {
                rage.PerchAt = now + 1;
                if (FlightFrom(old, to).High < 0) rage.Perch = null;
            }
            // Every open space on the map, once per level: from there he gets almost everybody.
            if (skies == null)
            {
                skies = new List<Vector3>();
                var floors = NavMesh.CalculateTriangulation().vertices;
                for (int i = 0; i < 1500 && floors.Length > 0 && skies.Count < 90; i++)
                {
                    var at = floors[random.Next(floors.Length)];
                    if (skies.Any(s => (s - at).sqrMagnitude < 4 * 4) || Physics.Raycast(at + Vector3.up * 1.5f, Vector3.up, 4.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                        !Physics.Raycast(at + Vector3.up * 1.5f, Vector3.up, 60, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || !NavMesh.SamplePosition(at, out var spot, 1, NavMesh.AllAreas)) continue;
                    skies.Add(spot.position);
                }
                Debug.Log($"[Bots] {skies.Count} places under a high ceiling.");
            }
            if (rage.Looked == 0) nearSkies = skies.OrderBy(s => (s - here).sqrMagnitude).ToList();
            if (rage.Looked >= 400) return;
            for (int i = 0; i < 6; i++)
            {
                rage.Looked++;
                Vector3 at;
                if (i < 3)
                {
                    if (nearSkies.Count == 0) continue;
                    at = nearSkies[0];
                    nearSkies.RemoveAt(0);
                }
                else
                {
                    float turn = (float)random.NextDouble() * Mathf.PI * 2, far = 7 + (float)random.NextDouble() * 25;
                    at = (i == 4 ? here : to) + new Vector3(Mathf.Cos(turn) * far, 0, Mathf.Sin(turn) * far);
                }
                if (!NavMesh.SamplePosition(at, out var spot, 2, NavMesh.AllAreas) || (spot.position - to).magnitude < 8 ||
                    rage.Perch is { } best && (best - here).sqrMagnitude <= (spot.position - here).sqrMagnitude || FlightFrom(spot.position, to).High < 0) continue;
                var walk = new NavMeshPath();
                if (!NavMesh.CalculatePath(here, spot.position, NavMesh.AllAreas, walk) || walk.status != NavMeshPathStatus.PathComplete) continue;
                float length = 0;
                var corners = walk.corners;
                for (int c = 1; c < corners.Length; c++) length += (corners[c] - corners[c - 1]).magnitude;
                if (length > 90) continue;
                if (rage.Perch == null) Debug.Log($"[Bots] The Berserker runs {length:F0} m to a place where he can take off, {(spot.position - to).magnitude:F0} m from somebody.");
                rage.Perch = spot.position;
                rage.PerchAt = now + 1;
                rage.WishUntil = Mathf.Max(rage.WishUntil, now + length / Seeks + 5);
            }
        }
        private List<Vector3> skies, nearSkies = new List<Vector3>();

        // The whole flight, with its bend.
        private static Vector3 Path(Fury rage, float share)
        {
            if (!(rage.Via is { } via)) return Arc(rage.From, rage.To, rage.High, share);
            float one = (via - rage.From).magnitude * (rage.High > 0 ? 1.2f : 1), two = (rage.To - via).magnitude, bend = one / Mathf.Max(.1f, one + two);
            return share < bend ? Arc(rage.From, via, rage.High, share / bend) : Vector3.Lerp(via, rage.To, (share - bend) / Mathf.Max(.001f, 1 - bend));
        }

        private static Vector3 Heading(Fury rage, float now)
        {
            float share = Mathf.Clamp01((now - rage.DivesAt) / rage.Lasts);
            return Path(rage, Mathf.Min(1, share + .03f)) - Path(rage, Mathf.Min(.97f, share));
        }

        private static bool Airway(Vector3 from, Vector3 to, float high)
        {
            const int Parts = 14;
            for (int i = 0; i < Parts; i++)
            {
                var a = Arc(from, to, high, i / (float)Parts) + Vector3.up * 1.1f;
                var b = Arc(from, to, high, (i + 1) / (float)Parts) + Vector3.up * 1.1f;
                foreach (var hit in Physics.SphereCastAll(a, i == 0 || i == Parts - 1 ? .15f : .4f, b - a, (b - a).magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    if (Solid(hit)) return false;
            }
            // Only where there is a floor and a ceiling is it a room.
            for (int i = 2; i <= 12; i += 2)
            {
                var at = Arc(from, to, high, i / 14f) + Vector3.up * 1.1f;
                if (!Physics.Raycast(at, Vector3.up, 60, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || !Physics.Raycast(at, Vector3.down, 90, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
            }
            return true;
        }

        private static bool Solid(RaycastHit hit) => !hit.rigidbody && !hit.collider.name.StartsWith("teleportblocker", StringComparison.OrdinalIgnoreCase) && !hit.collider.name.StartsWith("distantGrabBlocker", StringComparison.OrdinalIgnoreCase) && !hit.collider.GetComponentInParent<Sosig>() && !hit.collider.GetComponentInParent<Player>();

        private static bool Wall(Vector3 at, Vector3 way, float far) =>
            Physics.RaycastAll(at, way, far, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).Any(h =>
            {
                if (!Solid(h)) return false;
                hitWall = h.collider;
                return true;
            });
        private static Collider hitWall;

        // Whoever steps aside lets him fly on, up to ten meters or to the next wall.
        private static Vector3 Beyond(Vector3 from, Vector3 to)
        {
            var way = Vector3.ProjectOnPlane(to - from, Vector3.up).normalized;
            float far = 0;
            if (Mathf.Abs(to.y - from.y) < 2)
                while (far < 10 && !Wall(to + Vector3.up * 1.1f, way, far + 1.6f) && Floor(to + way * (far + 1), 1.5f) != null) far++;
            return way * far;
        }

        private static Vector3 Arc(Vector3 from, Vector3 to, float high, float share) => Vector3.Lerp(from, to, share) + Vector3.up * (4 * high * share * (1 - share));

        // Every picture of a flight. The game's own legs know only the floor, so he is carried.
        private void Soar(Bot bot, float now)
        {
            var rage = bot.Fury;
            if (!rage.Dives || rage.State != Rage.Torpedo) return;
            var line = rage.To - (rage.Via ?? rage.From);
            // He can hardly change his course, and not at all once they are beside him.
            if (rage.Prey is { } prey && prey.Id == rage.Mark && Vector3.Dot(prey.Eye - bot.Body.transform.position, line) > 0 && Floor(prey.Eye + Vector3.down * 1.5f, 2.5f) is { } below)
                rage.To = Vector3.MoveTowards(rage.To, below + rage.Past, Time.deltaTime * Drifts);
            float share = Mathf.Clamp01((now - rage.DivesAt) / rage.Lasts);
            var at = Path(rage, share);
            var way = Heading(rage, now);
            // Upright is zero, flat is 90 and straight down is 180.
            rage.Pitch = Mathf.Clamp(Vector3.Angle(way, Vector3.up), 25, 165);
            bot.Body.transform.position = at;
            // A body that nobody sees stays where it was. It has to be here when somebody does.
            var core = bot.Body.body.CoreLink ? bot.Body.body.CoreLink.transform.position : at;
            if ((core - at).magnitude > 4) bot.Body.body.Teleport(core, at + Vector3.up);
            // What stands around somebody does not save them.
            bool close = rage.Prey is { } mark && (mark.Eye + Vector3.down * .4f - at - Vector3.up * 1.1f).magnitude < 2.6f && Vector3.Dot(mark.Eye - at, way) > 0;
            if (share > .1f && share < .9f && !close && Wall(at + Vector3.up * 1.1f, way, .8f)) HitWall(bot, now, "he flew into a wall");
            else if (share >= 1)
            {
                if (rage.High > 0 && rage.Via == null) HitWall(bot, now, "he dived into the floor");
                else if (Wall(at + Vector3.up * 1.1f, line, 2.2f)) HitWall(bot, now, "he flew into a wall");
                else Rest(bot, now, 1.5f, "he flew past");
            }
        }

        // Back on the floor, wherever the dive ended.
        private static void Land(Bot bot)
        {
            var rage = bot.Fury;
            if (rage == null || !rage.Dives) return;
            rage.Dives = false;
            rage.Pitch = 80;
            if (!bot.Body || !bot.Body.brain || !bot.Body.brain.Locomotor.nav) return;
            var legs = bot.Body.brain.Locomotor.nav;
            var at = bot.Body.transform.position;
            var floor = Physics.Raycast(at + Vector3.up, Vector3.down, out var ground, 40, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? Floor(ground.point, 2) : null;
            var to = floor ?? Floor(rage.To, 3) ?? rage.From;
            legs.updatePosition = true;
            // The body follows on its own, unless something held it back.
            var core = bot.Body.body.CoreLink ? bot.Body.body.CoreLink.transform.position : to;
            if ((core - to).magnitude > 4) bot.Body.body.Teleport(core, to + Vector3.up);
            Unlink(bot.Body.brain.Locomotor);
            if (legs.enabled) legs.Warp(to); else bot.Body.transform.position = to;
            // The way there is gone after that, and the game looks for a new one only when it thinks he goes elsewhere.
            heads(bot.Body.brain.Locomotor) = to + Vector3.up * 50;
        }

        // Half of the time, and not again right away.
        private void Wish(Bot bot, float now, string why)
        {
            var rage = bot.Fury;
            if (rage.State == Rage.Torpedo || now < rage.FlewAt + 30) return;
            bool will = random.NextDouble() < .5;
            Debug.Log($"[Bots] {why}. The Berserker {(will ? "wants to launch himself" : "stays on his feet")}.");
            if (will) { rage.WishUntil = now + 20; rage.Perch = null; rage.Looked = 0; }
        }

        // Every picture: whatever dazes him or knocks him out, it is over after three and a half seconds.
        private void Dizzy(Bot bot, float now)
        {
            var rage = bot.Fury;
            var body = bot.Body.body;
            if (body.Stunned)
            {
                if (rage.OutAt < 0) { rage.OutAt = now; Debug.Log("[Bots] The Berserker is knocked out."); }
                lies(body) = Mathf.Min(lies(body), Mathf.Max(0, rage.OutAt + Daze - now));
                if (now >= rage.OutAt + Daze) knockedOut(body) = default;
            }
            else rage.OutAt = -1;
            if (!body.Concussed) { rage.DazedAt = -1; return; }
            if (rage.DazedAt < 0)
            {
                rage.DazedAt = now;
                if (rage.State is Rage.Charge or Rage.Torpedo or Rage.Leap) Rest(bot, now, Daze, "he is dazed");
                else rage.StunnedUntil = Mathf.Max(rage.StunnedUntil, now + Daze);
            }
            else if (now >= rage.DazedAt + Daze) { trauma(body) = 0; return; }
            // He staggers about on the spot.
            rage.Rush = 1.5f;
        }

        // Every picture of a charge: there is a wall in his way.
        // Whoever is in his way goes flying, guards and other squads too. Only his own two friends do not.
        internal static int Bowled;
        private void Bowl(Bot bot, float now, Vector3 chest)
        {
            var rage = bot.Fury;
            bool flies = rage.State == Rage.Torpedo && rage.Dives, runs = rage.State == Rage.Charge && rage.Runs;
            if (!flies && !runs) { if (rage.Hit.Count > 0) rage.Hit.Clear(); return; }
            var way = Vector3.ProjectOnPlane(flies ? Heading(rage, now) : rage.Way, Vector3.up).normalized;
            var all = Singleton<AIManager>.I;
            if (!all) return;
            foreach (var other in all.sosigs.ToArray())
            {
                if (!other || other == bot.Body || !other.isActiveAndEnabled || !other.body || other.body.Dead || other.team == AIManager.Team.Friendly || rage.Hit.Contains(other) || Of(other)?.Mates == this) continue;
                var links = other.body.links;
                if (links.Length < 2 || !links[1]) continue;
                var gap = links[1].transform.position - chest;
                var flat = Vector3.ProjectOnPlane(gap, Vector3.up);
                if (Mathf.Abs(gap.y) > 1.3f || flat.magnitude > Reach || Vector3.Dot(flat, way) < -.2f || Vector3.ProjectOnPlane(flat, way).magnitude > Lane) continue;
                rage.Hit.Add(other);
                Bowled++;
                var push = way * ((flies ? FlyThrows : RamThrows) * .35f) + Vector3.up * 2.5f;
                var at = links[1].transform.position;
                foreach (var part in links) if (part && part.rigidbody && !part.rigidbody.isKinematic) part.rigidbody.AddForce(push, ForceMode.VelocityChange);
                other.body.GoBallistic(1.2f);
                BodyWalls.Watch(other.gameObject, links.Where(l => l && !l.IsJointSevered).Select(l => l.rigidbody), links[1].rigidbody, 5);
                BotVoice.Struck(bot, at);
                Debug.Log($"[Bots] The Berserker {(flies ? "flies" : "runs")} into {other.name}.");
                other.body.DepleteMustard(flies ? FlyDamage : RamDamage, new Footlong.Damage.DamageSummary { amount = flies ? FlyDamage : RamDamage, position = at, direction = push, normal = -way, source = bot.Body.GetDamageSource() });
            }
        }

        private void Crash(Bot bot, float now, Vector3 chest)
        {
            var rage = bot.Fury;
            var legs = bot.Body.brain.Locomotor.nav;
            var ran = rage.Run;
            rage.Run = rage.State == Rage.Charge && legs && legs.enabled ? Vector3.ProjectOnPlane(legs.velocity, Vector3.up) : Vector3.zero;
            // The game's legs look for a way first and would wait at the doors. He does not.
            if (rage.State == Rage.Charge && rage.Runs && rage.Gates.Count > 0 && legs && legs.enabled && legs.isOnNavMesh)
            {
                var was = bot.Body.transform.position;
                float pace = Mathf.Min(Charging, 3 + 14 * (now - rage.GoAt));
                legs.Move(rage.Way * (pace * Time.deltaTime));
                if (Time.deltaTime > 0) rage.Run = Vector3.ProjectOnPlane(legs.nextPosition - was, Vector3.up) / Time.deltaTime;
            }
            if (rage.Run.magnitude > 7) rage.RanAt = now;
            if (rage.State != Rage.Charge || !rage.Runs || ran.magnitude < 6) return;
            if (rage.Prey is { } prey && !rage.Struck.Contains(prey.Id) && Vector3.ProjectOnPlane(prey.Eye - chest, Vector3.up).magnitude < 2.6f && Vector3.Dot(prey.Eye - chest, rage.Way) > 0) return;
            if (Wall(chest, rage.Way, 1.1f)) Bump(bot, now);
        }

        private void HitWall(Bot bot, float now, string why)
        {
            Rest(bot, now, Daze, why);
            if (hitWall) Debug.Log($"[Bots] It was {hitWall.transform.root.name}/{hitWall.name} on layer {hitWall.gameObject.layer}, {(bot.Fury.Prey is { } who ? (who.Eye - bot.Body.transform.position).magnitude : -1):F1} m from somebody.");
            // The game's own daze, with its stars. Dizzy ends it.
            bot.Body.body.Concuss(Daze);
        }

        private void Rampage(Bot bot, List<Bot> up, float now)
        {
            var mind = bot.Mind;
            var rage = bot.Fury;
            mind.Hold = true;
            mind.Crouch = false;
            mind.Spray = mind.Cover = null;
            var here = bot.Body.transform.position;
            if (bot.Body.body.Concussed || rage.State == Rage.Rise) { mind.Goal = here; mind.Look = null; return; }
            var head = bot.Body.body.HeadLink.transform.position;
            var preys = Known(bot, now);
            var boss = up.FirstOrDefault(m => m.Number == Boss);
            // What he has begun he ends, also when they are gone.
            if (preys.Count == 0 && rage.Prey is { } gone && rage.State is Rage.Charge or Rage.Torpedo or Rage.Leap) preys.Add(gone);
            if (preys.Count == 0)
            {
                rage.Prey = null;
                if (rage.State == Rage.Torpedo) BotVoice.Hush(bot);
                Land(bot);
                Shut(rage);
                rage.State = Rage.Wait;
                rage.Rush = 0;
                if (now < rage.StunnedUntil) { mind.Goal = here; mind.Look = null; return; }
                // He looks for them on his own.
                Prowl(bot, now);
                return;
            }
            var prey = preys.OrderBy(p => (rage.State == Rage.Torpedo && p.Id == rage.Mark ? 0 : 1e6f) + (p.Eye - head).sqrMagnitude).First();
            float away = (prey.Eye - head).magnitude;
            bool open = away < 40 && Sees(prey.Eye, head);
            rage.Prey = prey;
            var feet = Floor(prey.Eye + Vector3.down * 1.5f, 2.5f);
            if (now >= rage.WishUntil) rage.Perch = null;
            if (rage.State != Rage.Torpedo && now < rage.WishUntil && now >= rage.StunnedUntil && Ready(true) && away > 7 && feet is { } target && Flight(target) >= 0) Launch(target);
            // Not from here. In a big open space he runs to where he can climb, and from there he gets almost everybody.
            else if (rage.State is Rage.Wait or Rage.Hunt && now < rage.WishUntil && now >= rage.StunnedUntil && away > 7 && feet is { } wanted)
            {
                Seek(bot, here, wanted, now);
                if (rage.Perch is { } spot && (spot - here).magnitude > .6f)
                {
                    rage.State = Rage.Hunt;
                    rage.Rush = Seeks;
                    mind.Walk = false;
                    mind.Look = null;
                    mind.Goal = spot;
                    return;
                }
            }
            switch (rage.State)
            {
                case Rage.Torpedo:
                    mind.Walk = false;
                    mind.Look = rage.Dives ? null : prey.Eye;
                    mind.Goal = here;
                    rage.Rush = .1f;
                    if (rage.Dives || now < rage.LaunchAt) break;
                    if (Ready(true))
                    {
                        // Where they are now, or where they were a second ago when they hid.
                        float high = 0;
                        Vector3? via = null;
                        if (feet is { } mark && ((high, via) = FlightFrom(here, mark)).high >= 0) rage.To = mark;
                        else if (((high, via) = FlightFrom(here, rage.To)).high < 0) { Rest(bot, now, 1, "something is in his way"); break; }
                        rage.Dives = true;
                        if (high > 0) rage.Dove++;
                        rage.From = here;
                        rage.Via = via;
                        rage.Past = high > 0 && via == null ? Vector3.zero : Beyond(via ?? here, rage.To);
                        float far = via is { } bend ? (bend - here).magnitude * (high > 0 ? 1.2f : 1) + (rage.To - bend).magnitude : (rage.To - here).magnitude;
                        rage.To += rage.Past;
                        rage.High = high;
                        rage.DivesAt = now;
                        rage.Lasts = high > 0 && via == null ? Mathf.Max(.9f, far * 1.2f / FlySpeed) : (far + rage.Past.magnitude) / FlySpeed;
                        bot.Body.brain.Locomotor.nav.updatePosition = false;
                        Debug.Log($"[Bots] The Berserker {(high > 0 ? $"climbs {high:F1} m and dives" : "flies straight")} at somebody {away:F0} m away, and {rage.Past.magnitude:F0} m beyond{(via == null ? "" : ", through a doorway")}.");
                    }
                    else if (now > rage.LaunchAt + 1) Rest(bot, now, 1, "he could not take off");
                    break;
                case Rage.Wait:
                    rage.Rush = 0;
                    mind.Look = null;
                    // Not at the Stalker's heels, or everybody would hear where he is.
                    float behind = boss == null ? 0 : (boss.Body.transform.position - here).magnitude;
                    mind.Walk = behind < 25;
                    if (boss == null) { mind.Walk = false; if (feet is { } hunted) mind.Goal = hunted; }
                    else if (behind > 14 && Floor(boss.Body.transform.position, 2) is { } near) mind.Goal = near;
                    else if (behind < 10) mind.Goal = here;
                    // He has seen them, or a friend told him: he comes, however far it is.
                    if (away < Comes || bot.Body.brain.memory.TimeSinceHit < 1 || boss != null && Hunting == Hunt.Strike && away < 60 || rage.Angry && away < 60) rage.State = Rage.Hunt;
                    break;
                case Rage.Hunt:
                    // On foot after them, and only now and then a charge: when nothing is between them in a straight line.
                    rage.Rush = Jogs;
                    mind.Walk = false;
                    mind.Look = open && away < 12 ? prey.Eye : null;
                    if (away < 25 && Leap(bot, prey, here, feet, now)) break;
                    if (feet is { } near2)
                    {
                        // Right up to them, not into them.
                        var gap = Vector3.ProjectOnPlane(here - near2, Vector3.up);
                        mind.Goal = gap.magnitude > .8f ? near2 + gap.normalized * .6f : here;
                        if (now >= rage.ReadyAt && Ready(!open) && gap.magnitude is > 6 and < 25 && Mathf.Abs(here.y - near2.y) < 1.2f)
                        {
                            // Closed doors do not stop him, and he need not see who is behind them.
                            var shut = Route(here, near2);
                            if (shut != null || open && Gates(here, near2).Count == 0 && !NavMesh.Raycast(here, near2, out _, NavMesh.AllAreas))
                            {
                                Charge(near2);
                                foreach (var gate in shut ?? new List<Door>()) { DoorSmash.Clear(gate, true); rage.Gates.Add(gate); }
                                if (shut != null) Debug.Log($"[Bots] {shut.Count} closed doors are in his way.");
                                break;
                            }
                        }
                    }
                    if (!open && away > Comes + 10 && boss != null && !rage.Angry && Hunting != Hunt.Strike) rage.State = Rage.Wait;
                    break;
                case Rage.Leap:
                    rage.Rush = .1f;
                    mind.Walk = false;
                    mind.Goal = here;
                    mind.Look = prey.Eye;
                    break;
                case Rage.Charge:
                    mind.Walk = false;
                    mind.Goal = here;
                    var there = feet is { } to ? Vector3.ProjectOnPlane(to - here, Vector3.up) : rage.Way;
                    if (now < rage.GoAt)
                    {
                        rage.Rush = .1f;
                        mind.Look = prey.Eye;
                        if (there.magnitude > .5f) rage.Way = there.normalized;
                        break;
                    }
                    rage.Rush = Charging;
                    mind.Look = null;
                    if (!rage.Runs)
                    {
                        rage.Runs = true;
                        rage.Start = here;
                        rage.ThoughtAt = rage.SlowAt = now;
                        rage.Until = now + 15;
                    }
                    // Like a bull: a little to the side, and never back. Whoever he ran over does not turn him.
                    if (!rage.Struck.Contains(prey.Id) && there.magnitude > 2 && Vector3.Angle(rage.Way, there) < 45) rage.Way = Vector3.RotateTowards(rage.Way, there.normalized, Turns * Mathf.Deg2Rad * (now - rage.ThoughtAt), 0);
                    rage.ThoughtAt = now;
                    // Straight on until something solid stops him, or the floor ends.
                    var end = here + rage.Way * 14;
                    bool stops = NavMesh.Raycast(here, end, out var edge, NavMesh.AllAreas);
                    mind.Goal = stops ? edge.position : Floor(end, 3) ?? end;
                    if (rage.Run.magnitude > 2 || rage.Gates.Count > 0) rage.SlowAt = now;
                    if (now > rage.Until) Rest(bot, now, 1, "he ran for fifteen seconds");
                    else if ((stops && edge.distance < 1.2f || now > rage.SlowAt + .6f) && now > rage.GoAt + .15f) Bump(bot, now);
                    break;
                case Rage.Breathe:
                    rage.Rush = Tired;
                    mind.Walk = false;
                    mind.Goal = now < rage.StunnedUntil ? here : feet ?? mind.Goal;
                    mind.Look = prey.Eye;
                    if (now > rage.Until) rage.State = away < 60 ? Rage.Hunt : Rage.Wait;
                    break;
            }

            // Nobody sees the room he is in while its doors are shut.
            bool Ready(bool unseen) => bot.Body.body.FullyInControl && !bot.Body.brain.Locomotor.IsOnNavMeshLink && (unseen || !Unseen());
            bool Unseen() => bot.Body.body.occludable && bot.Body.body.occludable.SuperOccluded;

            // How high he climbs on the way there, zero for straight on, and less when he cannot fly there.
            float Flight(Vector3 to) => FlightFrom(here, to).High;

            void Launch(Vector3 to)
            {
                rage.State = Rage.Torpedo;
                rage.WishUntil = -99;
                rage.Perch = null;
                rage.Mark = prey.Id;
                rage.To = to;
                rage.LaunchAt = now + 1;
                rage.FlewAt = now;
                rage.Flights++;
                mind.Goal = here;
                rage.Screams = false;
                BotVoice.Hush(bot);
                if (BotVoice.Say(bot, "torpedo-charge") == null) bot.Body.brain.Speak(SosigVoice.Line.CombatAffirm);
                Debug.Log($"[Bots] The Berserker launches himself at somebody {away:F0} m away.");
            }

            void Charge(Vector3 to)
            {
                rage.State = Rage.Charge;
                rage.GoAt = now + Plants;
                rage.Runs = false;
                rage.Struck.Clear();
                rage.Way = Vector3.ProjectOnPlane(to - here, Vector3.up).normalized;
                rage.RanAt = -99;
                rage.Rush = .1f;
                mind.Goal = here;
                rage.Charges++;
                BotVoice.Hush(bot);
                // Without recordings the game's own shout, and not every time.
                if (BotVoice.Say(bot, "charge") == null && (rage.Charges == 1 || rage.Charges % 3 == 0)) bot.Body.brain.Speak(SosigVoice.Line.CombatAffirm);
                Debug.Log($"[Bots] The Berserker charges at {away:F0} m.");
            }
        }

        // The game leans a body by how hard it speeds up and has no real limit. At his speed he would lie flat in the air.
        internal const float LeanMost = 16;
        private static readonly AccessTools.FieldRef<SosigBody, float> leans = AccessTools.FieldRefAccess<SosigBody, float>("leaningStrength");
        private static readonly AccessTools.FieldRef<SosigBody, float> leansMost = AccessTools.FieldRefAccess<SosigBody, float>("leaningMaxAngle");
        internal static void Upright(Sosig one)
        {
            var strength = AccessTools.Field(typeof(SosigBody), "leaningStrength");
            float mix = Mathf.Clamp01((float)AccessTools.Field(typeof(SosigBody), "leanAccelVelMix").GetValue(one.body));
            float usual = (float)strength.GetValue(one.body);
            strength.SetValue(one.body, Mathf.Min(usual, LeanMost / (28 * (1 - mix) + Charging * mix)));
        }

        // As fast as a player can get with the arm swinger or Sprint Bob. So fast the Stalker runs.
        private const float PlayerFast = 6.75f, Sneaks = 5, Sprints = 6;
        // Every picture. The game sets the speed anew each time, right before this (Hush).
        internal static void Hurry(Bot bot, SosigLocomotor legs)
        {
            var rage = bot?.Fury;
            if (bot != null && rage == null && bot.KindNumber == (int)Kind.Stalker && bot.Number == Boss && legs.nav)
            {
                float able = Singleton<AIManager>.I.StatEffects.movementSpeed.Get(bot.Body);
                bot.Able = Mathf.Max(bot.Able, able);
                legs.nav.speed = (bot.Mind.Crouch ? Sneaks : PlayerFast) * Mathf.Clamp01(able / Mathf.Max(.01f, bot.Able));
                legs.nav.acceleration = Mathf.Max(legs.nav.acceleration, 20);
                return;
            }
            // The Breakers sprint to where shots are fired, until somebody is in front of them.
            if (bot != null && bot.KindNumber == (int)Kind.Breaker && legs.nav && bot.Mates.Called && !bot.Mind.Walk && !bot.Mind.Crouch && !bot.Body.brain.HasMainThreat)
            {
                float able = Singleton<AIManager>.I.StatEffects.movementSpeed.Get(bot.Body);
                bot.Able = Mathf.Max(bot.Able, able);
                legs.nav.speed = Mathf.Max(legs.nav.speed, Sprints * Mathf.Clamp01(able / Mathf.Max(.01f, bot.Able)));
                legs.nav.acceleration = Mathf.Max(legs.nav.acceleration, 16);
                return;
            }
            if (rage == null || rage.Rush <= 0 || !legs.nav) return;
            // A leg that is gone slows him too.
            float fit = Singleton<AIManager>.I.StatEffects.movementSpeed.Get(bot.Body);
            rage.Usual = Mathf.Max(rage.Usual, fit);
            legs.nav.speed = (rage.State == Rage.Charge && rage.Runs && rage.Gates.Count > 0 ? .05f : rage.Rush) * Mathf.Clamp01(fit / Mathf.Max(.01f, rage.Usual));
            bool flies = rage.State == Rage.Torpedo;
            legs.nav.acceleration = flies ? 200 : 28;
            // He runs straight through others and not around them.
            rage.Avoids ??= legs.nav.obstacleAvoidanceType;
            legs.nav.obstacleAvoidanceType = flies || rage.State == Rage.Charge && rage.Runs ? ObstacleAvoidanceType.NoObstacleAvoidance : rage.Avoids.Value;
            // Flat in the air, head first. The game's limit is in turns and not in degrees, so 1.4 are 80 degrees.
            if (flies && rage.Flat) leansMost(bot.Body.body) = rage.Pitch / 57.3f;
            if (flies != rage.Flat)
            {
                rage.Flat = flies;
                if (rage.LeanStrength == 0) { rage.LeanStrength = leans(bot.Body.body); rage.LeanLimit = leansMost(bot.Body.body); }
                leans(bot.Body.body) = flies ? 40 : rage.LeanStrength;
                leansMost(bot.Body.body) = flies ? 1.4f : rage.LeanLimit;
            }
        }

        // Every picture: his fists go on while he runs. One after the other, as fast as they come back.
        private void Punch(Bot bot, float now)
        {
            var rage = bot.Fury;
            var body = bot.Body.body;
            if (Falls(bot, now)) return;
            Dizzy(bot, now);
            Smash(bot);
            Soar(bot, now);
            Hop(bot, now);
            // One scream after the other in a random order, as long as he flies.
            if (rage.State == Rage.Torpedo && now >= rage.LaunchAt && (!rage.Screams || now >= rage.ScreamAt))
            {
                rage.ScreamAt = now + .1f;
                if (!rage.Screams) BotVoice.Hush(bot);
                rage.Screams = true;
                BotVoice.Say(bot, "torpedo");
            }
            float left = Mathf.Ceil(body.Mustard / Health * 3) / 3;
            if (left < rage.Lost - .1f && left > 0) { rage.Lost = left; Wish(bot, now, $"He has {body.Mustard / Health:P0} of his health left"); }
            Crash(bot, now, body.links[2] ? body.links[2].transform.position : bot.Body.transform.position + Vector3.up);
            Bowl(bot, now, body.links[2] ? body.links[2].transform.position : bot.Body.transform.position + Vector3.up);
            if (!body.FullyInControl || body.Concussed || now < rage.StunnedUntil || rage.State == Rage.Wait || rage.State is Rage.Torpedo or Rage.Leap && !rage.Dives || rage.State == Rage.Charge && !rage.Runs) { Swing(bot, now); return; }
            var chest = body.links[2].transform.position;
            bool Near(Prey p, float reach) { var way = p.Eye - chest; return Mathf.Abs(way.y) < 1.3f && Vector3.ProjectOnPlane(way, Vector3.up).magnitude < reach; }
            // Whoever is beside his lane is safe.
            var lane = rage.State == Rage.Charge ? rage.Way : rage.State == Rage.Torpedo ? Vector3.ProjectOnPlane(Heading(rage, now), Vector3.up).normalized : Vector3.zero;
            bool Beside(Prey p) => lane != Vector3.zero && Vector3.ProjectOnPlane(Vector3.ProjectOnPlane(p.Eye - chest, Vector3.up), lane).magnitude > Lane;
            if (now >= rage.PunchAt + Blow && Preys != null)
            {
                foreach (var prey in Preys())
                {
                    if (rage.State == Rage.Charge && rage.Struck.Contains(prey.Id) || !Near(prey, Reach) || Beside(prey) || rage.State != Rage.Torpedo && Vector3.Angle(Vector3.ProjectOnPlane(prey.Eye - chest, Vector3.up), Vector3.ProjectOnPlane(bot.Body.transform.forward, Vector3.up)) > 75 || !Sees(prey.Eye, chest)) continue;
                    rage.PunchAt = now;
                    rage.Prey = prey;
                    rage.Punches++;
                    rage.HitAt = now;
                    rage.Landed++;
                    BotVoice.Say(bot, "fight");
                    var way = Vector3.ProjectOnPlane(prey.Eye - chest, Vector3.up).normalized;
                    bool flew = rage.State == Rage.Torpedo;
                    bool leapt = rage.State == Rage.Leap, ran = rage.State == Rage.Charge, ram = leapt || ran && now < rage.RanAt + .4f;
                    if (leapt) { LeapHits++; Debug.Log("[Bots] The Berserker jumps right at somebody and hits."); }
                    else if (ram) Debug.Log("[Bots] The Berserker hits with the whole charge behind it.");
                    BotVoice.Struck(bot, prey.Eye + Vector3.down * .4f);
                    Beat?.Invoke(prey.Id, bot.Body, prey.Eye + Vector3.down * .4f - way * .15f, way * (flew ? FlyThrows : ram ? RamThrows : FistThrows) + Vector3.up * (flew || ram ? 6 : 4.4f), flew ? FlyDamage : ram ? RamDamage : FistDamage);
                    // Whoever survives it has a moment to hit back.
                    if (flew) { rage.Hits++; rage.State = Rage.Breathe; BotVoice.Hush(bot, prey.Eye + Vector3.down * .4f); Rest(bot, now, 1.5f, "he hit like a torpedo"); }
                    else if (leapt) Rest(bot, now, .8f, "he jumped");
                    // Right over them, and on.
                    else if (ran) rage.Struck.Add(prey.Id);
                    break;
                }
            }
            Swing(bot, now);
        }

        private static void Swing(Bot bot, float now)
        {
            var rage = bot.Fury;
            var chest = bot.Body.body.links[2].transform;
            float since = now - rage.PunchAt;
            int side = rage.Punches % 2;
            bool runs = rage.State == Rage.Charge && rage.Runs;
            Place(bot.Main.Figure, 1, side == 1);
            Place(bot.Second?.Figure, -1, side == 0);
            void Place(BotGear.Figure figure, float mirror, bool swings)
            {
                if (figure == null || !figure.Root) return;
                float step = Mathf.Sin(now * (runs ? 16 : 2) + (mirror > 0 ? 0 : Mathf.PI));
                // Up in front of his face. While he runs they pump.
                var at = new Vector3(.2f * mirror, .1f + step * (runs ? .05f : .012f), .34f + step * (runs ? .1f : 0));
                var fingers = new Vector3(-.15f * mirror, .55f, 1);
                // Both fists first, over his head.
                if (rage.State == Rage.Rise || rage.State == Rage.Torpedo && now >= rage.LaunchAt) { at = new Vector3(.13f * mirror, .85f, .12f); fingers = new Vector3(0, 1, .05f); swings = false; }
                if (swings && since < Blow + .08f && rage.Prey is { } prey)
                {
                    float far = Mathf.Sin(Mathf.Clamp01(since / (Blow + .08f)) * Mathf.PI);
                    var way = chest.InverseTransformDirection(prey.Eye + Vector3.down * .3f - chest.position).normalized;
                    at = Vector3.Lerp(at, new Vector3(.06f * mirror, .05f, 0) + way * .82f, far);
                    fingers = Vector3.Slerp(fingers.normalized, way, far);
                }
                var turn = Quaternion.LookRotation(fingers, new Vector3(.55f * mirror, 1, -.2f)) * Quaternion.Inverse(figure.Wrist.rotation);
                figure.Root.localRotation = turn;
                figure.Root.localPosition = at - turn * figure.Wrist.position;
            }
        }

        private static readonly AccessTools.FieldRef<SosigLocomotor, Vector3> heads = AccessTools.FieldRefAccess<SosigLocomotor, Vector3>("destination");
        private static readonly System.Reflection.MethodInfo onLink = AccessTools.PropertySetter(typeof(SosigLocomotor), "IsOnNavMeshLink");
        internal static readonly AccessTools.FieldRef<NavMeshLinkExtension, Door> doorOf = AccessTools.FieldRefAccess<NavMeshLinkExtension, Door>("door");
        // For trials.
        internal static int Thawed;

        // The game's enemies wait in a doorway until its door is open, for ever if need be, and even when they have long been
        // thrown somewhere else. This ends the wait. The result is the door.
        private static Door Unlink(SosigLocomotor legs)
        {
            if (!legs.IsOnNavMeshLink) return null;
            var door = legs.OnNavMeshLinkExt ? doorOf(legs.OnNavMeshLinkExt) : null;
            if (legs.nav.enabled && legs.nav.isOnNavMesh && legs.nav.isOnOffMeshLink) legs.nav.CompleteOffMeshLink();
            onLink.Invoke(legs, new object[] { false });
            return door;
        }

        // One of the Stalker's crew wants to go somewhere and does not move. After a flight or a fall the legs can lose their way,
        // and the game does not look for it again while the place stays the same.
        private void Unfreeze(Bot bot, float now)
        {
            var body = bot.Body.body;
            var legs = bot.Body.brain.Locomotor;
            var mind = bot.Mind;
            var here = bot.Body.transform.position;
            if (now < bot.AroundUntil && (bot.Around - here).sqrMagnitude > 1) { mind.Goal = bot.Around; mind.Walk = false; }
            var rage = bot.Fury;
            bool busy = !body.FullyInControl || body.Concussed || !legs.nav || rage != null && (rage.State is Rage.Torpedo or Rage.Charge or Rage.Leap || now < rage.StunnedUntil);
            // The body hangs behind something that its legs walked past.
            float apart = body.CoreLink ? Vector3.ProjectOnPlane(body.CoreLink.transform.position - here, Vector3.up).magnitude : 0;
            if (busy || apart < 1.6f) bot.ApartSince = -1;
            else if (bot.ApartSince < 0) bot.ApartSince = now;
            else if (now > bot.ApartSince + 1.5f)
            {
                bot.ApartSince = -1;
                Thawed++;
                Debug.Log($"[Bots] {bot.Name} hangs {apart:F1} m behind the own legs and comes along.");
                body.Teleport(body.CoreLink.transform.position, here + Vector3.up);
            }
            if (busy || Vector3.ProjectOnPlane(mind.Goal - here, Vector3.up).magnitude < 1.5f || (here - bot.StillAt).sqrMagnitude > .5f * .5f)
            {
                bot.StillAt = here;
                bot.StillSince = now;
                bot.Unfroze = 0;
                return;
            }
            // The others may wait for a door that takes its time.
            if (now < bot.StillSince + (legs.IsOnNavMeshLink && rage == null ? 5 : 2) + bot.Unfroze * 2) return;
            bot.Unfroze++;
            Thawed++;
            var nav = legs.nav;
            bool on = nav.enabled && nav.isOnNavMesh;
            Debug.Log($"[Bots] {bot.Name} stands still at {here:F1} and wants to {mind.Goal:F1}, for {now - bot.StillSince:F0} s. legs={nav.enabled}/{on} path={(on ? nav.hasPath + "/" + nav.pathStatus + "/" + nav.isStopped : "none")} speed={nav.speed:F1} link={legs.IsOnNavMeshLink} state={(rage == null ? "" : rage.State.ToString())} body={apart:F1} m away mind={bot.Body.brain.CurrentBehavior?.GetType().Name}.");
            if (!nav.enabled) return;
            nav.updatePosition = true;
            bool linked = legs.IsOnNavMeshLink;
            var shut = Unlink(legs);
            if (shut && rage != null && (shut.transform.position - here).magnitude < 3.5f && DoorSmash.Breakable(shut))
            {
                // He does not wait for doors.
                DoorSmash.Break(shut, Vector3.ProjectOnPlane(mind.Goal - here, Vector3.up).normalized);
                rage.Smashed++;
            }
            if ((!on || linked) && Floor(here, 4) is { } floor) nav.Warp(floor);
            if (!nav.isOnNavMesh) return;
            if (nav.isStopped) nav.isStopped = false;
            // Makes the game look for the way again.
            heads(legs) = here + Vector3.up * 50;
            if (bot.Unfroze < 2) return;
            // He cannot get there at all. He looks for another place instead of staring at a wall.
            for (int i = 0; i < 12; i++)
            {
                var turn = Quaternion.Euler(0, random.Next(360), 0) * Vector3.forward * (4 + 8 * (float)random.NextDouble());
                if (Floor(here + turn, 1.5f) is not { } spot || !Reachable(here, spot)) continue;
                bot.Around = spot;
                bot.AroundUntil = now + 3;
                break;
            }
        }

        // ---- Sniper

        private void Snipe(Bot bot, float now)
        {
            var mind = bot.Mind;
            var scope = bot.Scope;
            mind.Hold = true;
            mind.Spray = mind.Cover = null;
            var here = bot.Body.transform.position;
            var head = bot.Body.body.HeadLink.transform.position;
            var preys = Known(bot, now);
            if (!bot.Held || !bot.Held.Gun) { Lower(bot); return; }
            // He covers the Stalker, and the Berserker when the Stalker is dead. He never hunts on his own.
            var friend = Members.Where(m => m != bot && m.Alive).OrderBy(m => m.Fury == null ? 0 : 1).FirstOrDefault();
            var with = friend?.Body.transform.position ?? here;
            bool strayed = (with - here).sqrMagnitude > Leash * Leash;
            if (preys.Count == 0)
            {
                Lower(bot);
                scope.Why = "knows of nobody";
                if (friend == null) { Prowl(bot, now); return; }
                mind.Look = null;
                mind.Crouch = false;
                mind.Walk = (with - here).magnitude < 20;
                if ((with - here).magnitude > 12 && Floor(with, 2) is { } behind) mind.Goal = behind; else if ((with - here).magnitude < 8) mind.Goal = here;
                return;
            }
            // His rifle has to see them too, and it is lower than his eyes.
            var arms = here + Vector3.up * 1.3f;
            bool Open(Prey p) => (p.Eye - head).sqrMagnitude < 110 * 110 && Sees(p.Eye, head) && Sees(p.Eye + Vector3.down * .15f, arms);
            var near = preys.OrderBy(p => (p.Eye - head).sqrMagnitude).First();
            // Somebody is at his door. He is no good up close and leaves.
            if ((near.Eye - head).magnitude < TooClose && Sees(near.Eye, head))
            {
                if (scope.Why != "too close") BotVoice.Say(bot, "close");
                scope.Why = "too close";
                Lower(bot);
                mind.Walk = mind.Crouch = false;
                mind.Look = null;
                if (now >= scope.MoveAt || (here - mind.Goal).sqrMagnitude < 2)
                {
                    scope.MoveAt = now + 2.5f;
                    mind.Goal = Hide(bot, preys, near.Eye, 22, 60, true) ?? mind.Goal;
                }
                return;
            }
            var seen = preys.Where(Open).OrderBy(p => (p.Id == scope.Prey ? 0 : 20) + (p.Hurt ? 0 : 10) + (p.Eye - head).magnitude * .1f).ToList();
            if (seen.Count > 0)
            {
                var prey = seen[0];
                if (prey.Id != scope.Prey) scope.AimedAt = -1;
                scope.Prey = prey.Id;
                scope.OpenAt = now;
                scope.Target = prey.Eye + Vector3.down * scope.Below;
                mind.Look = prey.Eye;
                scope.Why = "waits between shots";
                if (scope.Blocked > 2)
                {
                    scope.Blocked = 0;
                    scope.Below = .35f;
                    Debug.Log($"[Bots] The Sniper gives up a shot at {(prey.Eye - head).magnitude:F0} m, {scope.Behind}.");
                    scope.NextShot = now + 2;
                    Lower(bot);
                    Perch(prey);
                    return;
                }
                if (now >= scope.NextShot && !bot.Body.hands.Reloading && bot.Held.Gun.RoundsLeft > 0)
                {
                    mind.Goal = here;
                    mind.Crouch = false;
                    if (scope.AimedAt < 0) { scope.AimedAt = now; BotVoice.Say(bot, "aim"); }
                    scope.Why = "aims";
                    return;
                }
                // Between two shots he moves back until he is far enough away.
                if ((prey.Eye - head).magnitude < KeepsAway && now >= scope.MoveAt) Perch(prey);
                return;
            }
            scope.Why = "sees nobody";
            if (now > scope.OpenAt + .5f)
            {
                if (scope.AimedAt >= 0) Debug.Log("[Bots] The Sniper lost sight of his target.");
                Lower(bot);
            }
            mind.Look = near.Eye;
            mind.Crouch = false;
            mind.Walk = (near.Eye - head).magnitude < 30 && !strayed;
            if (now >= scope.MoveAt || (here - mind.Goal).sqrMagnitude < 2 && now >= scope.MoveAt - 3) Perch(near);

            // Far away, but with a clear view, and near his friend.
            void Perch(Prey prey)
            {
                scope.MoveAt = now + 5;
                Vector3? best = null;
                float most = float.MinValue;
                for (int i = 0; i < 24; i++)
                {
                    bool beside = friend != null && i < 15;
                    var middle = i < 5 ? here : beside ? with : prey.Eye;
                    var turn = Quaternion.Euler(0, random.Next(360), 0) * Vector3.forward * (i < 5 ? 4 + 14 * (float)random.NextDouble() : beside ? 5 + 22 * (float)random.NextDouble() : 20 + 50 * (float)random.NextDouble());
                    if (!NavMesh.SamplePosition(middle + turn, out var spot, 4, NavMesh.AllAreas)) continue;
                    float far = (spot.position - prey.Eye).magnitude;
                    if (far < 18) continue;
                    float apart = (spot.position - with).magnitude;
                    // Without a view he follows his friend a few steps behind. Alone he stays about as near as he dares, or he would never find one.
                    float worth = (Sees(prey.Eye + Vector3.down * .2f, spot.position + Vector3.up * 1.35f) ? 60 + Mathf.Min(far, 60) : 30 - Mathf.Abs(friend != null ? apart - 12 : far - 28)) - (spot.position - here).magnitude * (strayed ? 0 : .3f) -
                        (friend != null ? Mathf.Max(0, apart - Leash) * 4 : 0);
                    if (worth <= most || !Reachable(here, spot.position)) continue;
                    most = worth;
                    best = spot.position;
                }
                if (best is { } to) mind.Goal = to;
            }
        }

        private static void Lower(Bot bot)
        {
            bot.Scope.AimedAt = -1;
            bot.Scope.Laser = false;
        }

        // Every picture: the rifle points where the shot goes, and so does the laser on it.
        private void Aim(Bot bot, float now)
        {
            var scope = bot.Scope;
            var figure = bot.Figure;
            if (figure == null || !figure.Root || !bot.Held || !bot.Held.Gun) { scope.Laser = false; return; }
            var gun = bot.Held.Gun;
            if (scope.Root != figure.Root) { scope.Root = figure.Root; scope.Rest = new Pose(figure.Root.localPosition, figure.Root.localRotation); }
            figure.Root.localPosition = scope.Rest.position;
            figure.Root.localRotation = scope.Rest.rotation;
            scope.Laser = false;
            if (scope.AimedAt >= 0 && bot.Body.body.FullyInControl && !bot.Body.hands.Reloading)
            {
                // Whoever he aims at goes on moving between two of his thoughts.
                if (Preys != null) foreach (var prey in Preys()) if (prey.Id == scope.Prey) scope.Target = prey.Eye + Vector3.down * scope.Below;
                bot.Body.brain.Hands.AimAt(scope.Target, .3f);
                bot.Body.brain.Hands.DominantHand.Posture = SosigHands.Posture.Aimed;
                var way = scope.Target - figure.Root.TransformPoint(figure.Muzzle);
                var turn = Quaternion.FromToRotation(figure.Root.rotation * figure.MuzzleTurn * Vector3.forward, way);
                if (Quaternion.Angle(Quaternion.identity, turn) < 25)
                {
                    var grip = figure.Root.TransformPoint(figure.Grip);
                    figure.Root.SetPositionAndRotation(grip + turn * (figure.Root.position - grip), turn * figure.Root.rotation);
                    scope.Laser = true;
                }
                // The warning starts when it can be seen.
                else { scope.AimedAt = now; scope.Why = "turns"; }
            }
            var muzzle = figure.Root.TransformPoint(figure.Muzzle);
            gun.Muzzle.SetPositionAndRotation(muzzle, scope.Laser ? Quaternion.LookRotation(scope.Target - muzzle) : figure.Root.rotation * figure.MuzzleTurn);
            BotGear.Beam(figure, scope.Laser);
            if (!scope.Laser || now < scope.AimedAt + Warns) return;
            // Not through a friend, and not into a door that closed.
            if (Physics.Raycast(muzzle, scope.Target - muzzle, out var hit, (scope.Target - muzzle).magnitude - .5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                (!hit.rigidbody && !hit.collider.GetComponentInParent<Player>() || hit.collider.GetComponentInParent<Sosig>() is { } friend && friend != bot.Body && friend.team == bot.Body.team)) { scope.AimedAt = now - Warns * .7f; scope.Blocked++; scope.Below = .15f; scope.Behind = "behind " + hit.collider.name + " at " + hit.distance.ToString("F1") + " m"; return; }
            scope.Blocked = 0;
            scope.Below = .35f;
            gun.Muzzle.rotation = Quaternion.LookRotation(scope.Target + UnityEngine.Random.insideUnitSphere * .1f - muzzle);
            gun.TryToFire();
            scope.Shots++;
            Debug.Log($"[Bots] The Sniper shot at {(scope.Target - muzzle).magnitude:F0} m.");
            scope.NextShot = now + 3.5f + 2 * (float)random.NextDouble();
            Lower(bot);
            BotGear.Beam(figure, false);
        }

        // A rifle bullet goes straight through a player, and the game counts that as a scratch. From the Sniper it is
        // a real wound: 40 health in the chest, never more, and less further down. Armor has already taken its share, and nobody else's shots change.
        internal const float ShotDamage = 40;
        internal static int Snipes;
        // The game takes this share of a hit in the chest, after armor.
        private static float Chest => Singleton<Player>.I && AccessTools.Field(typeof(Player), "_hitboxTorso").GetValue(Singleton<Player>.I) is PlayerHitbox box && box ? Mathf.Clamp(box.DamageMultiplier, .05f, 1) : 1;
        internal static void Sniped(HitSummary hit, ref float __result)
        {
            if (__result <= 0) return;
            var by = hit.Source.Source.entity;
            foreach (var bot in known.Values)
            {
                if (bot.Scope == null || !bot.Body || bot.Body.GetDamageSource().entity != by) continue;
                Snipes++;
                float before = __result;
                __result = Mathf.Min(__result * 3.5f, ShotDamage / Mathf.Max(.01f, RemoteTarget.NativeScale * Chest));
                Debug.Log($"[Bots] The Sniper's shot hits a player, {before * RemoteTarget.NativeScale:F0} became {__result * RemoteTarget.NativeScale:F0} health before the place of the hit counts, chest {Chest:F2}.");
                return;
            }
        }

        // ---- All of them

        private void Everybody(float now)
        {
            if (Squad != Kind.Stalker) return;
            foreach (var bot in Members)
            {
                if (!bot.Alive || !bot.Body.isActiveAndEnabled) { if (bot.Fury?.State is Rage.Torpedo or Rage.Leap or Rage.Rise) { Land(bot); Release(bot); bot.Fury.State = Rage.Wait; } if (bot.Scope != null && bot.Scope.Laser) { bot.Scope.Laser = false; if (bot.Figure != null) BotGear.Beam(bot.Figure, false); } continue; }
                if (bot.Fury != null) Punch(bot, now); else if (bot.Scope != null) Aim(bot, now);
            }
        }

        // One of the three is dead. The Stalker disappears for a while, the Berserker loses his temper.
        private void Alone(Bot fallen)
        {
            foreach (var bot in Members.Where(m => m != fallen && m.Alive))
                if (bot.Fury != null) { bot.Fury.Angry = true; if (bot.Fury.State == Rage.Wait) bot.Fury.Until = 0; Wish(bot, Time.timeSinceLevelLoad, "A friend is dead"); }
                else if (bot.Number == Boss && Hunting != Hunt.Flee) { Hunting = Hunt.Flee; huntAt = Time.timeSinceLevelLoad; moveAt = 0; bot.Mind.Spray = bot.Mind.Cover = null; }
        }
    }
}
