using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Two players go to Nuketown with its own machine. What one breaks is broken for the other, the enemies are the
        // host's, and matches of GameModes count for both.
        private void UpdateModeTrial()
        {
            if (trioStarted || !session.PartyReady && !guest || !session.HasPage || session.Tracks.Count != 1) return;
            trioStarted = homeLeft = true;
            StartCoroutine(Guarded(Nested(ModeRun())));
            StartCoroutine(HomeFault());
        }

        private static int LivingHere() => FindObjectsByType<Sosig>(FindObjectsSortMode.None).Count(s => s && !s.Dead && s.gameObject.activeInHierarchy);
        private static object ModeMode => AccessTools.Property(SharedMatch.TrialMatch.GetType(), "Mode").GetValue(SharedMatch.TrialMatch);
        private static T Mode0<T>(object of, string name) => (T)AccessTools.Property(of.GetType(), name).GetValue(of);
        private static int ModeStep => Mode0<int>(ModeMode, "Step");
        private FirearmBase ModeGun => player.RightInteractionHand.HoldingInteractable ? player.RightInteractionHand.HoldingInteractable.GetComponentInParent<FirearmBase>() : null;
        private static void ModeStart(string mode)
        {
            var plugin = SharedMatch.TrialPlugin;
            ((BepInEx.BaseUnityPlugin)plugin).Config.SaveOnConfigSet = false;
            AccessTools.Method(plugin.GetType(), "ChooseMode").Invoke(plugin, new object[] { mode });
            AccessTools.Method(plugin.GetType(), "StartMatch").Invoke(plugin, null);
        }

        // F45-Redux's range instead, without a match.
        private static readonly bool F45Trial = System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RETICLES") == "f45";

        private IEnumerator ModeRun()
        {
            string other = guest ? "host" : "guest";
            yield return Rest(12);
            Tell("here");
            yield return Await(other, "here");
            if (!guest) Debug.Log("[Trio] range " + campaign.PullRangeTrial(F45Trial ? "Friendly45_day" : "Nuketown"));
            yield return Until(() => session?.Sandbox == true && session.Playing && player && player.Head, "the range never came", 200);
            yield return Rest(8);
            if (F45Trial) yield return Until(() => MapMods.Things > 0, "the range is not put together", 60);
            ulong them = session.Tracks.Keys.Single();
            RaidNeed(MapMods.Things > 20, $"knows {MapMods.Things} things that break");
            Tell("at range", MapMods.Things.ToString());
            yield return Await(other, "at range", 120);
            RaidNeed(Said(other, "at range") == MapMods.Things.ToString(), $"the other one has {Said(other, "at range")} things, not {MapMods.Things}");

            if (F45Trial) { yield return BreakPots(other); yield break; }

            // A little damage from each breaks it for both.
            uint[] keys = MapMods.TrialThings.Select(t => t.Key).OrderBy(k => k).ToArray();
            uint half = keys[5], whole = keys[guest ? 10 : 15], shown = keys[guest ? 15 : 10];
            float strength = (float)AccessTools.Field(MapMods.TrialThings.First(t => t.Key == half).Value.GetType(), "Health").GetValue(MapMods.TrialThings.First(t => t.Key == half).Value);
            MapMods.TrialHurt(half, strength * .6f);
            MapMods.TrialHurt(whole, 100000);
            yield return Until(() => MapMods.TrialBroken(shown), "what the other one broke is whole here", 10);
            yield return Until(() => MapMods.TrialBroken(half), "the damage of both does not add up", 10);
            RaidPass($"sees what the other one broke, and both together broke a thing with {strength} health");

            if (guest)
            {
                RaidNeed(LivingHere() == 0, $"has {LivingHere()} enemies of its own");
                ModeStart("gungame");
                RaidNeed(SharedMatch.TrialMatch == null, "started a match alone");
            }
            yield return Until(() => SharedMatch.Running, "no match runs", 25);
            RaidNeed(Mode0<string>(ModeMode, "Id") == "gungame" && Mode0<string>(SharedMatch.TrialPlugin, "ChosenMode") == (guest ? "gungame" : "map"), "plays another mode, or the own choice is gone");
            RaidPass("plays the match that the guest asked for");
            yield return Until(() => ModeGun, "holds no gun", 10);
            yield return Until(() => (guest ? enemies.Count : LivingHere()) > 1, "no enemies came", 40);
            if (guest) RaidNeed(LivingHere() == 0, $"has {LivingHere()} enemies of its own in the match");
            Tell("armed");
            yield return Await(other, "armed", 60);
            if (guest) yield return ModeGuest(them); else yield return ModeHost(them);

            Tell("left");
            yield return Await(other, "left", 60);
            if (guest) session.PullExit(clock.ElapsedMilliseconds, true);
            yield return Until(() => InHub && player && session.Tracks.Count == 1, "is not in the Hub again", 200);
            RaidNeed(!SharedMatch.Running && MapMods.Things == 0, "the match or the map is still there");
            RaidPass("is back in the Hub after the matches");
            yield return Rest(3);
            Tell("done");
            yield return Await(other, "done", 60);
            StartCoroutine(QuitAfterCleanup());
        }

        private IEnumerator BreakPots(string other)
        {
            var all = MapMods.TrialThings.OrderBy(t => t.Key).ToArray();
            Debug.Log("[Trio] breaks: " + string.Join(", ", all.GroupBy(t => t.Value.GetType().Name).Select(g => g.Count() + " " + g.Key)));
            foreach (string kind in new[] { "F45Shatter", "F45SodaCan" })
            {
                uint[] keys = all.Where(t => t.Value && t.Value.GetType().Name == kind && t.Value.gameObject.activeInHierarchy).Select(t => t.Key).ToArray();
                RaidNeed(keys.Length >= 4, $"only {keys.Length} of {kind}");
                Tell(kind, keys.Length.ToString());
                yield return Await(other, kind, 60);
                MapMods.TrialHurt(keys[guest ? 0 : keys.Length - 1], 1);
                uint theirs = keys[guest ? keys.Length - 1 : 0];
                yield return Until(() => MapMods.TrialBroken(theirs), "what the other one broke is whole here: " + kind, 10);
                Tell(kind + " seen");
                yield return Await(other, kind + " seen", 30);
            }
            RaidPass("sees what the other one broke on the Friendly 45 Range");
            // The guns on the tables are the host's, and the guest sees every one of them.
            yield return Rest(4);
            var lying = shared.States().Where(s => s.Owner == 0).ToArray();
            Tell("tables", lying.Length.ToString());
            yield return Await(other, "tables", 30);
            RaidNeed(lying.Length >= 15 && Said(other, "tables") == lying.Length.ToString(), $"{lying.Length} things lie here, {Said(other, "tables")} at the other one");
            RaidPass($"sees the same {lying.Length} things on the tables, {(guest ? shared.TrialDrawn : lying.Length)} of them drawn");
            Debug.Log($"[Trio] things here: {FindObjectsByType<Interactable>(FindObjectsSortMode.None).Length} items");
            Tell("left");
            yield return Await(other, "left", 60);
            if (guest) session.PullExit(clock.ElapsedMilliseconds, true);
            yield return Until(() => InHub && player && session.Tracks.Count == 1, "is not in the Hub again", 200);
            RaidPass("is back in the Hub after the range");
            yield return Rest(3);
            Tell("done");
            yield return Await(other, "done", 60);
            StartCoroutine(QuitAfterCleanup());
        }

        private IEnumerator ModeHost(ulong them)
        {
            var target = targets[them];
            var kind = FindObjectsByType<Sosig>(FindObjectsSortMode.None).Select(s => s.profile).FirstOrDefault(p => p);
            RaidNeed(kind, "no kind of enemy to stand for a target");
            RaidNeed(target.ArmedWrites > 0, "sees no gun in the guest's hand");
            // Both arrive on the same spot. The host steps out of the line of fire.
            var aside = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(ModeWay(them), Vector3.up).normalized);
            foreach (float side in new[] { 2f, -2f, 1.5f, -1.5f })
                if (UnityEngine.AI.NavMesh.SamplePosition(target.HeadPosition + aside * side, out var place, 1, UnityEngine.AI.NavMesh.AllAreas) && Vector3.Distance(place.position, target.HeadPosition) > 1.2f)
                {
                    Stand(place.position, ModeWay(them));
                    break;
                }
            yield return Rest(1);
            Debug.Log($"[Trio] the host stands {Vector3.Distance(player.Head.position, target.HeadPosition):F1} m beside the guest");
            // Nothing else shoots at the two during the trial.
            for (int i = 0; i < 3; i++)
            {
                target.Member.Heal(1000); local.Heal(1000);
                var way = Vector3.ProjectOnPlane(ModeWay(them), Vector3.up).normalized;
                // Without a headset the head lies on the floor.
                var spot = target.HeadPosition + way * 2.2f;
                if (UnityEngine.AI.NavMesh.SamplePosition(spot, out var floor, 1.5f, UnityEngine.AI.NavMesh.AllAreas)) spot = floor.position;
                Debug.Log($"[Trio] foe {i} at {spot}, the guest's head at {target.HeadPosition}");
                var foe = Singleton<AIManager>.I.SpawnSosig(kind, spot, Quaternion.LookRotation(-way), AIManager.Team.Hostile, true, 77 + i);
                foe.brain.enabled = false;
                // Armor stops a pistol. This is about who gets the kill. Taken off in the frame it was put on, the game
                // leaves the parts it was on without collision.
                string Solid() => string.Join(" ", foe.body.links.Select(l => l.collider.attachedRigidbody ? $"{l.collider.attachedRigidbody.name}={l.collider.attachedRigidbody.detectCollisions}" : "none"));
                string first = Solid();
                yield return Rest(1);
                string dressed = Solid();
                foreach (var worn in foe.body.wearing.ToArray()) if (worn) { foe.body.RemoveWearable(worn); yield return Rest(.2f); }
                yield return Rest(.5f);
                Debug.Log($"[Trio] collision at first: {first}; dressed: {dressed}; bare: {Solid()}");
                yield return Rest(.3f);
                Debug.Log("[Trio] parts: " + string.Join("; ", foe.body.links.Select(l => !l ? "gone" : $"{l.name} at {l.transform.position} {(l.gameObject.activeInHierarchy ? "" : "off ")}solid {string.Join("+", l.GetComponentsInChildren<Collider>().Where(c => c.enabled && !c.isTrigger).Select(c => $"{c.name}/{c.gameObject.layer} {c.bounds.min.y:F2}-{c.bounds.max.y:F2} at {c.bounds.center.x:F2},{c.bounds.center.z:F2}"))}")));
                // The second one is only hit on the guest's screen.
                GuestFire.TrialMiss = i == 1;
                Tell("foe " + i);
                float until = Time.realtimeSinceStartup + 40;
                while (!foe.Dead) { target.Member.Heal(1000); local.Heal(1000); RaidNeed(Time.realtimeSinceStartup < until, $"the guest does not hit, {GuestFire.TrialShots} shots flew, the target is at {foe.body.links[1].transform.position}, {foe.body.BodyState}, mustard {foe.body.Mustard}, parts {string.Join("; ", foe.body.links.Select(l => !l ? "gone" : $"{l.transform.position} {l.gameObject.activeInHierarchy} {l.GetComponentsInChildren<Collider>().Count(c => c.enabled)}"))}"); yield return null; }
                yield return Rest(1);
                RaidNeed(SharedMatch.ScoreOf(them).Kills >= i + 1, $"counts {SharedMatch.ScoreOf(them).Kills} kills of the guest");
                Destroy(foe.gameObject);
                Tell("dead " + i);
            }
            Debug.Log($"[Trio] claims {GuestFire.Claims}, met {GuestFire.Met}, made up {GuestFire.MadeUp}, refused {GuestFire.Refused}");
            RaidNeed(GuestFire.Met > 0, "no hit of the guest was claimed");
            RaidNeed(GuestFire.MadeUp > 0, "nothing was made up for");
            RaidPass("lets a hit on the guest's screen count when its own bullet misses");
            RaidPass("counts what the guest shot: " + SharedMatch.TrialState);
            yield return Await("guest", "next gun", 30);
            target.Member.Damage(target.Member.Maximum * 2);
            yield return Until(() => target.Member.Phase == Life.Down, "the guest does not fall", 5);
            yield return Until(() => target.Member.Phase == Life.Standing, "the guest stays down", 10);
            yield return Until(() => SharedMatch.ScoreOf(them).Deaths == 1, "the guest's death does not count", 5);
            var was = player.Head.position;
            local.Damage(local.Maximum * 2);
            yield return Until(() => appliedPhase == Life.Down, "does not fall", 5);
            yield return Until(() => appliedPhase == Life.Standing, "stays down", 10);
            yield return Rest(3);
            RaidNeed(session.Playing && Mode0<int>(SharedMatch.TrialMatch, "Deaths") == 1 && ModeGun, "the match or the gun is gone after the fall");
            RaidPass("respawned with a gun in a running match");
            yield return Await("guest", "back", 40);
            // The guest wins it.
            Tell("win");
            yield return Until(() => SharedMatch.TrialMatch == null, "the guest's win does not end it", 15);
            RaidNeed(SharedMatch.Winner == them, "somebody else won: " + SharedMatch.TrialState);
            RaidPass("the guest won the match");
            yield return Await("guest", "won", 20);

            ModeStart("survival");
            yield return Until(() => SharedMatch.Running, "survival does not run", 25);
            yield return Await("guest", "survives", 30);
            if (SharedMatch.TrialRounds) AccessTools.Method(SharedMatch.TrialSurvival, "StartRound").Invoke(ModeMode, new[] { SharedMatch.TrialMatch, 2 });
            yield return Await("guest", "round 2", 30);
            var lose = AccessTools.Method(SharedMatch.TrialMatch.GetType(), "Lose");
            lose.Invoke(SharedMatch.TrialMatch, new object[] { "test" });
            yield return Rest(1.5f);
            RaidNeed(SharedMatch.Running, "it is lost while the guest still has lives");
            Tell("out");
            yield return Until(() => SharedMatch.TrialMatch == null, "it goes on without lives", 15);
            RaidPass("lost survival once both were out: " + SharedMatch.TrialState);
            yield return Await("guest", "lost", 20);
        }

        private Vector3 ModeWay(ulong them)
        {
            var head = session.Tracks[them].Latest.Head;
            return new Quaternion(head.Qx, head.Qy, head.Qz, head.Qw) * Vector3.forward;
        }

        private Footlong.Content.ItemDef modeRound;
        private string modeGunName;
        private IEnumerator ModeGuest(ulong them)
        {
            int step = ModeStep;
            string gun = ModeGun.name;
            for (int i = 0; i < 3; i++)
            {
                yield return Await("host", "foe " + i, 40);
                yield return Rest(1);
                for (int shot = 0; shot < 40 && !Told("host", "dead " + i); shot++)
                {
                    // The last one only in the head.
                    int part = i == 2 || shot < 4 ? 3 : 1;
                    var way = Vector3.ProjectOnPlane(player.Head.forward, Vector3.up).normalized;
                    var near = session.Enemies.Values.Where(e => e.Latest.Links != null).Select(e => new Vector3(e.Latest.Links[part].X, e.Latest.Links[part].Y, e.Latest.Links[part].Z))
                        .OrderBy(p => (p - (player.Head.position + way * 2.2f)).sqrMagnitude).FirstOrDefault();
                    var arm = ModeGun;
                    if (shot == 0) Debug.Log("[Trio] parts as seen: " + string.Join("; ", session.Enemies.Values.Where(e => e.Latest.Links != null).OrderBy(e => (new Vector3(e.Latest.Links[1].X, e.Latest.Links[1].Y, e.Latest.Links[1].Z) - near).sqrMagnitude).First().Latest.Links.Select(l => $"{l.X:F2},{l.Y:F2},{l.Z:F2}")));
                    if (arm is SelfLoadingFirearm self)
                    {
                        self.SetSafetyEngaged(false);
                        var barrel = self.GetBarrel(0);
                        // The gun comes with an empty chamber. A player would rack it.
                        var mag = self.GetMagazineWell(0).CurrentMagazine;
                        // It can fall out of a gun that is handed over in motion. A player would take the next one.
                        if (!mag || mag.RoundCount() == 0)
                        {
                            if (shot == 0) Debug.Log($"[Trio] {self.name} has {(mag ? "an empty" : "no")} magazine");
                            var fits = self.itemDef.TryGetProperty<Footlong.Content.ItemFirearmDef>(out var kindOf) ? kindOf.RoundTypes : null;
                            mag = FindObjectsByType<Magazine>(FindObjectsSortMode.None).Where(m => m.RoundCount() > 0 && (fits == null || fits.Contains(m.RoundHolder.GetRound(0).roundDef.ParentType)))
                                .OrderBy(m => (m.transform.position - self.transform.position).sqrMagnitude).FirstOrDefault();
                        }
                        if (!barrel.chamber.Loaded() && mag && mag.RoundCount() > 0)
                        {
                            var next = mag.RoundHolder.RemoveRound();
                            modeRound = next.def;
                            barrel.chamber.LoadRound(next, skipAudio: true);
                        }
                        // Reloading is not what this is about.
                        else if (!barrel.chamber.Loaded() && modeRound != null && self.itemDef.name == modeGunName) barrel.chamber.LoadRound(new RoundData(modeRound), skipAudio: true);
                        modeGunName = self.itemDef.name;
                        // An empty one locks the slide.
                        var own = self.GetMagazineWell(0).CurrentMagazine;
                        if (own && own.RoundCount() is > 0 and < 4) own.LoadWithRound(own.RoundHolder.GetRound(0).def, 10);
                        // The hand holds it sideways, and turning it moves the muzzle too. A few turns settle on the target.
                        for (int turn = 0; turn < 6; turn++)
                            self.transform.rotation = Quaternion.FromToRotation(barrel.muzzle.forward, near - barrel.muzzle.position) * self.transform.rotation;
                        self.interactable.Rigidbody.rotation = self.transform.rotation;
                        if (shot % 5 == 0) Debug.Log($"[Trio] shoots {self.name} at {near} from {barrel.muzzle.position} loaded={barrel.chamber.Loaded()} passes it at {Vector3.ProjectOnPlane(near - barrel.muzzle.position, barrel.muzzle.forward).magnitude:F2} m");
                        self.Fire(barrel.chamber, barrel);
                        if (shot % 5 == 0) Debug.Log($"[Trio] sent {fire.Submitted} shots");
                    }
                    yield return Rest(.7f);
                }
                yield return Await("host", "dead " + i, 5);
            }
            yield return Until(() => ModeStep == step + 1 && ModeGun && ModeGun.name != gun, $"has gun {ModeStep} after three kills: {SharedMatch.TrialState}", 10);
            RaidPass($"got the next gun, {ModeGun.name} after {gun}");
            var was = player.Head.position;
            Tell("next gun");
            yield return Until(() => appliedPhase == Life.Down, "does not fall", 10);
            yield return Until(() => appliedPhase == Life.Standing, "stays down", 10);
            yield return Rest(3.5f);
            RaidNeed(ModeGun && ModeStep == step && Mode0<int>(SharedMatch.TrialMatch, "Deaths") == 1, $"has {(ModeGun ? ModeGun.name : "no gun")}, step {ModeStep}, deaths {Mode0<int>(SharedMatch.TrialMatch, "Deaths")}");
            RaidPass($"respawned with a gun {(player.Head.position - was).magnitude:F1} m away");
            Tell("back");
            yield return Await("host", "win", 60);
            AccessTools.Method(SharedMatch.TrialMatch.GetType(), "Win").Invoke(SharedMatch.TrialMatch, new object[] { "all guns done" });
            yield return Until(() => SharedMatch.TrialMatch == null, "its own win does not end it", 15);
            RaidNeed(SharedMatch.Winner == session.LocalId, "somebody else won: " + SharedMatch.TrialState);
            RaidPass("won the match for everybody to see");
            Tell("won");

            yield return Until(() => SharedMatch.Running && Mode0<string>(ModeMode, "Id") == "survival", "survival does not run", 40);
            Tell("survives");
            if (SharedMatch.TrialRounds) yield return Until(() => (int)AccessTools.Field(SharedMatch.TrialSurvival, "round").GetValue(ModeMode) == 2, "does not hear of the next round", 15);
            yield return Until(() => enemies.Count > 0, "no enemies in survival", 30);
            RaidNeed(LivingHere() == 0, "has enemies of its own in survival");
            string text = (string)AccessTools.Method(ModeMode.GetType(), "Status").Invoke(ModeMode, new[] { SharedMatch.TrialMatch });
            RaidNeed(text.Contains("kill"), "does not see the host's score: " + text);
            RaidPass("follows the host's rounds: " + text.Replace("\n", " | "));
            Tell("round 2");
            yield return Await("host", "out", 30);
            AccessTools.Method(SharedMatch.TrialMatch.GetType(), "Lose").Invoke(SharedMatch.TrialMatch, new object[] { "test" });
            yield return Until(() => SharedMatch.TrialMatch == null, "it goes on without lives", 15);
            RaidPass("lost survival with the host");
            Tell("lost");
        }
    }
}
