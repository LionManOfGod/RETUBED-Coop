using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.Damage;
using Footlong.Serialization;
using UnityEngine;
using UnityEngine.AI;
using Math = System.Math;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Three games. The two guests do everything with each other, far from the host: see, hear, shoot, hand over,
        // punch, blow up, wake, and one leaves with something in hand. The games meet through small files.
        private static readonly string trioFolder = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_MEET");
        private bool trioStarted;
        private long trioAt;
        private string trioFault;
        private const string TrioGun = "M1911A1";

        private static double Utc => (DateTime.UtcNow - DateTime.UnixEpoch).TotalMilliseconds;
        private static string Num(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        private static float[] Numbers(string text) => text.Split(' ').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();

        private void Tell(string what, string text = "")
        {
            string file = Path.Combine(trioFolder, ownTrial + "." + what);
            File.WriteAllText(file + ".new", text);
            File.Move(file + ".new", file);
            Debug.Log($"[Trio] {ownTrial} says {what} {(text.Length < 80 ? text : "")}");
        }
        private static bool Told(string who, string what) => File.Exists(Path.Combine(trioFolder, who + "." + what));
        private static string Said(string who, string what) => File.ReadAllText(Path.Combine(trioFolder, who + "." + what));

        private IEnumerator Await(string who, string what, float seconds = 90)
        {
            for (float until = Time.realtimeSinceStartup + seconds; !Told(who, what);)
            {
                RaidNeed(Time.realtimeSinceStartup < until, $"{who} never came to '{what}'");
                yield return null;
            }
        }

        private IEnumerator Until(Func<bool> done, string what, float seconds = 20)
        {
            for (float until = Time.realtimeSinceStartup + seconds; !done();)
            {
                RaidNeed(Time.realtimeSinceStartup < until, what);
                yield return null;
            }
        }

        private static WaitForSecondsRealtime Rest(float seconds) => new WaitForSecondsRealtime(seconds);

        private void UpdateTrioTrial(long now)
        {
            if (trioFault == null && soundFault != null) trioFault = soundFault;
            if (trioFault != null) throw new InvalidOperationException("Trio trial: " + trioFault);
            if (!session.CampaignSeed.HasValue)
            {
                if (!session.PartyReady || !session.HasPage || session.Tracks.Count != 2) { trioAt = 0; return; }
                if (guest) return;
                if (trioAt == 0) { trioAt = now + 14000; Config.SaveOnConfigSet = false; RunSquads.Chance.Value = RunSquads.Others.Value = 0; friendlyFire.Value = true; }
                if (now < trioAt) return;
                trioAt = now + 90000;
                campaign.StartOwnTrial();
                return;
            }
            if (!session.Playing || session.Tracks.Count != 2 || trioStarted) return;
            trioStarted = true;
            StartCoroutine(Guarded(Nested(ownTrial == "host" ? TrioHost() : ownTrial == "guest" ? TrioFirst() : TrioSecond())));
        }

        // So that a fault deep inside still ends the trial.
        private static IEnumerator Nested(IEnumerator work)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(work);
            while (stack.Count > 0)
            {
                if (!stack.Peek().MoveNext()) { stack.Pop(); continue; }
                if (stack.Peek().Current is IEnumerator deeper && !(deeper is CustomYieldInstruction)) { stack.Push(deeper); continue; }
                yield return stack.Peek().Current;
            }
        }

        private ulong Other(string role) => ulong.Parse(Said(role, "here"));
        private Vector3 trioHome, trioWay, trioSide;

        private void Stand(Vector3 at, Vector3 facing) => player.Teleport(at + Vector3.up * .05f, facing);

        private IEnumerator TrioMeet()
        {
            FMODUnity.RuntimeManager.CoreSystem.setOutput(FMOD.OUTPUTTYPE.NOSOUND);
            AvatarSource.PrepareDesktopHands(player);
            Tell("here", session.LocalId.ToString());
            foreach (string role in new[] { "host", "guest", "third-guest" }) yield return Await(role, "here", 150);
            yield return Await("host", "spot");
            var at = Numbers(Said("host", "spot"));
            trioHome = new Vector3(at[0], at[1], at[2]);
            trioWay = new Vector3(at[3], 0, at[4]);
            trioSide = Vector3.Cross(Vector3.up, trioWay);
        }

        // Runs from side to side and notes where it was.
        // Written down, and the rest still runs.
        private void TrioSoft(bool good, string what) { if (!good) Debug.Log("[Trio] FAILED " + what); }

        private IEnumerator Sway(Vector3 middle, float seconds, float width, List<string> notes)
        {
            float began = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup < began + seconds)
            {
                float part = Mathf.PingPong((Time.realtimeSinceStartup - began) * 3 + width, width * 2) - width;
                player.CharacterController.SetPosition(middle + Vector3.up * .05f + trioSide * part, false);
                player.CharacterController.Velocity = Vector3.zero;
                yield return null;
                var head = player.Head.position;
                notes?.Add($"{Num(Utc)} {Num(Vector3.Dot(head - trioHome, trioSide))}");
            }
            Stand(middle, trioHome - middle + trioWay * (middle == trioHome ? 1 : 0));
        }

        private IEnumerator Watch(ulong id, float seconds, List<(double Time, float Place)> seen)
        {
            for (float until = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < until;)
            {
                yield return new WaitForEndOfFrame();
                seen.Add((Utc, Vector3.Dot(avatars[id][0].position - trioHome, trioSide)));
            }
        }

        // How late the picture is, and how far it is off after allowing for that.
        private static (int Late, float Off) Compare(string notes, List<(double Time, float Place)> seen)
        {
            var real = notes.Split('\n').Select(l => l.Split(' ')).Select(p => (Time: double.Parse(p[0], CultureInfo.InvariantCulture), Place: float.Parse(p[1], CultureInfo.InvariantCulture))).ToList();
            int best = 0;
            float least = float.PositiveInfinity;
            for (int late = 0; late <= 600; late += 5)
            {
                float sum = 0;
                int n = 0, i = 0;
                foreach (var (time, place) in seen)
                {
                    double then = time - late;
                    if (then < real[0].Time + 300 || then > real[real.Count - 1].Time - 300) continue;
                    while (i + 1 < real.Count && real[i + 1].Time < then) i++;
                    float part = (float)((then - real[i].Time) / Math.Max(1, real[i + 1].Time - real[i].Time));
                    float off = Mathf.Lerp(real[i].Place, real[i + 1].Place, part) - place;
                    sum += off * off;
                    n++;
                }
                if (n < 30) continue;
                float error = Mathf.Sqrt(sum / n);
                if (error < least) { least = error; best = late; }
            }
            return (best, least);
        }

        private IEnumerator TakeGun(int before, float patience = 20)
        {
            for (float until = Time.realtimeSinceStartup + patience, again = 0; handovers.Sent == before;)
            {
                RaidNeed(Time.realtimeSinceStartup < until, "the gun never came");
                if (Time.realtimeSinceStartup > again) { FarGrab.TrialPull(player, TrioGun); again = Time.realtimeSinceStartup + 4; }
                yield return null;
            }
            player.RightInteractionHand.doNotDrop.Set(60);
            yield return Rest(1.2f);
            RaidNeed(SharedItems.Primary(player.RightInteractionHand.HoldingInteractable) == handovers.LastItem, "the gun is not in the hand");
        }

        private static int Rounds(Component gun)
        {
            var arm = gun.GetComponent<SelfLoadingFirearm>();
            var mag = arm.GetMagazineWell(0).CurrentMagazine;
            var barrel = arm.GetBarrel(0);
            return (mag ? mag.RoundCount() : 0) + (barrel.chamber.Loaded() && !barrel.chamber.LoadedRound().fired ? 1 : 0);
        }

        // Fires the real gun at what this player sees of the other.
        private IEnumerator ShootAt(ulong victim, int times)
        {
            for (int i = 0; i < times; i++)
            {
                yield return Rest(.9f);
                FireAt(avatars[victim][0].position + Vector3.down * .3f);
            }
        }

        private void FireAt(Vector3 there)
        {
            var gun = handovers.LastItem.GetComponent<SelfLoadingFirearm>();
            gun.SetSafetyEngaged(false);
            var barrel = gun.GetBarrel(0);
            gun.transform.rotation = Quaternion.FromToRotation(barrel.muzzle.forward, there - barrel.muzzle.position) * gun.transform.rotation;
            gun.interactable.Rigidbody.rotation = gun.transform.rotation;
            gun.Fire(barrel.chamber, barrel);
        }

        private float TrioHealth(ulong id) => id == session.LocalId ? session.LocalHealth?.Health ?? 0 : session.HealthStates.TryGetValue(id, out var state) ? state.Health : 0;

        private IEnumerator TrioFirst()
        {
            yield return TrioMeet();
            ulong other = Other("third-guest"), host = Other("host");
            Stand(trioHome, trioWay);
            yield return Until(() => viewsByPlayer.TryGetValue(other, out var view) && view.Dressed, "the other guest has no clothes");
            RaidPass("sees the other guest dressed");
            Tell("ready");
            yield return Await("third-guest", "ready");
            yield return Await("host", "watching");

            var notes = new List<string>();
            yield return Sway(trioHome, 8, 1, notes);
            Tell("moved", string.Join("\n", notes));
            yield return Await("third-guest", "moves");
            var seen = new List<(double, float)>();
            yield return Watch(other, 8, seen);
            yield return Await("third-guest", "moved");
            var (late, off) = Compare(Said("third-guest", "moved"), seen);
            RaidNeed(off < .12f && late < 450, $"the other guest is {late} ms late and {off:F2} m off");
            RaidPass($"sees the other guest move evenly, {late} ms late and {off * 100:F0} cm off");

            yield return TrioVoices(other, host, "guest");

            // The gun.
            yield return Await("host", "gun");
            yield return TakeGun(0);
            int seed = Seed(handovers.LastItem), full = Rounds(handovers.LastItem);
            RaidNeed(full >= 7, $"the gun came with {full} rounds");
            // An enemy first. What the bullet does has to show before the host can answer.
            yield return Await("host", "guard");
            ulong enemy = 0;
            yield return Until(() => (enemy = session.Enemies.Where(e => !e.Value.Latest.Dead).Select(e => e.Key).FirstOrDefault()) != 0 && enemies.LimbOf(enemy, 1), "no guard came");
            yield return Rest(1.5f);
            int guessed = HitGuess.Shown, confirmed = HitGuess.Confirmed;
            for (int i = 0; i < 2; i++)
            {
                yield return Rest(.8f);
                FireAt(enemies.LimbOf(enemy, 1).position);
            }
            yield return Rest(1.5f);
            RaidNeed(HitGuess.Shown - guessed >= 2, $"{HitGuess.Shown - guessed} of 2 hits were shown at once");
            RaidNeed(HitGuess.Confirmed - confirmed >= 1, "the host never answered with the same wound");
            RaidPass($"saw its own hits on an enemy at once, {HitGuess.LastWait * 1000:F0} ms before the host's answer, {HitGuess.Confirmed - confirmed} of {HitGuess.Shown - guessed} were the same");
            Tell("shot guard");
            yield return Await("host", "no guard");
            Tell("armed", seed.ToString());
            yield return Await("third-guest", "sees gun");
            yield return Await("third-guest", "runs");
            yield return Rest(1);
            yield return ShootAt(other, 3);
            yield return Rest(1);
            int left = Rounds(handovers.LastItem);
            Tell("fired", left.ToString());
            yield return Await("host", "counted shots");
            yield return Await("third-guest", "was shot");
            int returned = handovers.Returned;
            LetGoRight();
            yield return Until(() => handovers.Returned > returned, "the dropped gun never went to the host");
            yield return Rest(1);
            // It keeps falling here until it lies still.
            yield return Until(() => WithSeed(seed).Length == 0, "the gun is still here");
            Tell("dropped", left.ToString());
            yield return Await("third-guest", "armed");
            yield return Until(() => session.Tracks[other].Latest.RightGun.Item != 0, "the gun is not in the other guest's hand");
            RaidPass("handed the gun to the other guest");
            float before = TrioHealth(session.LocalId);
            Tell("stands");
            yield return Await("third-guest", "fired");
            yield return Until(() => TrioHealth(session.LocalId) < before - 1, "the other guest's shot did nothing");
            RaidPass($"was shot with the gun it gave away, {before:F0} to {TrioHealth(session.LocalId):F0}");
            Tell("was shot");

            // Peace.
            yield return Await("host", "peace");
            yield return Until(() => session.HostFriendlyFire == false, "the friendly fire setting never came");
            before = TrioHealth(session.LocalId);
            Tell("stands in peace");
            yield return Await("third-guest", "struck in peace");
            yield return Rest(1.5f);
            RaidNeed(TrioHealth(session.LocalId) >= before - .01f, "was hurt with friendly fire off");
            RaidPass("was not hurt with friendly fire off");
            Tell("unhurt");
            yield return Await("host", "war");

            // Fists.
            before = TrioHealth(session.LocalId);
            int taken = Taken;
            Tell("stands close");
            yield return Await("third-guest", "struck");
            yield return Until(() => Taken > taken && TrioHealth(session.LocalId) < before - 1, "the punch did nothing");
            RaidPass($"was punched by the other guest, {before:F0} to {TrioHealth(session.LocalId):F0}");
            Tell("was struck");

            // Down, and woken by the other guest.
            yield return Until(() => session.LocalHealth?.Phase == Life.Down, "did not go down", 30);
            Tell("down");
            yield return Until(() => session.LocalHealth?.Phase == Life.Standing, "the other guest did not wake this one", 60);
            RaidPass("was woken by the other guest");
            Tell("awake");

            // A grenade, thrown by this guest at the other.
            yield return Await("host", "grenade");
            Stand(trioHome, trioWay);
            yield return Rest(1);
            int sent = handovers.Sent;
            for (float until = Time.realtimeSinceStartup + 20, again = 0; handovers.Sent == sent;)
            {
                RaidNeed(Time.realtimeSinceStartup < until, "the grenade never came");
                if (Time.realtimeSinceStartup > again) { FarGrab.TrialPull(player, "Grenade_M67"); again = Time.realtimeSinceStartup + 4; }
                yield return null;
            }
            player.RightInteractionHand.doNotDrop.Set(60);
            yield return Rest(1);
            var bomb = handovers.LastItem;
            RaidNeed(bomb && bomb.GetComponent<HandGrenade>(), "this is no grenade");
            Charge.PullPins(bomb.GetComponent<HandGrenade>());
            LetGoRight();
            if (bomb) { bomb.Rigidbody.position = bomb.transform.position = trioHome + trioWay * 4.2f + Vector3.up * .3f; bomb.Rigidbody.linearVelocity = Vector3.zero; }
            Tell("threw");
            yield return Await("third-guest", "blown up");
            RaidPass("blew the other guest up");
            yield return Await("host", "healed");

            // Leaves with the gun in hand.
            Stand(trioHome, trioWay);
            yield return Await("third-guest", "gave back");
            yield return Rest(1);
            yield return TakeGun(handovers.Sent);
            Tell("leaves", Rounds(handovers.LastItem).ToString());
            yield return Rest(2);
            RaidPass("leaves with the gun in hand");
            FinishAloneTrial();
        }

        private IEnumerator TrioSecond()
        {
            yield return TrioMeet();
            ulong other = Other("guest"), host = Other("host");
            var place = trioHome + trioWay * 4;
            Stand(place, -trioWay);
            yield return Until(() => viewsByPlayer.TryGetValue(other, out var view) && view.Dressed, "the other guest has no clothes");
            RaidPass("sees the other guest dressed");
            Tell("ready");
            yield return Await("guest", "ready");
            yield return Await("host", "watching");

            var seen = new List<(double, float)>();
            yield return Watch(other, 8, seen);
            yield return Await("guest", "moved");
            var (late, off) = Compare(Said("guest", "moved"), seen);
            RaidNeed(off < .12f && late < 450, $"the other guest is {late} ms late and {off:F2} m off");
            RaidPass($"sees the other guest move evenly, {late} ms late and {off * 100:F0} cm off");
            Tell("moves");
            var notes = new List<string>();
            yield return Sway(place, 8, 1, notes);
            Tell("moved", string.Join("\n", notes));

            yield return TrioVoices(other, host, "third-guest");

            yield return Await("guest", "armed");
            int seed = int.Parse(Said("guest", "armed"));
            yield return Until(() => session.Tracks[other].Latest.RightGun.Item != 0 && guns[other][1].Root, "the gun is not in the other guest's hand");
            RaidPass("sees the gun in the other guest's hand");
            Tell("sees gun");
            int flashes = HeldGunView.Flashes, sounds = SoundRelay.Played;
            float before = TrioHealth(session.LocalId), least = before;
            Tell("runs");
            var run = Sway(place, 6, 1.2f, null);
            while (run.MoveNext()) { least = Mathf.Min(least, TrioHealth(session.LocalId)); yield return run.Current; }
            yield return Await("guest", "fired");
            RaidNeed(least < before - 1, "was never hit");
            RaidNeed(SoundRelay.Played > sounds, "did not hear the shots");
            RaidPass($"was shot while running, {before:F0} to {least:F0}, heard {SoundRelay.Played - sounds} and saw {HeldGunView.Flashes - flashes} flashes");
            Tell("was shot");

            yield return Await("guest", "dropped");
            int left = int.Parse(Said("guest", "dropped"));
            Stand(trioHome + trioWay * 2.5f, -trioWay);
            yield return TakeGun(0);
            RaidNeed(Seed(handovers.LastItem) == seed && Rounds(handovers.LastItem) == left && WithSeed(seed).Length == 1,
                $"the gun came with {Rounds(handovers.LastItem)} of {left} rounds, {WithSeed(seed).Length} times");
            RaidPass($"took the other guest's gun with its {left} rounds");
            Tell("armed");
            yield return Await("guest", "stands");
            yield return ShootAt(other, 1);
            Tell("fired");
            yield return Await("guest", "was shot");
            int returned = handovers.Returned;
            LetGoRight();
            yield return Until(() => handovers.Returned > returned, "the dropped gun never went to the host");
            Tell("gave back");

            // Fists, first with friendly fire off.
            var close = trioHome + trioWay * .8f;
            Stand(close, -trioWay);
            yield return Await("guest", "stands in peace");
            yield return Rest(1);
            Punch(other, KnockKind.Player, 12);
            Tell("struck in peace");
            yield return Await("guest", "stands close");
            yield return Rest(2);
            Punch(other, KnockKind.Player, 12);
            Tell("struck");
            yield return Await("guest", "down");
            yield return Until(() => session.HealthStates.TryGetValue(other, out var state) && state.Phase == Life.Down && BodyFor(other) != null, "does not see the other guest down");
            RaidPass("sees the other guest lie down");
            yield return Rest(2);
            for (int i = 0; i < 40 && session.HealthStates[other].Phase == Life.Down; i++)
            {
                var body = BodyFor(other);
                if (body != null) { Stand(At(body[3]) - trioSide * .8f + Vector3.down * .1f, trioSide); yield return Rest(.2f); if (BodyFor(other) != null) Punch(other, KnockKind.Wake, 20); }
                yield return Rest(.6f);
            }
            yield return Await("guest", "awake");
            RaidPass("woke the other guest");

            // The grenade.
            yield return Await("host", "grenade");
            Stand(place, -trioWay);
            int blasts = BlastDisplay.Natives + BlastDisplay.StandIns;
            before = TrioHealth(session.LocalId);
            yield return Await("guest", "threw");
            yield return Until(() => BlastDisplay.Natives + BlastDisplay.StandIns > blasts, "did not see the explosion");
            yield return Until(() => TrioHealth(session.LocalId) < before - 1, "the grenade did nothing");
            RaidPass($"was blown up by the other guest's grenade, {before:F0} to {TrioHealth(session.LocalId):F0}");
            Tell("blown up");
            yield return Await("host", "healed");
            Stand(trioHome + trioWay * 2.5f, -trioWay);

            yield return Await("guest", "leaves");
            yield return Until(() => !session.Tracks.ContainsKey(other), "the other guest never left", 30);
            RaidPass("saw the other guest leave");
            yield return Rest(1);
            Stand(trioHome + trioWay * .6f, -trioWay);
            // They keep it for thirty seconds, in case they come back.
            yield return TakeGun(handovers.Sent, 60);
            RaidNeed(Seed(handovers.LastItem) == seed && WithSeed(seed).Length == 1, "this is another gun");
            RaidPass("took the gun of the one who left");
            LetGoRight();
            yield return Rest(2);
            Tell("done");
            FinishAloneTrial();
        }

        private void Punch(ulong victim, KnockKind kind, float damage)
        {
            var head = kind == KnockKind.Wake ? At(BodyFor(victim)[3]) : avatars[victim][0].position;
            var way = (head - player.Head.position).normalized;
            RaidNeed(session.PublishKnock(Describe(victim, kind, -way * .1f, way * 20, 3, damage, 3)), "the blow was not sent");
        }

        // One after the other talks, then both at once. A mute counts for one player only.
        private IEnumerator TrioVoices(ulong other, ulong host, string me)
        {
            RaidNeed(voice != null, "no voice");
            string second = me == "guest" ? "third-guest" : "guest";
            foreach (string speaker in new[] { "guest", "third-guest" })
            {
                if (speaker == me)
                {
                    int at = 0;
                    voice.TrialSource = (pcm, time) => { for (int i = 0; i < pcm.Length; i++, at++) pcm[i] = .3f * Mathf.Sin(2 * Mathf.PI * 500 * at / VoicePacket.Rate); return true; };
                    yield return Await(second, "hears " + me);
                }
                else
                {
                    yield return Until(() => voice.Level(other) > .05f, "the other guest's voice did not arrive", 30);
                    Tell("hears " + speaker);
                }
            }
            yield return Await("host", "talks");
            yield return Until(() => voice.Level(other) > .05f && voice.Level(host) > .05f, "not everybody is heard at once");
            session.ToggleVoiceMute(other);
            RaidNeed(session.VoiceGain(other) == 0 && session.VoiceGain(host) == 1, "the wrong one is muted");
            yield return Rest(1);
            RaidNeed(voice.TrialGain(other) == 0 && voice.TrialGain(host) > 0, $"muted {voice.TrialGain(other)}, not muted {voice.TrialGain(host)}");
            session.ToggleVoiceMute(other);
            RaidPass("hears both others at once and muted only the other guest");
            Tell("heard all");
            yield return Await(second, "heard all");
            voice.TrialSource = null;
        }

        private bool TrioSpot(out Vector3 spot, out Vector3 way)
        {
            spot = way = default;
            var rooms = Singleton<Facility>.I.levelGen.level.layout.rooms.Where(r => r.instance).Select(r => r.instance.transform.position)
                .OrderByDescending(p => (p - player.Head.position).sqrMagnitude);
            foreach (var room in rooms)
            {
                for (int n = 0; n < 12; n++)
                {
                    var from = room + Quaternion.Euler(0, n * 30, 0) * Vector3.forward * (n % 4);
                    if (!NavMesh.SamplePosition(from + Vector3.up * .5f, out var floor, 3, NavMesh.AllAreas)) continue;
                    for (int turn = 0; turn < 8; turn++)
                    {
                        var ahead = Quaternion.Euler(0, turn * 45, 0) * Vector3.forward;
                        var side = Vector3.Cross(Vector3.up, ahead);
                        bool free = true;
                        // Room for both to run from side to side, and nothing in between.
                        for (float a = -1.6f; free && a <= 1.6f; a += .4f)
                            for (float h = .5f; free && h < 1.9f; h += .6f)
                                free = !Physics.CheckSphere(floor.position + side * a + Vector3.up * h, .25f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                                    !Physics.SphereCast(floor.position + side * a + Vector3.up * h, .2f, ahead, out _, 4.6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                                    // Some walls are only solid from one side.
                                    !Physics.SphereCast(floor.position + side * a + Vector3.up * h + ahead * 4.6f, .2f, -ahead, out _, 4.6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                        for (float d = 0; free && d <= 4; d += 1)
                            for (float a = -1.6f; free && a <= 1.6f; a += 1.6f)
                                free = NavMesh.SamplePosition(floor.position + ahead * d + side * a, out var ground, .4f, NavMesh.AllAreas) && Mathf.Abs(ground.position.y - floor.position.y) < .15f;
                        if (!free) continue;
                        spot = floor.position;
                        way = ahead;
                        return true;
                    }
                }
            }
            return false;
        }

        private IEnumerator Quiet()
        {
            while (session != null && session.Playing)
            {
                foreach (var body in Singleton<AIManager>.I.sosigs.ToArray())
                    if (body && body != trioGuard && body.team != AIManager.Team.Friendly && !SosigNPCSpawner.All.Any(s => s && s.Sosig == body)) Destroy(body.gameObject);
                yield return Rest(.5f);
            }
        }

        private void HealAll()
        {
            local.Heal(local.Maximum);
            foreach (var one in targets.Values) if (one.Member.Phase == Life.Standing) one.Member.Heal(one.Member.Maximum);
        }

        private Sosig trioGuard;
        private IEnumerator TrioHost()
        {
            yield return Rest(6);
            var kind = Singleton<AIManager>.I.sosigs.First(a => a && a.isActiveAndEnabled && a.profile && a.body && a.team != AIManager.Team.Friendly).profile;
            StartCoroutine(Guarded(Quiet()));
            RaidNeed(TrioSpot(out var spot, out var way), "no room is free enough");
            float apart = (spot - player.Head.position).magnitude;
            Tell("spot", string.Join(" ", new[] { spot.x, spot.y, spot.z, way.x, way.z }.Select(v => Num(v))));
            yield return TrioMeet();
            ulong first = Other("guest"), second = Other("third-guest");
            RaidPass($"stays {apart:F0} m away from both guests");
            yield return Await("guest", "ready");
            yield return Await("third-guest", "ready");
            yield return Until(() => viewsByPlayer.TryGetValue(first, out var a) && a.Dressed && viewsByPlayer.TryGetValue(second, out var b) && b.Dressed, "a guest has no clothes");
            Tell("watching");
            var seen = new List<(double, float)>();
            yield return Watch(first, 8, seen);
            yield return Await("guest", "moved");
            var (late, off) = Compare(Said("guest", "moved"), seen);
            RaidPass($"sees the first guest {late} ms late and {off * 100:F0} cm off");

            RaidNeed(voice != null, "no voice");
            yield return Await("guest", "hears third-guest");
            int at = 0;
            voice.TrialSource = (pcm, time) => { for (int i = 0; i < pcm.Length; i++, at++) pcm[i] = .3f * Mathf.Sin(2 * Mathf.PI * 500 * at / VoicePacket.Rate); return true; };
            Tell("talks");
            yield return Until(() => voice.Level(first) > .05f && voice.Level(second) > .05f, "not everybody is heard at once");
            yield return Await("guest", "heard all");
            yield return Await("third-guest", "heard all");
            voice.TrialSource = null;

            var gun = HandoffTrial.TravelPistol(items, spot + way * .9f + Vector3.up * 1.1f).GetComponent<Interactable>();
            gun.Rigidbody.useGravity = false;
            int seed = Seed(gun);
            gun.GetComponent<SelfLoadingFirearm>().GetMagazineWell(0).CurrentMagazine.LoadWithRound(items.TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911"), 6);
            shared.Register(gun, true);
            HealAll();
            Tell("gun");
            trioGuard = Singleton<AIManager>.I.SpawnSosig(kind, spot + way * 2.6f, Quaternion.LookRotation(-way), AIManager.Team.Hostile, true, 77);
            trioGuard.brain.enabled = false;
            Tell("guard");
            yield return Await("guest", "shot guard", 60);
            Destroy(trioGuard.gameObject);
            trioGuard = null;
            yield return Rest(1);
            Tell("no guard");
            int shots = GuestFire.TrialShots, hits = targets[second].HitCount, aimed = GuestFire.AimedShots, moved = GuestFire.MovedForPlayers;
            yield return Await("guest", "fired", 120);
            yield return Rest(1);
            shots = GuestFire.TrialShots - shots;
            hits = targets[second].HitCount - hits;
            Debug.Log($"[Trio] {shots} shots, {hits} hits, {GuestFire.AimedShots - aimed} at a player, {GuestFire.MovedForPlayers - moved} moved, the last by {GuestFire.LastShift:F2} m");
            TrioSoft(shots == 3 && hits >= 2 && GuestFire.AimedShots - aimed == 3, $"{hits} of {shots} shots hit the running guest, {GuestFire.AimedShots - aimed} were aimed at a player");
            RaidPass($"counted {hits} hits of {shots} on the running guest, {GuestFire.MovedForPlayers - moved} made up for the delay, last {GuestFire.LastShift:F2} m");
            HealAll();
            Tell("counted shots");
            yield return Await("third-guest", "gave back", 120);
            yield return Rest(1);
            RaidNeed(WithSeed(seed).Count(InRoom) == 1, $"the gun is here {WithSeed(seed).Count(InRoom)} times");
            HealAll();

            friendlyFire.Value = false;
            yield return Until(() => !session.FriendlyFire, "friendly fire stays on", 30);
            Tell("peace");
            yield return Await("guest", "unhurt");
            friendlyFire.Value = true;
            yield return Until(() => session.FriendlyFire, "friendly fire stays off", 30);
            HealAll();
            Tell("war");
            yield return Await("guest", "was struck");
            RaidNeed(targets[first].LastAttacker == targets[second].Id, "somebody else is blamed for the punch");
            RaidPass("knows which guest punched");
            targets[first].Member.Damage(targets[first].Member.Health + 1);
            yield return Await("guest", "awake", 90);
            yield return Rest(2);
            HealAll();

            var bomb = LoanItem("Grenade_M67", spot + way * .9f + Vector3.up * 1.1f);
            bomb.Rigidbody.useGravity = false;
            shared.Register(bomb, true);
            Tell("grenade");
            yield return Await("third-guest", "blown up");
            yield return Rest(2);
            RaidNeed(targets[second].LastAttacker == targets[first].Id, "somebody else is blamed for the grenade");
            RaidPass("knows which guest threw the grenade");
            foreach (var one in targets.Values) if (one.Member.Phase == Life.Down) for (int blows = 0; blows < 50 && !squad.Wake(targets.First(t => t.Value == one).Key, session.LocalId, 100); blows++) { }
            HealAll();
            Tell("healed");
            yield return Await("third-guest", "done", 150);
            yield return Rest(1);
            RaidNeed(WithSeed(seed).Count(InRoom) == 1, $"the gun is here {WithSeed(seed).Count(InRoom)} times at the end");
            RaidPass("has the gun once at the end");
            FinishAloneTrial();
        }
    }
}
