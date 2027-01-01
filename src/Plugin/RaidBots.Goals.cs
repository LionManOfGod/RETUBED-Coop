using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // What each squad is after while nobody fights it.
    // Magpies steal and get away with it. Wardens guard something and hunt whoever they have seen.
    // Breakers go where shots are fired. Timmies lose each other. The Stalker picks the weakest (RaidBots.Kinds).
    internal sealed partial class RaidBots
    {
        internal sealed class Find
        {
            internal Interactable Item;
            internal ItemDef Def;
            internal Vector3 At;
            internal int Worth;
            internal float Again;
        }

        private const int Pockets = 3, Enough = 5;
        private const float HuntFor = 180, Whiff = 8;
        internal int Stolen, Spilled, Escaped, Hunts, Alarms, LostOnes;
        internal bool Chasing => quarry != null;
        internal Vector3 Goal => goal;
        internal Vector3? Post => post;

        // Where this squad wants to be. Null: anywhere.
        private Vector3? Want(List<Bot> up, Bot leader, float now) => Summoned && !leaving ? summons : Curious && !leaving && quarry == null ? noise : Squad switch
        {
            Kind.Magpie => leaving ? wayOut : leader.Wants != null ? Floor(leader.Wants.At, 2) : null,
            Kind.Warden => quarry != null ? Floor(track, 4) : now < roundsUntil && Rooms < roundsTo ? null : post,
            Kind.Breaker => now < noiseAt + 45 ? noise : cull,
            _ => null
        };

        private void Aims(List<Bot> up, float now)
        {
            switch (Squad)
            {
                case Kind.Magpie: Steal(up, now); break;
                case Kind.Warden: Watch(up, now); break;
                case Kind.Breaker: Listen(up, now); Cull(up, now); break;
                case Kind.Timmy: Stray(up, now); break;
            }
            if (Squad != Kind.Breaker && Squad != Kind.Stalker) Wonder(up, now);
        }

        private static Vector3? Floor(Vector3 at, float within) => NavMesh.SamplePosition(at, out var floor, within, NavMesh.AllAreas) ? floor.position : (Vector3?)null;

        // On foot, and not through a door that needs a card.
        private bool Reachable(Vector3 from, Vector3 to)
        {
            var way = new NavMeshPath();
            if (!NavMesh.CalculatePath(from, to, NavMesh.AllAreas, way) || way.status != NavMeshPathStatus.PathComplete) return false;
            var corners = way.corners;
            foreach (var (gate, one, two) in doors)
            {
                if (!gate || !gate.IsLocked && !(barred.TryGetValue(gate, out float until) && Time.timeSinceLevelLoad < until)) continue;
                var middle = (one + two) / 2;
                for (int i = 0; i + 1 < corners.Length; i++)
                {
                    var leg = corners[i + 1] - corners[i];
                    float along = leg.sqrMagnitude < .0001f ? 0 : Mathf.Clamp01(Vector3.Dot(middle - corners[i], leg) / leg.sqrMagnitude);
                    if ((corners[i] + leg * along - middle).sqrMagnitude < 1) return false;
                }
            }
            return true;
        }

        // ---- Magpies

        private List<Find> finds;
        private bool leaving;
        private Vector3? wayOut;
        private float lookAt, exitAt, arrivedAt, bornAt;

        // What lies where the level put it. Things that a player brought or moved are never taken,
        // and neither are guns, ammunition, key cards and what stands for sale.
        private static List<Find> Valuables()
        {
            var found = new List<Find>();
            // What is far from everybody sleeps, but it is there.
            foreach (var thing in Object.FindObjectsByType<Storable>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var item = thing.interactable;
                if (!item || !item.throwable || item.IsCompoundBody || item.IsBeingHeld || thing.IsInStorage || thing.keyItem || thing.bag || thing.wearable || thing.sosigHoldable ||
                    thing.childStorages != null && thing.childStorages.Length > 0 || item.GetComponent<FirearmBase>() || item.GetComponent<Magazine>() || item.GetComponent<SecCard>() ||
                    item.GetComponent<Attachment>() || item.GetComponent<StoreBox>() || item.GetComponent<PowerupCapsule>() || item.GetComponent<HandGrenade>() || item.GetComponent<TechGrenade>() || item.GetComponentInChildren<SimpleDestructible>(true) ||
                    item.GetComponentInParent<Sosig>() || item.GetComponentInParent<Player>() || !item.TryGetComponent<SerializableObjectRoot>(out var root)) continue;
                var def = root.ItemDef.GetAsset();
                if (!def || def.HasProperty<ItemRoundDef>() || def.HasProperty<ItemRoundContainerDef>() || !def.TryGetProperty<ItemVendableDef>(out var sold) || sold.TotalMaterials <= 0) continue;
                found.Add(new Find { Item = item, Def = def, At = item.transform.position, Worth = sold.TotalMaterials });
            }
            return found;
        }

        private static bool Untouched(Find find) => find.Item && !find.Item.IsBeingHeld &&
            (find.Item.transform.position - find.At).sqrMagnitude < .5f * .5f && !(find.Item.TryGetComponent<Storable>(out var kept) && kept.IsInStorage);

        private static bool There(Find find) => Untouched(find) && find.Item.gameObject.activeInHierarchy;

        private static bool Bare(Vector3 from, Find find)
        {
            var way = find.Item.transform.position - from;
            foreach (var hit in Physics.RaycastAll(from, way, way.magnitude, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
            {
                if (hit.collider.GetComponentInParent<Sosig>()) continue;
                return hit.collider.transform.IsChildOf(find.Item.transform);
            }
            return true;
        }

        // Not inside a closed box.
        private static bool Open(Find find)
        {
            var at = find.Item.transform.position;
            if (Bare(at + Vector3.up * 1.2f, find)) return true;
            for (int i = 0; i < 4; i++) if (Bare(at + Vector3.up * .7f + Quaternion.Euler(0, i * 90, 0) * Vector3.forward * .9f, find)) return true;
            return false;
        }

        private void Steal(List<Bot> up, float now)
        {
            if (bornAt == 0)
            {
                bornAt = now;
                Debug.Log($"[Bots] {They} see {finds.Count} things worth taking.");
            }
            int carried = up.Sum(b => b.Loot.Count);
            if (!leaving && (carried >= Enough || carried > 0 && now > bornAt + 240)) Pack(now);
            if (now >= lookAt)
            {
                lookAt = now + 1.5f;
                finds.RemoveAll(f => !Untouched(f));
                if (leaving && wayOut == null && now >= exitAt)
                {
                    exitAt = now + 20;
                    wayOut = Exits().OrderBy(e => (e - up[0].Body.transform.position).sqrMagnitude).Where(e => Reachable(up[0].Body.transform.position, e)).Select(e => (Vector3?)e).FirstOrDefault();
                    Debug.Log($"[Bots] {They} have {carried} things and leave, exit={wayOut}.");
                }
                var first = up.FirstOrDefault(m => m.Held) ?? up[0];
                foreach (var bot in up)
                {
                    if (bot.Wants != null && (!There(bot.Wants) || now > bot.WantsUntil)) { bot.Wants.Again = now + 120; bot.Wants = null; }
                    if (leaving || !bot.Held || bot.Mind.Scared || bot.Body.brain.HasMainThreat || bot.Loot.Count >= Pockets) { bot.Wants = null; bot.Errand = null; continue; }
                    if (bot.Wants != null) continue;
                    bot.Errand = null;
                    var from = first.Body.transform.position;
                    float reach = bot == first ? 45 : 14;
                    foreach (var find in finds.Where(f => now > f.Again && f.Item.gameObject.activeInHierarchy && (f.At - from).sqrMagnitude < reach * reach && !up.Any(m => m.Wants == f))
                        .OrderByDescending(f => f.Worth / (6 + (f.At - bot.Body.transform.position).magnitude)).Take(4).ToList())
                    {
                        if (!(Floor(find.At, 2) is { } spot) || !Open(find) || !Reachable(bot.Body.transform.position, spot)) { find.Again = now + 120; continue; }
                        bot.Wants = find;
                        bot.WantsUntil = now + 45;
                        if (bot != first) bot.Errand = spot;
                        break;
                    }
                }
            }
            foreach (var bot in up)
            {
                if (bot.Wants == null || !There(bot.Wants) || bot.Mind.Scared) continue;
                var way = bot.Wants.Item.transform.position - bot.Body.transform.position;
                if (Mathf.Abs(way.y) > 2.2f || Vector3.ProjectOnPlane(way, Vector3.up).sqrMagnitude > 1.7f * 1.7f) continue;
                Take(bot, now);
            }
            if (leaving && wayOut is { } door && up.Any(m => (m.Body.transform.position - door).sqrMagnitude < 3.5f * 3.5f))
            {
                if (arrivedAt == 0) arrivedAt = now;
                // Best when nobody looks.
                var preys = Preys?.Invoke().ToList() ?? new List<Prey>();
                foreach (var bot in up)
                    if ((bot.Body.transform.position - door).sqrMagnitude < 6 * 6 && !bot.Body.brain.HasMainThreat &&
                        (now > arrivedAt + 5 || !preys.Any(p => (p.Eye - bot.Body.transform.position).sqrMagnitude < 40 * 40 && Sees(p.Eye, bot.Body.body.HeadLink.transform.position)))) Leave(bot);
            }
            else arrivedAt = 0;
        }

        internal void TrialPack() => Pack(Time.timeSinceLevelLoad);
        private void Pack(float now)
        {
            leaving = true;
            StopResponding();
            wayOut = null;
            exitAt = lookAt = now;
        }

        private void Take(Bot bot, float now)
        {
            var find = bot.Wants;
            bot.Wants = null;
            bot.Errand = null;
            finds.Remove(find);
            if (!find.Item.TryGetComponent<SerializableObjectRoot>(out var root)) return;
            bot.Loot.Add((find.Def, root.InstanceSeed));
            Stolen++;
            Debug.Log($"[Bots] {bot.Name} takes {find.Def.name}, worth {find.Worth}, now has {bot.Loot.Count}.");
            Object.Destroy(find.Item.gameObject);
        }

        // Everything he took lies beside him.
        private void Spill(Bot bot)
        {
            var at = bot.Body.transform.position + Vector3.up * .7f;
            for (int i = 0; i < bot.Loot.Count; i++)
            {
                var (def, seed) = bot.Loot[i];
                var thing = Items.SpawnItem(def, at + Quaternion.Euler(0, i * 137, 0) * Vector3.forward * .25f, Quaternion.Euler(0, random.Next(360), 0));
                if (!thing) continue;
                if (thing.TryGetComponent<SerializableObjectRoot>(out var root)) root.InstanceSeed = seed;
                Spilled++;
                if (thing.TryGetComponent<Interactable>(out var item)) Share?.Invoke(item);
            }
            Debug.Log($"[Bots] {bot.Name} loses {bot.Loot.Count} stolen things.");
            bot.Loot.Clear();
        }

        private void Leave(Bot bot)
        {
            Debug.Log($"[Bots] {bot.Name} got away with {bot.Loot.Count} things.");
            Escaped++;
            bot.Loot.Clear();
            bot.Gone = true;
            bot.Figure?.Dispose();
            if (bot.Held) Object.Destroy(bot.Held.gameObject);
            bot.Body.gameObject.SetActive(false);
            Object.Destroy(bot.Body.gameObject);
        }

        private static readonly AccessTools.FieldRef<FacilityLevelExit, SosigGrinder> exitMachine = AccessTools.FieldRefAccess<FacilityLevelExit, SosigGrinder>("grinder");
        private static IEnumerable<Vector3> Exits()
        {
            foreach (var exit in Present.All<FacilityLevelExit>())
            {
                var machine = exitMachine(exit);
                if (machine && machine.isActiveAndEnabled && !machine.Locked && Floor(machine.GetPosition(), 4) is { } spot) yield return spot;
            }
        }

        // ---- Wardens

        private Vector3? post;
        private ulong? quarry;
        private Vector3 track;
        private float seenAt, whiffAt;

        private void Watch(List<Bot> up, float now)
        {
            var preys = Preys?.Invoke().ToList() ?? new List<Prey>();
            foreach (var bot in up)
            {
                if (!bot.Body.brain.HasMainThreat || !bot.Body.brain.MainThreat.canSee) continue;
                var at = bot.Body.brain.MainThreat.GetPosition();
                foreach (var prey in preys)
                {
                    if ((prey.Eye - at).sqrMagnitude > 2 * 2) continue;
                    if (quarry == null) { Hunts++; Debug.Log($"[Bots] {They} hunt a player."); }
                    quarry = prey.Id;
                    track = prey.Eye;
                    seenAt = now;
                    whiffAt = now + Whiff;
                    return;
                }
            }
            if (quarry == null) return;
            // Down, gone, or too long out of sight.
            if (!preys.Any(p => p.Id == quarry) || now > seenAt + HuntFor)
            {
                quarry = null;
                Debug.Log($"[Bots] {They} give up the hunt.");
                return;
            }
            if (now < whiffAt) return;
            // They find his trail again and again, but never exactly.
            whiffAt = now + Whiff;
            track = preys.First(p => p.Id == quarry).Eye + Quaternion.Euler(0, random.Next(360), 0) * Vector3.forward * (5 * (float)random.NextDouble());
        }

        // Beside the door of whoever is locked up, or where the most valuable things lie.
        private void ChoosePost(Vector3 here)
        {
            foreach (var captive in Object.FindObjectsByType<TrappedNPC>(FindObjectsInactive.Include, FindObjectsSortMode.None).OrderBy(c => (c.transform.position - here).sqrMagnitude))
            {
                var at = captive.transform.position;
                foreach (var (gate, one, two) in doors.Where(d => d.Door && d.Door.IsLocked && (d.Door.transform.position - at).sqrMagnitude < 15 * 15).OrderBy(d => (d.Door.transform.position - at).sqrMagnitude))
                {
                    bool far = (one - at).sqrMagnitude > (two - at).sqrMagnitude;
                    var outside = far ? one : two;
                    if (!(Floor(outside + Vector3.ProjectOnPlane(outside - (far ? two : one), Vector3.up).normalized, 2) is { } spot) || !Reachable(here, spot)) continue;
                    post = spot;
                    Debug.Log($"[Bots] {They} guard {captive.name} at {spot:F0}.");
                    return;
                }
            }
            var goods = Valuables();
            foreach (var room in rooms.OrderByDescending(r => goods.Where(g => (g.At - r).sqrMagnitude < 6 * 6).Sum(g => g.Worth)).Take(5))
            {
                if (!(Floor(room, 4) is { } spot) || !Reachable(here, spot)) continue;
                post = spot;
                Debug.Log($"[Bots] {They} guard the goods at {spot:F0}.");
                return;
            }
        }

        // Each one has his own side and looks away from what they guard.
        // After a while they walk through a few rooms and come back.
        private float guardSince, guardAt = -99, roundsUntil = -99;
        private int roundsTo;
        private void Guard(List<Bot> up, Vector3 middle, float now)
        {
            if (now > guardAt + 40) guardSince = now;
            guardAt = now;
            if (now > guardSince + 35)
            {
                roundsUntil = now + 240;
                roundsTo = Rooms + 4;
                guardAt = -99;
                Debug.Log($"[Bots] {They} make their rounds.");
                return;
            }
            for (int i = 0; i < up.Count; i++)
            {
                var bot = up[i];
                if (Away(bot) || now < bot.NextWander) continue;
                bot.NextWander = now + 10 + 14 * (float)random.NextDouble();
                var side = Quaternion.Euler(0, i * 360f / up.Count + random.Next(-40, 40), 0) * Vector3.forward;
                if (Floor(middle + side * (1.2f + 2 * (float)random.NextDouble()), 1) is { } spot && !NavMesh.Raycast(middle, spot, out _, NavMesh.AllAreas)) bot.Mind.Goal = spot;
                bot.Mind.Walk = true;
                bot.Mind.Crouch = false;
                bot.Mind.Spray = null;
                bot.Mind.Look = middle + side * 10 + Vector3.up;
            }
        }

        // ---- Breakers

        internal bool TrialReach(Vector3 to) => Floor(to, 4) is { } spot && Reachable(Members[0].Body.transform.position, spot);
        private Vector3 noise;
        private float noiseAt = float.NegativeInfinity, heardAt, deafAt = -99;
        // Loud guns carry through the whole map, but only a player's fight brings them from that far.
        private const float FarEars = 220, Loud = 60;
        // On their way to the shots they stay awake, however far from everybody they are.
        internal bool Called => Summoned || Curious || Squad == Kind.Breaker && Time.timeSinceLevelLoad < noiseAt + 45;

        // The host shares these two places across shots, alarms and forced doors.
        // A squad may change destination without taking a second place.
        internal const int ResponseLimit = 2;
        private static readonly List<RaidBots> responders = new(ResponseLimit);
        private static bool Finished(RaidBots s) => !s.Called || s.leaving || s.Complete && !s.Members.Any(b => b.Alive);
        internal static bool Full
        {
            get
            {
                responders.RemoveAll(Finished);
                return responders.Count >= ResponseLimit;
            }
        }
        private bool Respond()
        {
            if (leaving || Complete && !Members.Any(m => m.Alive)) return false;
            if (responders.Contains(this)) return true;
            if (Full) return false;
            responders.Add(this);
            return true;
        }
        private void StopResponding()
        {
            noiseAt = float.NegativeInfinity;
            summonsUntil = -1;
            responders.Remove(this);
        }

        private Vector3 summons;
        private float summonsUntil = -1;
        internal bool Summoned => Time.timeSinceLevelLoad < summonsUntil;
        internal static int AlarmCalls;
        private static void Alarmed(Vector3? __0, float ___lastAlertStartTime)
        {
            if (Time.timeSinceLevelLoad < ___lastAlertStartTime + 5) return;
            var squads = known.Values.Where(b => b.Alive).Select(b => b.Mates).Distinct().ToArray();
            if (squads.Length == 0) return;
            var at = __0 ?? (Singleton<Player>.I ? Singleton<Player>.I.transform.position : Vector3.zero);
            AlarmCalls++;
            Dispatch(squads, at);
        }

        internal static void Dispatch(IEnumerable<RaidBots> squads, Vector3 at)
        {
            // Redirect existing investigators first, then try the nearest living squads.
            var candidates = squads.Where(s => !s.leaving && s.Members.Any(m => m.Alive))
                .OrderByDescending(s => s.Called)
                .ThenBy(s => (s.Members.First(m => m.Alive).Body.transform.position - at).sqrMagnitude);
            int sent = 0;
            foreach (var squad in candidates)
            {
                if (squad.Summon(at) && ++sent == ResponseLimit) break;
            }
            Debug.Log($"[Alarm] {sent} boss squads responding at {at}.");
        }

        internal bool Summon(Vector3 at)
        {
            if (!((Floor(at, 4) ?? Floor(at, 12)) is { } spot) || !Respond()) return false;
            noiseAt = float.NegativeInfinity;
            // The same alarm rings again and again.
            bool news = !Summoned || (spot - summons).sqrMagnitude > 15 * 15;
            summons = spot;
            summonsUntil = Time.timeSinceLevelLoad + 120;
            refusedUntil = 0;
            foreach (var bot in Members) if (bot.Alive && bot.Fury != null) { bot.Fury.Angry = true; if (bot.Fury.State == Rage.Wait) bot.Fury.Until = 0; }
            if (news && Members.FirstOrDefault(m => m.Alive) is { } first) BotVoice.Say(first, "help");
            return true;
        }

        // Investigators approach different spots near the shots.
        internal int Strolls;
        // Long enough to walk over from the other end of the map.
        internal bool Curious => Squad != Kind.Breaker && Time.timeSinceLevelLoad < noiseAt + 180;
        private void Wonder(List<Bot> up, float now)
        {
            var first = up[0].Body.transform.position;
            if (Curious && (first - noise).sqrMagnitude < 4 * 4) { noiseAt = float.NegativeInfinity; deafAt = now; }
            // Those who are there already look around for a moment before the next shot draws them on.
            if (Summoned || leaving || quarry != null || now < deafAt + 10 || up.Any(m => m.Body.brain.HasMainThreat)) return;
            foreach (var (at, when, reach) in Gunfire.Shots)
            {
                if (when <= heardAt || now > when + 5) continue;
                float far = (at - first).magnitude;
                if (far > (reach < Loud ? reach : FarEars) || Preys?.Invoke().Any(p => (p.Eye - at).sqrMagnitude < 12 * 12) != true) continue;
                heardAt = when + 4;
                // Never exactly there.
                Vector3? spot = null;
                for (int i = 0; i < 4 && spot == null; i++)
                    if (Floor(at + Quaternion.Euler(0, random.Next(360), 0) * Vector3.forward * Mathf.Lerp(3, 9, (float)random.NextDouble()), 3) is { } near && Reachable(first, near)) spot = near;
                if (spot == null) { deafAt = now; return; }
                if (!Respond()) return;
                if (!Curious)
                {
                    Strolls++;
                    BotVoice.Say(up[0], "noise");
                    Debug.Log($"[Bots] {They} heard shots {far:F0} m away and go to look.");
                }
                noise = spot.Value;
                noiseAt = now;
                return;
            }
        }

        private void Listen(List<Bot> up, float now)
        {
            if (Summoned) return;
            var first = up[0].Body.transform.position;
            foreach (var (at, when, reach) in Gunfire.Shots)
            {
                if (when <= heardAt || now > when + 5) continue;
                if ((at - first).sqrMagnitude > reach * reach && (reach < Loud || (at - first).sqrMagnitude > FarEars * FarEars ||
                    Preys?.Invoke().Any(p => (p.Eye - at).sqrMagnitude < 12 * 12) != true)) continue;
                // Not their own shots.
                if (Members.Any(m => m.Alive && (m.Body.transform.position - at).sqrMagnitude < 6 * 6)) continue;
                heardAt = when + .5f;
                if (!(Floor(at, 4) is { } spot) || !Reachable(first, spot))
                {
                    if (now > deafAt + 30) { deafAt = now; Debug.Log($"[Bots] {They} hear shots {(at - first).magnitude:F0} m away and find no way there."); }
                    continue;
                }
                if (!Respond()) return;
                if (now >= noiseAt + 45)
                {
                    Alarms++;
                    BotVoice.Say(up[0], "help");
                    Debug.Log($"[Bots] {They} run to the shots, {(spot - first).magnitude:F0} m.");
                }
                noise = spot;
                noiseAt = now;
                break;
            }
            if (now < noiseAt + 45 && (up[0].Body.transform.position - noise).sqrMagnitude < 4 * 4) noiseAt = float.NegativeInfinity;
        }

        // ---- Timmies

        private float strayAt;

        private void Stray(List<Bot> up, float now)
        {
            foreach (var bot in up)
                if (bot.Errand is { } there && (bot.Mind.Scared || bot.Body.brain.HasMainThreat || now > bot.ErrandUntil || (bot.Body.transform.position - there).sqrMagnitude < 2 * 2)) bot.Errand = null;
            if (strayAt == 0) strayAt = now + 15 + 20 * (float)random.NextDouble();
            if (now < strayAt) return;
            strayAt = now + 2;
            if (up.Count < 2 || step != Step.Roam || now < fightUntil || up.Any(b => b.Errand != null)) return;
            var first = up.FirstOrDefault(m => m.Held) ?? up[0];
            var lost = up.Where(b => b != first && b.Held).OrderBy(_ => random.Next()).FirstOrDefault();
            if (lost == null) return;
            var here = lost.Body.transform.position;
            foreach (var room in rooms.Where(r => (r - here).sqrMagnitude > 8 * 8).OrderBy(r => (r - here).sqrMagnitude).Take(7).OrderBy(_ => random.Next()))
            {
                if (!(Floor(room, 4) is { } spot) || !Reachable(here, spot)) continue;
                lost.Errand = spot;
                lost.ErrandUntil = now + 25;
                LostOnes++;
                strayAt = now + 40 + 30 * (float)random.NextDouble();
                Debug.Log($"[Bots] {lost.Name} is lost.");
                return;
            }
        }

        // A frightened Timmy runs to the others. Not past what frightens him.
        private Vector3? Friend(Bot bot, Vector3 danger)
        {
            var here = bot.Body.transform.position;
            var mate = Members.Where(m => m != bot && m.Alive && m.Body.isActiveAndEnabled && (m.Body.transform.position - here).sqrMagnitude > 5 * 5 &&
                (m.Body.transform.position - danger).sqrMagnitude > 6 * 6 && Vector3.Dot((m.Body.transform.position - here).normalized, (danger - here).normalized) < .6f)
                .OrderBy(m => (m.Body.transform.position - here).sqrMagnitude).FirstOrDefault();
            return mate?.Body.transform.position;
        }
    }

    // The game's own ears hear next to nothing through a wall.
    internal static class Gunfire
    {
        internal static readonly List<(Vector3 At, float When, float Reach)> Shots = new List<(Vector3, float, float)>();

        internal static void Start(Harmony patch)
        {
            Shots.Clear();
            Footlong.PortCompat.PortGameEvents.Shot -= Fired;
            Footlong.PortCompat.PortGameEvents.Shot += Fired;
            Footlong.PortCompat.PortGameEvents.Explosion -= Blew;
            Footlong.PortCompat.PortGameEvents.Explosion += Blew;
            patch.Patch(AccessTools.Method(typeof(AIManager), nameof(AIManager.SoundEvent), new[] { typeof(PerceivableSoundProfile), typeof(Vector3), typeof(AIManager.Team) }),
                postfix: new HarmonyMethod(typeof(Gunfire), nameof(Heard)));
        }

        private static void Heard(PerceivableSoundProfile profile, Vector3 position)
        {
            if (profile == null || profile.SoundType != AIAudio.SoundType.Gunshot) return;
            Add(position, Mathf.Clamp(profile.MaxDistance, 5, 85));
        }

        // The guns of guards and zombies make no sound for other ears.
        private static void Fired(Vector3 position, Object source) { if (source is SosigGun) Add(position, 85); }
        internal static void Noise(Vector3 position, float reach) => Add(position, reach);
        private static void Blew(Vector3 position, Object source) => Add(position, 85);

        private static void Add(Vector3 position, float reach)
        {
            if (Shots.Count >= 12) Shots.RemoveAt(0);
            Shots.Add((position, Time.timeSinceLevelLoad, reach));
        }
    }

    // The squads leave the shopkeepers alone. Whoever is locked up counts as a friend of the players otherwise.
    internal static class Mercy
    {
        internal static void Start(Harmony patch)
        {
            patch.Patch(AccessTools.Method(typeof(SosigBrain), "ThreatPerception"), postfix: new HarmonyMethod(typeof(Mercy), nameof(Spare)));
            patch.Patch(AccessTools.Method(typeof(SosigLocomotor), nameof(SosigLocomotor.MoveTo)), prefix: new HarmonyMethod(typeof(Mercy), nameof(Footing)));
            Gunfire.Start(patch);
        }

        internal static int Mended;

        // In a fight the game picks a place without looking whether anybody can stand there, often behind a wall, and
        // then the fighter does not move at all. Ours go that way as far as the floor reaches.
        private static void Footing(SosigLocomotor __instance, ref Vector3 newDestination)
        {
            if (RaidBots.Of(__instance.sosig) == null || !__instance.nav.enabled || (newDestination - __instance.Destination).sqrMagnitude < .04f ||
                NavMesh.SamplePosition(newDestination, out _, 2, NavMesh.AllAreas) ||
                !NavMesh.SamplePosition(__instance.transform.position, out var here, 2, NavMesh.AllAreas)) return;
            NavMesh.Raycast(here.position, newDestination, out var edge, NavMesh.AllAreas);
            newDestination = edge.hit ? edge.position : here.position;
            Mended++;
        }

        private static void Spare(SosigBrain __instance, ref Threat ____mainThreat)
        {
            if (____mainThreat.entity == Unity.Entities.Entity.Null || RaidBots.Of(__instance.sosig) == null) return;
            foreach (var spawner in SosigNPCSpawner.All)
                if (spawner && spawner.Sosig && spawner.Sosig.AIEntity == ____mainThreat.entity) { ____mainThreat = default; return; }
        }
    }
}
