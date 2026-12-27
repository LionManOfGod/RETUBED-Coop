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
        internal const float FistDamage = 25, FistThrows = 8;
        // The torpedo: he throws himself at somebody, wherever they are.
        internal const float FlyDamage = 80, FlyThrows = 11.6f, FlySpeed = 22;
        // The first blow of a charge that he really ran. Nobody is thrown faster than 12 (Throw).
        internal const float RamDamage = 40, RamThrows = 11;

        internal enum Rage { Wait, Charge, Breathe, Torpedo }
        internal sealed class Fury
        {
            internal Rage State;
            internal bool Angry;
            // Meters a second while he runs. Zero is the game's own speed.
            internal float Rush, Usual, Since, Until, Closest = 99, HitAt = -99, PunchAt = -99, StunnedUntil;
            internal int Punches, Landed, Charges, Broken;
            internal float DazedAt = -1, OutAt = -1;
            internal Vector3 Run;
            internal float RanAt = -99;
            internal bool Rammed;
            // A friend died or he lost a third of his health. Until when he may still launch himself.
            internal float WishUntil = -99, LaunchAt, FlewAt = -99, MovedAt;
            internal float Lost = 1;
            internal ulong Mark;
            internal bool Flat, Screams;
            // Through the open air: from where, how high above the straight line, since when, how long and how far down he looks.
            internal bool Dives;
            internal Vector3 From, To;
            internal float High, DivesAt, Lasts, Pitch = 80;
            internal int Dove;
            internal float LeanStrength, LeanLimit;
            internal int Flights, Hits;
            internal bool Struck;
            internal Prey? Prey;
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

        private const float Charging = 10, Tired = 4.5f, Reach = 1.45f, Blow = .2f, Daze = 2;
        private const float Warns = 1.1f, KeepsAway = 40, TooClose = 15;

        // ---- Berserker

        // What makes him hard to stop. Head and chest take little, his legs take everything.
        private static void Toughen(Bot bot)
        {
            void Set(string name, object value) => AccessTools.Field(typeof(SosigStatsProfile), name).SetValue(bot.Stats, value);
            Set("_mustardVolume", 180f);
            Set("_bleedingMultiplier", .5f);
            bot.Body.body.SetMustard(180);
            var parts = Object.Instantiate(bot.Body.linkStats ? bot.Body.linkStats : SosigLinkStatsProfile.Default);
            void Part(int link, float share)
            {
                var field = AccessTools.Field(typeof(SosigLinkStatsProfile), "_link" + link);
                var one = (SosigLinkStatsProfile.SosigLinkStats)field.GetValue(parts);
                one.integrityDamageMultiplier *= share;
                one.staggerDamageMultiplier *= share;
                one.mustardLossMultiplier *= share;
                field.SetValue(parts, one);
            }
            Part(3, .35f);
            Part(2, .4f);
            // An enemy's vest is only for show. What stops bullets is the soft armor the game puts under a uniform,
            // and it is the same that this vest gives a player: good against pistols, not against rifles.
            var uniform = ContentLoadManager.GetAssetsOfType<ItemDef>().FirstOrDefault(i => i && i.name == "SosigClothing_MilitaryUniform");
            bool vest = uniform && uniform.TryGetProperty<ItemSosigWearableDef>(out _);
            if (vest)
            {
                var chest = AccessTools.Field(typeof(SosigLinkStatsProfile), "_link2");
                var one = (SosigLinkStatsProfile.SosigLinkStats)chest.GetValue(parts);
                one.linkMaterial = (ExternalReference<SurfaceMaterialDef>)AccessTools.Field(typeof(ItemSosigWearableDef), "materialOverrideTorso").GetValue(uniform.GetProperty<ItemSosigWearableDef>());
                chest.SetValue(parts, one);
            }
            bot.LinkStats = bot.Body.linkStats = parts;
            bot.Body.body.links[2].UpdateLinkMaterial();
            Upright(bot.Body);
            Debug.Log($"[Bots] The Berserker's chest is {bot.Body.body.links[2].surfaceMaterial.Def?.name}. He wears {string.Join(", ", bot.Body.body.wearing.Select(w => w ? w.name : "nothing"))}.");
            bot.Body.brain.feelsFear = false;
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

        // Which part was hit: his legs carry the charge.
        private void Stagger(Bot bot, Vector3 at)
        {
            var links = bot.Body.body.links;
            int hit = Enumerable.Range(0, links.Length).Where(i => links[i]).OrderBy(i => (links[i].transform.position - at).sqrMagnitude).DefaultIfEmpty(2).First();
            var rage = bot.Fury;
            if (hit > 1 || rage.State != Rage.Charge) return;
            rage.Broken++;
            Rest(bot, Time.timeSinceLevelLoad, 1.2f, "his legs were hit");
        }

        private void Rest(Bot bot, float now, float stunned, string why)
        {
            var rage = bot.Fury;
            if (rage.State == Rage.Torpedo) BotVoice.Hush(bot);
            Land(bot);
            rage.State = Rage.Breathe;
            rage.StunnedUntil = now + stunned;
            rage.Until = now + stunned + (rage.Angry ? .8f : 2.5f);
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
            if (far < 7 || far > 60) return 0;
            for (float high = Mathf.Min(9, far * .5f); high >= 3; high -= 1.5f)
            {
                bool open = true;
                const int Parts = 14;
                for (int i = 0; i < Parts && open; i++)
                {
                    var a = Arc(from, to, high, i / (float)Parts) + Vector3.up * 1.1f;
                    var b = Arc(from, to, high, (i + 1) / (float)Parts) + Vector3.up * 1.1f;
                    foreach (var hit in Physics.SphereCastAll(a, i == 0 || i == Parts - 1 ? .15f : .4f, b - a, (b - a).magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                        if (!hit.rigidbody && !hit.collider.GetComponentInParent<Sosig>() && !hit.collider.GetComponentInParent<Player>()) { open = false; break; }
                }
                if (open && Inside(high)) return high;
            }
            return 0;

            // Rooms that nobody sees are switched off and have no walls. Only where there is a floor and a ceiling is it a room.
            bool Inside(float high)
            {
                for (int i = 2; i <= 12; i += 2)
                {
                    var at = Arc(from, to, high, i / 14f) + Vector3.up * 1.1f;
                    if (!Physics.Raycast(at, Vector3.up, 60, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || !Physics.Raycast(at, Vector3.down, 90, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
                }
                return true;
            }
        }

        private static Vector3 Arc(Vector3 from, Vector3 to, float high, float share) => Vector3.Lerp(from, to, share) + Vector3.up * (4 * high * share * (1 - share));

        // Every picture of a dive. The game's own legs know only the floor, so he is carried.
        private static void Soar(Bot bot, float now)
        {
            var rage = bot.Fury;
            if (!rage.Dives) return;
            if (rage.Prey is { } prey && Floor(prey.Eye + Vector3.down * 1.5f, 2.5f) is { } below) rage.To = Vector3.MoveTowards(rage.To, below, Time.deltaTime * 12);
            float share = Mathf.Clamp01((now - rage.DivesAt) / rage.Lasts);
            var at = Arc(rage.From, rage.To, rage.High, share);
            var way = Arc(rage.From, rage.To, rage.High, Mathf.Min(1, share + .03f)) - Arc(rage.From, rage.To, rage.High, Mathf.Min(.97f, share));
            // Upright is zero, flat is 90 and straight down is 180.
            rage.Pitch = Mathf.Clamp(Vector3.Angle(way, Vector3.up), 25, 165);
            bot.Body.transform.position = at;
            if (now > rage.DivesAt + rage.Lasts + .1f) Land(bot);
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
            if (legs.enabled) legs.Warp(to); else bot.Body.transform.position = to;
        }

        // Half of the time, and not again right away.
        private void Wish(Bot bot, float now, string why)
        {
            var rage = bot.Fury;
            if (rage.State == Rage.Torpedo || now < rage.FlewAt + 15) return;
            bool will = random.NextDouble() < .5;
            Debug.Log($"[Bots] {why}. The Berserker {(will ? "wants to launch himself" : "stays on his feet")}.");
            if (will) rage.WishUntil = now + 10;
        }

        // Every picture: whatever dazes him or knocks him out, it is over after two seconds.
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
                if (rage.State is Rage.Charge or Rage.Torpedo) Rest(bot, now, Daze, "he is dazed");
                else rage.StunnedUntil = Mathf.Max(rage.StunnedUntil, now + Daze);
            }
            else if (now >= rage.DazedAt + Daze) { trauma(body) = 0; return; }
            // He staggers about on the spot.
            rage.Rush = 1.5f;
        }

        // Every picture of a charge: whoever he was after stepped aside, and a wall is in his way.
        private void Crash(Bot bot, float now, Vector3 chest)
        {
            var rage = bot.Fury;
            var legs = bot.Body.brain.Locomotor.nav;
            var ran = rage.Run;
            rage.Run = rage.State == Rage.Charge && legs && legs.enabled ? Vector3.ProjectOnPlane(legs.velocity, Vector3.up) : Vector3.zero;
            if (rage.Run.magnitude > 7) rage.RanAt = now;
            if (rage.State != Rage.Charge || ran.magnitude < 6 || rage.Closest > 4 || now < rage.HitAt + 1 || !(rage.Prey is { } prey)) return;
            if (Vector3.Angle(ran, Vector3.ProjectOnPlane(prey.Eye - chest, Vector3.up)) < 45) return;
            if (!Physics.Raycast(chest, ran, out var wall, 1.1f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || Vector3.Dot(wall.normal, ran.normalized) > -.7f ||
                wall.rigidbody || wall.collider.GetComponentInParent<Player>() || wall.collider.GetComponentInParent<Sosig>()) return;
            HitWall(bot, now);
        }

        private void HitWall(Bot bot, float now)
        {
            Rest(bot, now, Daze, "he ran into a wall");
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
            if (bot.Body.body.Concussed) { mind.Goal = here; mind.Look = null; return; }
            var head = bot.Body.body.HeadLink.transform.position;
            var preys = Preys?.Invoke().ToList();
            var boss = up.FirstOrDefault(m => m.Number == Boss);
            if (preys == null || preys.Count == 0)
            {
                rage.Prey = null;
                if (rage.State == Rage.Torpedo) BotVoice.Hush(bot);
                Land(bot);
                rage.State = Rage.Wait;
                rage.Rush = 0;
                mind.Look = null;
                mind.Walk = true;
                if (boss != null && Floor(boss.Body.transform.position, 2) is { } beside) mind.Goal = beside;
                return;
            }
            var prey = preys.OrderBy(p => (rage.State == Rage.Torpedo && p.Id == rage.Mark ? 0 : 1e6f) + (p.Eye - head).sqrMagnitude).First();
            float away = (prey.Eye - head).magnitude;
            bool open = away < 40 && Sees(prey.Eye, head);
            rage.Prey = prey;
            var feet = Floor(prey.Eye + Vector3.down * 1.5f, 2.5f);
            if (rage.State != Rage.Torpedo && now < rage.WishUntil && now >= rage.StunnedUntil && bot.Body.body.FullyInControl && away > 5 && feet is { } target && (Reachable(here, target) || Climb(here, target) > 0)) Launch();
            switch (rage.State)
            {
                case Rage.Torpedo:
                    mind.Walk = false;
                    mind.Look = now < rage.LaunchAt ? prey.Eye : (Vector3?)null;
                    // Right at them, wherever they run.
                    mind.Goal = now < rage.LaunchAt || !(feet is { } mark) ? here : mark;
                    rage.Rush = now < rage.LaunchAt ? .1f : FlySpeed;
                    if (now >= rage.LaunchAt && !rage.Dives && !(bot.Body.body.occludable && bot.Body.body.occludable.SuperOccluded) && feet is { } below && !bot.Body.brain.Locomotor.IsOnNavMeshLink && bot.Body.body.FullyInControl && Climb(here, below) is var high && high > 0)
                    {
                        rage.Dives = true;
                        rage.Dove++;
                        rage.From = here;
                        rage.To = below;
                        rage.High = high;
                        rage.DivesAt = now;
                        rage.Lasts = Mathf.Max(.9f, (below - here).magnitude * 1.2f / FlySpeed);
                        bot.Body.brain.Locomotor.nav.updatePosition = false;
                        Debug.Log($"[Bots] The Berserker climbs {high:F1} m and dives at somebody {away:F0} m away.");
                    }
                    if (rage.Dives || now < rage.LaunchAt + .5f || bot.Body.brain.Locomotor.Velocity.magnitude > 1) rage.MovedAt = now;
                    if (now > rage.Until || now > rage.MovedAt + 4) Rest(bot, now, 1, "nobody was in his way");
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
                    if (open && away < 30 || bot.Body.brain.memory.TimeSinceHit < 1 || boss != null && Hunting == Hunt.Strike && away < 60 || rage.Angry && away < 60) Charge();
                    break;
                case Rage.Charge:
                    rage.Rush = Charging;
                    mind.Walk = false;
                    mind.Look = null;
                    if (feet is { } to)
                    {
                        // Right up to them, not into them.
                        var way = Vector3.ProjectOnPlane(here - to, Vector3.up);
                        mind.Goal = way.magnitude > .8f ? to + way.normalized * .6f : here;
                    }
                    if (rage.Struck) { rage.Struck = false; rage.Closest = 99; rage.Until = Mathf.Max(rage.Until, now + 1.5f); }
                    rage.Closest = Mathf.Min(rage.Closest, away);
                    // Somebody stepped aside, and he runs on into whatever is there.
                    if (rage.Closest < 2.6f && away > 4.5f && now > rage.HitAt + 2)
                    {
                        bool wall = Physics.Raycast(head, bot.Body.transform.forward, 1.8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                        if (wall) HitWall(bot, now); else Rest(bot, now, .8f, "he missed");
                    }
                    else if (now > rage.Until) { if (open || away < 30) Rest(bot, now, 0, "he ran long enough"); else { rage.State = Rage.Wait; } }
                    break;
                case Rage.Breathe:
                    rage.Rush = Tired;
                    mind.Walk = false;
                    mind.Goal = now < rage.StunnedUntil ? here : feet ?? mind.Goal;
                    mind.Look = prey.Eye;
                    if (now > rage.Until) { if (away < 60) Charge(); else rage.State = Rage.Wait; }
                    break;
            }

            void Launch()
            {
                rage.State = Rage.Torpedo;
                rage.WishUntil = -99;
                rage.Mark = prey.Id;
                rage.LaunchAt = rage.MovedAt = now + 1;
                rage.Until = now + 26;
                rage.FlewAt = now;
                rage.Flights++;
                rage.Struck = false;
                mind.Goal = here;
                rage.Screams = false;
                BotVoice.Hush(bot);
                if (BotVoice.Say(bot, "torpedo-charge") == null) bot.Body.brain.Speak(SosigVoice.Line.CombatAffirm);
                Debug.Log($"[Bots] The Berserker launches himself at somebody {away:F0} m away.");
            }

            void Charge()
            {
                rage.State = Rage.Charge;
                rage.Since = now;
                rage.Until = now + (rage.Angry ? 6.5f : 4) + Mathf.Max(0, away - 25) / Charging;
                rage.Closest = 99;
                rage.Struck = rage.Rammed = false;
                rage.RanAt = -99;
                rage.Rush = Charging;
                rage.Charges++;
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

        // Every picture. The game sets the speed anew each time, right before this (Hush).
        internal static void Hurry(Bot bot, SosigLocomotor legs)
        {
            var rage = bot?.Fury;
            if (rage == null || rage.Rush <= 0 || !legs.nav) return;
            // A leg that is gone slows him too.
            float fit = Singleton<AIManager>.I.StatEffects.movementSpeed.Get(bot.Body);
            rage.Usual = Mathf.Max(rage.Usual, fit);
            legs.nav.speed = rage.Rush * Mathf.Clamp01(fit / Mathf.Max(.01f, rage.Usual));
            bool flies = rage.State == Rage.Torpedo;
            legs.nav.acceleration = flies ? 200 : 28;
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
            Dizzy(bot, now);
            Soar(bot, now);
            if (rage.State == Rage.Torpedo && now >= rage.LaunchAt && !rage.Screams)
            {
                rage.Screams = true;
                BotVoice.Hush(bot);
                BotVoice.Say(bot, "torpedo");
            }
            float left = Mathf.Ceil(body.Mustard / 180 * 3) / 3;
            if (left < rage.Lost - .1f && left > 0) { rage.Lost = left; Wish(bot, now, $"He has {body.Mustard / 180:P0} of his health left"); }
            Crash(bot, now, body.links[2] ? body.links[2].transform.position : bot.Body.transform.position + Vector3.up);
            if (!body.FullyInControl || body.Concussed || now < rage.StunnedUntil || rage.State == Rage.Wait || rage.State == Rage.Torpedo && now < rage.LaunchAt) { Swing(bot, now); return; }
            var chest = body.links[2].transform.position;
            bool Near(Prey p, float reach) { var way = p.Eye - chest; return Mathf.Abs(way.y) < 1.3f && Vector3.ProjectOnPlane(way, Vector3.up).magnitude < reach; }
            // He covers two meters between two of his thoughts, so how close he came is measured here.
            if (rage.State == Rage.Charge && rage.Prey is { } aim && Preys != null)
                foreach (var prey in Preys()) if (prey.Id == aim.Id) rage.Closest = Mathf.Min(rage.Closest, (prey.Eye - body.HeadLink.transform.position).magnitude);
            if (now >= rage.PunchAt + Blow && Preys != null)
            {
                foreach (var prey in Preys())
                {
                    if (!Near(prey, Reach) || rage.State != Rage.Torpedo && Vector3.Angle(Vector3.ProjectOnPlane(prey.Eye - chest, Vector3.up), Vector3.ProjectOnPlane(bot.Body.transform.forward, Vector3.up)) > 75 || !Sees(prey.Eye, chest)) continue;
                    rage.PunchAt = now;
                    rage.Prey = prey;
                    rage.Punches++;
                    rage.HitAt = now;
                    rage.Struck = true;
                    rage.Landed++;
                    BotVoice.Say(bot, "fight");
                    var way = Vector3.ProjectOnPlane(prey.Eye - chest, Vector3.up).normalized;
                    bool flew = rage.State == Rage.Torpedo;
                    bool ram = rage.State == Rage.Charge && !rage.Rammed && now < rage.RanAt + .4f;
                    rage.Rammed = true;
                    if (ram) Debug.Log("[Bots] The Berserker hits with the whole charge behind it.");
                    Beat?.Invoke(prey.Id, bot.Body, prey.Eye + Vector3.down * .4f - way * .15f, way * (flew ? FlyThrows : ram ? RamThrows : FistThrows) + Vector3.up * (flew || ram ? 3 : 2.2f), flew ? FlyDamage : ram ? RamDamage : FistDamage);
                    // Whoever survives it has a moment to hit back.
                    if (flew) { rage.Hits++; rage.State = Rage.Breathe; BotVoice.Hush(bot, prey.Eye + Vector3.down * .4f); Rest(bot, now, 1.5f, "he hit like a torpedo"); }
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
            bool runs = rage.State == Rage.Charge;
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
                if (rage.State == Rage.Torpedo && now >= rage.LaunchAt) { at = new Vector3(.13f * mirror, .85f, .12f); fingers = new Vector3(0, 1, .05f); swings = false; }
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

        // ---- Sniper

        private void Snipe(Bot bot, float now)
        {
            var mind = bot.Mind;
            var scope = bot.Scope;
            mind.Hold = true;
            mind.Spray = mind.Cover = null;
            var here = bot.Body.transform.position;
            var head = bot.Body.body.HeadLink.transform.position;
            var preys = Preys?.Invoke().ToList();
            if (preys == null || preys.Count == 0 || !bot.Held || !bot.Held.Gun) { Lower(bot); return; }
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
            mind.Walk = (near.Eye - head).magnitude < 30;
            if (now >= scope.MoveAt || (here - mind.Goal).sqrMagnitude < 2 && now >= scope.MoveAt - 3) Perch(near);

            // Far away, but with a clear view.
            void Perch(Prey prey)
            {
                scope.MoveAt = now + 5;
                Vector3? best = null;
                float most = float.MinValue;
                for (int i = 0; i < 24; i++)
                {
                    var middle = i < 5 ? here : prey.Eye;
                    var turn = Quaternion.Euler(0, random.Next(360), 0) * Vector3.forward * (i < 5 ? 4 + 14 * (float)random.NextDouble() : 20 + 50 * (float)random.NextDouble());
                    if (!NavMesh.SamplePosition(middle + turn, out var spot, 4, NavMesh.AllAreas)) continue;
                    float far = (spot.position - prey.Eye).magnitude;
                    if (far < 18) continue;
                    // Without a view he stays about as near as he dares, or he would never find one.
                    float worth = (Sees(prey.Eye + Vector3.down * .2f, spot.position + Vector3.up * 1.35f) ? 60 + Mathf.Min(far, 60) : 30 - Mathf.Abs(far - 28)) - (spot.position - here).magnitude * .3f;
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
                if (!bot.Alive || !bot.Body.isActiveAndEnabled) { if (bot.Fury?.State == Rage.Torpedo) { Land(bot); bot.Fury.State = Rage.Wait; } if (bot.Scope != null && bot.Scope.Laser) { bot.Scope.Laser = false; if (bot.Figure != null) BotGear.Beam(bot.Figure, false); } continue; }
                if (bot.Fury != null) Punch(bot, now); else if (bot.Scope != null) Aim(bot, now);
            }
        }

        // One of the three is dead. The Stalker disappears for a while, the Berserker loses his temper.
        private void Alone(Bot fallen)
        {
            foreach (var bot in Members.Where(m => m != fallen && m.Alive))
                if (bot.Fury != null) { bot.Fury.Angry = true; if (bot.Fury.State == Rage.Wait) bot.Fury.Until = 0; Wish(bot, Time.timeSinceLevelLoad, "A friend is dead"); }
                else if (bot.Number == Boss && Hunting != Hunt.Flee) { Hunting = Hunt.Flee; huntAt = Time.timeSinceLevelLoad; moveAt = seenFor = 0; bot.Mind.Spray = bot.Mind.Cover = null; }
        }
    }
}
