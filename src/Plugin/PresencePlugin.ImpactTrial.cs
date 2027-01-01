using System.Collections;
using System.Linq;
using Footlong;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    // Two friends and the Berserker: both are killed by his fist and fly, both PCs show the bodies in the same place, each
    // is woken by the other, he comes back out of the abyss for both, and nobody takes a gun out of a guest's hands.
    public sealed partial class PresencePlugin
    {
        private bool impactStarted;
        private long impactAt;
        private static readonly string[] impactRoles = { "host", "guest" };

        private void UpdateImpactTrial(long now)
        {
            if (soundFault != null) throw new System.InvalidOperationException("Impact trial: " + soundFault);
            if (impactStarted) return;
            if (!session.CampaignSeed.HasValue)
            {
                if (guest || !session.PartyReady || !session.HasPage || session.Tracks.Count != 1) { impactAt = 0; return; }
                if (impactAt == 0) { impactAt = now + 14000; Config.SaveOnConfigSet = false; }
                if (now < impactAt) return;
                impactAt = now + 120000;
                RaidNeed(campaign.LaunchRaid(PoseSession.RaidSquads.Together, 5), "it did not start");
                return;
            }
            if (!session.Playing || session.Tracks.Count != 1) return;
            impactStarted = true;
            StartCoroutine(Guarded(Nested(ImpactRun())));
        }

        private static string Text(Vector3 at) => $"{Num(at.x)} {Num(at.y)} {Num(at.z)}";
        private static Vector3 Point(string text) { var n = Numbers(text); return new Vector3(n[0], n[1], n[2]); }

        private IEnumerator ImpactRun()
        {
            AvatarSource.PrepareDesktopHands(player);
            Tell("here", session.LocalId.ToString());
            foreach (string role in impactRoles) yield return Await(role, "here", 200);
            yield return Rest(8);
            float tall = player.Head.position.y - player.transform.position.y;
            RaidNeed(Mathf.Abs(tall - 1.83f) < .08f, $"the headset is {tall:F2} m up");
            RaidPass($"entered the raid, headset {tall:F2} m up");
            if (raidTrial == "doors") yield return DoorRun();
            else if (guest) yield return ImpactGuest(Other("host")); else yield return ImpactHost(Other("guest"));
            Tell("end");
            foreach (string role in impactRoles) yield return Await(role, "end", 60);
            yield return Rest(guest ? 1 : 4);
            FinishAloneTrial();
        }

        // Count active investigations, excluding ordinary combat from sight.
        private void CheckResponders(RaidBots[] squads)
        {
            int responding = squads.Count(s => s.Called && s.Members.Any(m => m.Alive));
            RaidNeed(responding <= 2, $"{responding} boss squads responding simultaneously");
        }

        private IEnumerator ShotsBring()
        {
            yield return Rest(4);
            var at = player.transform.position;
            var squads = campaign.Raid.Bots.Where(b => b.Members.Any(m => m.Alive)).ToArray();
            float Far(RaidBots b) => (b.Members.First(m => m.Alive).Body.transform.position - at).magnitude;
            bool Busy(RaidBots b) => b.Members.Any(m => m.Alive && m.Body.brain.HasMainThreat);
            var able = squads.Where(s => Far(s) < 210 && s.TrialReach(at) && !Busy(s) && s.Members.Any(m => m.Alive && m.Body.isActiveAndEnabled)).ToArray();
            int peak = 0;
            for (int i = 0; i < 40; i++)
            {
                if (i % 8 == 0) Gunfire.Shots.Add((at, Time.timeSinceLevelLoad, 150));
                CheckResponders(squads);
                peak = Mathf.Max(peak, squads.Count(s => s.Called && !s.Summoned));
                local.Heal(local.Maximum);
                if (peak == 2 && i >= 10) break;
                yield return Rest(.5f);
            }
            Debug.Log($"[Trio] Shots: {string.Join(", ", squads.Select(s => $"{s.Squad} {Far(s):F0} m able={able.Contains(s)} comes={s.Called}"))}.");
            RaidNeed(peak == 2 && squads.Length > 2, $"only {peak} squads responded among {squads.Length} squads");
            RaidPass($"saw at most {peak} of {squads.Length} squads go to gunshots");
        }

        private IEnumerator AlarmBrings()
        {
            yield return Rest(6);
            var squads = campaign.Raid.Bots.Where(b => b.Members.Any(m => m.Alive)).ToArray();
            Vector3 At(RaidBots b) => b.Members.First(m => m.Alive).Body.transform.position;
            // Somewhere that all of them can walk to, far from each.
            var way = new NavMeshPath();
            var at = NavMesh.CalculateTriangulation().vertices.OrderBy(_ => Random.value).Take(400).OrderByDescending(v => squads.Min(s => (At(s) - v).magnitude) + 50 * squads.Count(s => NavMesh.CalculatePath(At(s), v, NavMesh.AllAreas, way) && way.status == NavMeshPathStatus.PathComplete)).First();
            // On foot, as the way winds. Less than zero: no way there.
            float Walk(RaidBots b)
            {
                if (!NavMesh.SamplePosition(At(b), out var foot, 2, NavMesh.AllAreas) || !NavMesh.CalculatePath(foot.position, at, NavMesh.AllAreas, way) || way.status != NavMeshPathStatus.PathComplete) return -1;
                float sum = 0;
                for (int c = 0; c + 1 < way.corners.Length; c++) sum += (way.corners[c + 1] - way.corners[c]).magnitude;
                return sum;
            }
            var before = squads.Select(Walk).ToArray();
            var legs = squads.Select(s => s.Walked).ToArray();
            int calls = RaidBots.AlarmCalls;
            Singleton<SecuritySystem>.I.Alert(at);
            var sent = squads.Where(s => s.Summoned).ToArray();
            RaidNeed(RaidBots.AlarmCalls == calls + 1 && sent.Length == 2 && squads.Length > 2, $"alarm sent {sent.Length} squads");
            CheckResponders(squads);
            // A second call from a forced door and a shot must share the same two places.
            RaidBots.Dispatch(squads.Reverse(), at);
            RaidNeed(sent.All(s => s.Summoned), "a repeated alarm replaced active responders");
            Gunfire.Shots.Add((player.transform.position, Time.timeSinceLevelLoad, 150));
            for (int i = 0; i < 25; i++) { CheckResponders(squads); local.Heal(local.Maximum); foreach (var one in targets.Values) one.Member.Heal(one.Member.Maximum); yield return Rest(1); }
            int nearer = 0, able = 0;
            for (int i = 0; i < squads.Length; i++)
            {
                if (!sent.Contains(squads[i]) || !squads[i].Members.Any(m => m.Alive)) continue;
                float now = Walk(squads[i]);
                if (before[i] >= 0) able++;
                if (before[i] >= 0 && now >= 0 && (now < before[i] - 12 || now < 5)) nearer++;
                string doing = string.Join(", ", squads[i].Members.Where(m => m.Alive).Select(m => $"{m.Name} awake={m.Body.isActiveAndEnabled} threat={m.Body.brain.HasMainThreat} goal={(m.Mind.Goal - at).magnitude:F0}"));
                Debug.Log($"[Trio] {squads[i].Squad}: {before[i]:F0} m from the alarm, {now:F0} m after 25 s on foot, walked {squads[i].Walked - legs[i]:F0} m, called={squads[i].Called}. {doing}");
            }
            RaidNeed(able > 0 && nearer >= 1, $"only {nearer} of {able} squads ran to the alarm");
            RaidPass($"saw {sent.Length} of {squads.Length} squads run to the alarm, {nearer} got closer, never more than two responding to shots and alarms combined");
            Singleton<SecuritySystem>.I.CancelAlert();
        }

        // The Stalker knows nobody he has not seen. Then he does for thirty seconds, and his friends only while he sees them.
        private IEnumerator WhoKnows(RaidBots crew, RaidBots.Bot brute, RaidBots.Bot sniper, ulong other)
        {
            var scout = crew.Members.First(m => m.Number == 1);
            foreach (var bots in campaign.Raid.Bots) if (bots != crew) foreach (var bot in bots.Members.ToArray()) if (bot.Alive) bot.Body.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
            void Put(RaidBots.Bot bot, Vector3 to, Vector3 look)
            {
                bot.Body.brain.Locomotor.nav.Warp(to);
                bot.Body.body.Teleport(bot.Body.body.CoreLink.transform.position, to + Vector3.up);
                bot.Body.transform.rotation = Quaternion.LookRotation(look);
            }
            bool Free(Vector3 a, Vector3 b) => !Physics.Raycast(a, b - a, (b - a).magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            // Friends in a far room, out of everybody's sight.
            var all = NavMesh.CalculateTriangulation().vertices;
            var eyes = new[] { player.Head.position, targets[other].HeadPosition };
            var hidden = all.OrderBy(_ => Random.value).Where(v => NavMesh.SamplePosition(v, out _, 1, NavMesh.AllAreas) && eyes.All(e => (e - v).magnitude > 40 && !Free(e, v + Vector3.up * 1.6f))).Take(2).ToArray();
            RaidNeed(hidden.Length == 2, "nowhere to hide them");
            crew.TrialForget();
            Put(scout, hidden[0], Vector3.forward); Put(brute, hidden[1], Vector3.forward); Put(sniper, hidden[1] + Vector3.right * .5f, Vector3.forward);
            yield return Rest(2);
            ulong me = session.LocalId;
            RaidNeed(!crew.Aware(scout, me) && !crew.Aware(brute, me) && !crew.Aware(sniper, me), "they know about somebody nobody saw");
            RaidPass("is unknown to the Stalker's crew until he sees somebody");
            Vector3? face = null;
            for (int i = 0; i < 200 && face == null; i++)
                if (NavMesh.SamplePosition(player.transform.position + Quaternion.Euler(0, i * 47, 0) * Vector3.forward * (6 + i % 9), out var spot, 1, NavMesh.AllAreas) && Free(spot.position + Vector3.up * 1.6f, Vector3.MoveTowards(player.Head.position, spot.position + Vector3.up * 1.6f, .7f))) face = spot.position;
            RaidNeed(face != null, "no place to be seen from");
            Put(brute, hidden[1], Vector3.forward); Put(sniper, hidden[1] + Vector3.right * .5f, Vector3.forward);
            Put(scout, face.Value, Vector3.ProjectOnPlane(player.Head.position - face.Value, Vector3.up));
            int tips = RaidBots.Tips;
            yield return Until(() => crew.Aware(scout, me), "the Stalker does not see the host", 5);
            yield return Until(() => crew.Aware(brute, me) && crew.Aware(sniper, me), "he does not tell his friends", 3);
            RaidNeed(RaidBots.Tips > tips, "nobody was told");
            Put(scout, hidden[0], Vector3.forward); Put(brute, hidden[1], Vector3.forward); Put(sniper, hidden[1] + Vector3.right * .5f, Vector3.forward);
            // In the game's own seconds. Two games on one PC may run slower than the clock.
            float away = Time.timeSinceLevelLoad;
            while (Time.timeSinceLevelLoad < away + 22)
            {
                // They would walk over by themselves.
                Put(scout, hidden[0], Vector3.forward); Put(brute, hidden[1], Vector3.forward); Put(sniper, hidden[1] + Vector3.right * .5f, Vector3.forward);
                local.Heal(local.Maximum);
                yield return Rest(1);
            }
            Debug.Log($"[Trio] {Time.timeSinceLevelLoad - away:F0} s out of sight: Stalker {crew.Aware(scout, me)}, Berserker {crew.Aware(brute, me)}, Sniper {crew.Aware(sniper, me)}.");
            RaidNeed(crew.Aware(scout, me), "the Stalker forgot the host");
            RaidNeed(!crew.Aware(brute, me) && !crew.Aware(sniper, me), "his friends still know where the host is");
            RaidPass("stays known to the Stalker, and his friends forget after twenty seconds without his eyes");
            while (Time.timeSinceLevelLoad < away + 32) { Put(scout, hidden[0], Vector3.forward); local.Heal(local.Maximum); yield return Rest(1); }
            RaidNeed(!crew.Aware(scout, me), "the Stalker still knows after thirty seconds");
            RaidPass("is lost to the Stalker after thirty seconds");
            Put(brute, hidden[1], Vector3.forward);
            Put(sniper, face.Value, Vector3.ProjectOnPlane(player.Head.position - face.Value, Vector3.up));
            yield return Until(() => crew.Aware(brute, me), "the Sniper does not tell the Berserker", 5);
            RaidNeed(!crew.Aware(scout, me), "the Sniper told the Stalker too");
            RaidPass("is given away to the Berserker by the Sniper");
        }

        private bool impactHides, impactQuiet;
        private RaidBots.Bot impactBrute;
        private IEnumerator Calm()
        {
            impactQuiet = true;
            while (impactQuiet && player)
            {
                ClearForTrial(clock.ElapsedMilliseconds);
                if (impactBrute != null && impactBrute.Body && impactHides) impactBrute.Body.gameObject.SetActive(false);
                yield return null;
            }
        }

        private IEnumerator ImpactHost(ulong other)
        {
            RaidBots squadHere = null;
            yield return Until(() => (squadHere = campaign.Raid?.Bots.FirstOrDefault(b => b.Members.Any(m => m.Fury != null))) != null, "no Berserker here", 90);
            var brute = impactBrute = squadHere.Members.First(m => m.Fury != null);
            var sniper = squadHere.Members.First(m => m.Scope != null);
            yield return ShotsBring();
            yield return AlarmBrings();
            yield return WhoKnows(squadHere, brute, sniper, other);
            foreach (var bots in campaign.Raid.Bots) foreach (var bot in bots.Members.ToArray()) if (bot.Alive && bot != brute && bot != sniper) bot.Body.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
            impactHides = true;
            StartCoroutine(Calm());
            // A long open floor.
            var all = NavMesh.CalculateTriangulation().vertices;
            Vector3 from = default, way = default;
            float best = 0;
            for (int i = 0; i < 6000 && best < 22; i++)
            {
                if (!NavMesh.SamplePosition(all[Random.Range(0, all.Length)], out var a, 1, NavMesh.AllAreas)) continue;
                var turn = Quaternion.Euler(0, Random.value * 360, 0) * Vector3.forward;
                NavMesh.Raycast(a.position, a.position + turn * 24, out var edge, NavMesh.AllAreas);
                float free = Physics.SphereCast(a.position + Vector3.up * 1.1f, .4f, turn, out var wall, 24, ~0, QueryTriggerInteraction.Ignore) ? wall.distance : 24;
                float far = Mathf.Min(edge.hit ? edge.distance : 24, free);
                if (far <= best || Mathf.Abs(edge.position.y - a.position.y) > .5f || !NavMesh.SamplePosition(a.position - turn * 2.5f, out _, .4f, NavMesh.AllAreas)) continue;
                best = far; from = a.position; way = turn;
            }
            Debug.Log($"[Trio] The lane is {best:F0} m long at {from}.");
            RaidNeed(best > 8, "no room to fly");
            Stand(from - way * 2.5f, way);
            Tell("spot", Text(from) + " " + Num(way.x) + " " + Num(way.z));
            yield return Await("guest", "stands");
            yield return Rest(1.5f);

            // The gun first.
            sniper.Body.brain.Locomotor.nav.Warp(from + way * 2);
            sniper.Body.body.Teleport(sniper.Body.body.CoreLink.transform.position, from + way * 2 + Vector3.up);
            yield return Rest(1);
            int regrabs = squadHere.Regrabs;
            sniper.Body.hands.DominantHand.Drop();
            yield return Until(() => sniper.Main.Dropped, "the Sniper keeps his gun", 10);
            var gun = sniper.Main.Dropped;
            Tell("gun", Text(gun.transform.position));
            yield return Await("guest", "holds", 30);
            yield return Until(() => sniper.Main.Dropped == null || squadHere.Regrabs > regrabs, "the Sniper still wants the gun", 5);
            yield return Rest(8);
            RaidNeed(squadHere.Regrabs == regrabs && !sniper.Held, "the Sniper took the gun out of the guest's hands");
            RaidPass("saw the Sniper leave the guest's gun alone");
            Tell("kept");
            yield return Await("guest", "still");
            sniper.Body.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });

            // The guest dies.
            yield return Rest(2);
            Stand(from - way * 2.5f, way);
            var target = targets[other];
            target.Member.Heal(target.Member.Maximum);
            local.Heal(local.Maximum);
            var began = target.HeadPosition;
            RaidBots.Beat(other, brute.Body, began + Vector3.down * .4f - way * .15f, way * 16 + Vector3.up * 4.4f, 2000);
            yield return Until(() => target.Member.Phase == Life.Down && fallen.ContainsKey(other), "the guest does not fall", 5);
            yield return Settles(other);
            var lies = At(fallen[other].Links[2]);
            float flew = Vector3.ProjectOnPlane(lies - began, Vector3.up).magnitude;
            Tell("guestlies", Text(lies));
            RaidNeed(flew > Mathf.Min(6, best * .6f), $"the guest flew only {flew:F1} m");
            RaidNeed(flew < 100, $"the guest flew {flew:F1} m");
            RaidNeed(NavMesh.SamplePosition(lies, out _, 3, NavMesh.AllAreas), $"the guest lies outside the rooms, at {lies}");
            RaidPass($"saw the guest fly {flew:F1} m");
            yield return Await("guest", "sees");
            for (int i = 0; i < 60 && target.Member.Phase == Life.Down; i++) { squad.Wake(other, session.LocalId, 20); yield return Rest(.3f); }
            RaidNeed(target.Member.Phase == Life.Standing, "the guest stays down");
            yield return Await("guest", "awake");
            RaidPass("woke the guest");

            // The host dies.
            target.Member.Heal(target.Member.Maximum);
            Stand(from, way);
            yield return Rest(1.5f);
            began = player.Head.position;
            RaidBots.Beat(session.LocalId, brute.Body, began + Vector3.down * .4f - way * .15f, way * 16 + Vector3.up * 4.4f, 2000);
            yield return Until(() => local.Phase == Life.Down && fallen.ContainsKey(session.LocalId), "the host does not fall", 5);
            yield return Settles(session.LocalId);
            lies = At(fallen[session.LocalId].Links[2]);
            flew = Vector3.ProjectOnPlane(lies - began, Vector3.up).magnitude;
            Tell("hostlies", Text(lies));
            RaidNeed(flew > Mathf.Min(6, best * .6f), $"the host flew only {flew:F1} m");
            yield return Until(() => local.Phase == Life.Standing, "the guest did not wake the host", 60);
            RaidPass($"flew {flew:F1} m and was woken by the guest");
            yield return Rest(1);

            // Out of the abyss, for both.
            local.Heal(local.Maximum);
            target.Member.Heal(target.Member.Maximum);
            Stand(from - way * 1.2f, way);
            Tell("slam");
            yield return Await("guest", "waits");
            impactHides = false;
            brute.Body.gameObject.SetActive(true);
            yield return Rest(.2f);
            brute.Body.brain.Locomotor.nav.Warp(from + way * 7);
            brute.Body.body.Teleport(brute.Body.body.CoreLink.transform.position, from + way * 7 + Vector3.up);
            brute.Fury.StunnedUntil = Time.timeSinceLevelLoad + 5;
            float old = brute.Fury.PoseAt;
            yield return Until(() => brute.Fury.PoseAt > old && brute.Fury.Safe is { } safe && (safe - from - way * 7).magnitude < 3, "he does not stand", 20);
            local.Heal(local.Maximum);
            target.Member.Heal(target.Member.Maximum);
            RaidNeed(enemies.IdOf(brute.Body) != 0, "nobody hears about him");
            Tell("brute", enemies.IdOf(brute.Body).ToString());
            yield return Rest(.5f);
            int slams = RaidBots.Slams, spins = RaidBots.SpinHits, thrownAway = RaidBots.SlamHits;
            float mine = local.Health, theirs = target.Member.Health;
            brute.Fury.Dropped = true;
            float whole = Apart(brute.Body), worst = 0;
            squadHere.TrialReturn(brute);
            float floor = 0;
            string when = "";
            yield return Until(() =>
            {
                float far = Apart(brute.Body);
                // On the floor he crumples like any body.
                if (RaidBots.Slams > slams) { floor = far; return true; }
                if (far > worst) { worst = far; when = $"{brute.Fury.State} at {brute.Body.body.CoreLink.transform.position}"; }
                return false;
            }, "he does not slam", 20);
            Debug.Log($"[Trio] In the air his parts are {worst:F2} m apart at most ({when}), {floor:F2} m as he hits the floor. Walls held {BodyWalls.Caught} bodies.");
            RaidNeed(worst < whole + .25f, $"he came apart in the air, {worst:F2} m, before {whole:F2}");
            RaidPass($"he stayed in one piece in the air, {worst:F2} m, before {whole:F2}");
            impactHides = true;
            yield return Rest(.5f);
            float lostHere = mine - local.Health, lostThere = theirs - target.Member.Health;
            RaidNeed(RaidBots.SpinHits + RaidBots.SlamHits - spins - thrownAway >= 1, "the slam met nobody");
            RaidNeed(lostHere < 26 && lostThere < 26, $"the slam took {lostHere:F0} and {lostThere:F0}");
            RaidPass($"was slammed: spun {RaidBots.SpinHits - spins}, thrown {RaidBots.SlamHits - thrownAway}, lost {lostHere:F0}, the guest {lostThere:F0}");
            Tell("slammed");
            yield return Await("guest", "end", 60);
            impactQuiet = false;
        }

        // A body can fly and slide for a while, and one that falls into a pit is put back at the edge.
        private IEnumerator Settles(ulong who)
        {
            yield return Rest(2);
            var was = Vector3.one * 9999;
            for (int i = 0, calm = 0; i < 40 && calm < 4; i++)
            {
                var now = fallen.TryGetValue(who, out var body) ? At(body.Links[2]) : was;
                calm = (now - was).magnitude < .05f ? calm + 1 : 0;
                was = now;
                yield return Rest(.5f);
            }
        }

        // The widest gap between two parts of him, or between him and what he wears.
        private static float Apart(Sosig who)
        {
            var links = who.body.links;
            float far = 0;
            for (int i = 1; i < links.Length; i++) far = Mathf.Max(far, (links[i].transform.position - links[i - 1].transform.position).magnitude);
            foreach (var worn in who.body.wearing)
                foreach (var fixedOn in worn && worn.hardAttaches != null ? worn.hardAttaches : new SosigWearable.HardAttach[0])
                    if (fixedOn.attachObject && fixedOn.attachObject.activeInHierarchy) far = Mathf.Max(far, links.Min(l => (l.transform.position - fixedOn.attachObject.transform.position).magnitude));
            return far;
        }

        private IEnumerator ImpactGuest(ulong host)
        {
            yield return Await("host", "spot", 150);
            var n = Numbers(Said("host", "spot"));
            var from = new Vector3(n[0], n[1], n[2]);
            var way = new Vector3(n[3], 0, n[4]);
            Stand(from, way);
            yield return Rest(1);
            Tell("stands");

            yield return Await("host", "gun", 60);
            var at = Point(Said("host", "gun"));
            yield return Rest(1.5f);
            Stand(at - way * .6f, way);
            yield return Rest(.5f);
            int sent = handovers.Sent;
            yield return Until(() => handovers.Sent > sent || FarGrab.TrialPull(player, "M24A2", at), "the Sniper's gun is not here", 10);
            yield return Until(() => handovers.Sent > sent, "the Sniper's gun never came", 10);
            var gun = handovers.LastItem;
            player.RightInteractionHand.doNotDrop.Set(60);
            yield return Rest(1);
            RaidNeed(gun && gun.Root.IsBeingHeld, "the gun was not picked up");
            Tell("holds");
            yield return Await("host", "kept", 60);
            RaidNeed(gun && gun.Root.IsBeingHeld, "the gun is gone");
            RaidPass("keeps the Sniper's gun");
            LetGoRight();
            Stand(from, way);
            Tell("still");

            yield return Until(() => session.LocalHealth?.Phase == Life.Down && BodyFor(session.LocalId) != null, "did not go down", 60);
            yield return Await("host", "guestlies", 60);
            yield return Rest(1);
            float off = (At(BodyFor(session.LocalId)[2]) - Point(Said("host", "guestlies"))).magnitude;
            RaidNeed(off < .4f, $"the own body is {off:F2} m off");
            RaidPass($"sees the own body where the host has it, {off:F2} m off");
            Tell("sees");
            yield return Until(() => appliedPhase == Life.Standing, "was not woken", 60);
            yield return Rest(.7f);
            float up = Vector3.ProjectOnPlane(player.Head.position - Point(Said("host", "guestlies")), Vector3.up).magnitude;
            RaidPass($"stands up {up:F1} m from where the body lay");
            Stand(from - way * 2.5f, way);
            Tell("awake");

            yield return Until(() => session.HealthStates.TryGetValue(host, out var state) && state.Phase == Life.Down && BodyFor(host) != null, "does not see the host down", 60);
            yield return Await("host", "hostlies", 60);
            yield return Rest(1);
            off = (At(BodyFor(host)[2]) - Point(Said("host", "hostlies"))).magnitude;
            RaidNeed(off < .4f, $"the host's body is {off:F2} m off");
            RaidPass($"sees the host's body in the same place, {off:F2} m off");
            for (int i = 0; i < 50 && session.HealthStates[host].Phase == Life.Down; i++)
            {
                if (BodyFor(host) is { } body) { Stand(At(body[3]) - way * .8f + Vector3.down * .1f, way); yield return Rest(.2f); if (BodyFor(host) != null) Punch(host, KnockKind.Wake, 20); }
                yield return Rest(.5f);
            }
            RaidNeed(session.HealthStates[host].Phase == Life.Standing, "could not wake the host");
            RaidPass("woke the host where he landed");

            yield return Await("host", "slam", 60);
            Stand(from + way * 3, way);
            yield return Rest(1);
            int thrownBefore = Thrown, booms = SlamBoom.Booms;
            float high = 0, gap = 0;
            Tell("waits");
            yield return Await("host", "brute", 40);
            ulong id = ulong.Parse(Said("host", "brute"));
            for (float until = Time.realtimeSinceStartup + 40; !Told("host", "slammed");)
            {
                RaidNeed(Time.realtimeSinceStartup < until, "the slam never came");
                if (enemies.LimbOf(id, 1) is { } limb && limb) {
                    high = Mathf.Max(high, limb.position.y - from.y);
                    for (int i = 1; i < 4; i++) if (enemies.LimbOf(id, i) is { } a && a && enemies.LimbOf(id, i - 1) is { } b && b) gap = Mathf.Max(gap, (a.position - b.position).magnitude);
                }
                yield return null;
            }
            yield return Rest(.5f);
            RaidNeed(high > 1.7f, $"saw him only {high:F1} m up");
            RaidNeed(Thrown > thrownBefore, "was not thrown");
            RaidNeed(SlamBoom.Booms == booms + 1 && SlamBoom.Shown != "", $"saw {SlamBoom.Booms - booms} explosions {SlamBoom.Shown}");
            RaidPass($"saw and heard the slam explode, {SlamBoom.Shown}");
            RaidNeed(gap < .8f, $"saw him come apart, {gap:F2} m");
            RaidPass($"saw him come out of the abyss in one piece ({gap:F2} m), {high:F1} m up, and was thrown");
        }
    }
}
