using System.Collections;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.PCG;
using PortTest;
using UnityEngine;

namespace RetubedCoop
{
    // Both play the first two levels. In the second one the host leaves from the wrist menu, or goes silent as after a
    // crash. The guest has to go on with that level on the own PC, and then with the next one and the Hub.
    public sealed partial class PresencePlugin
    {
        private static bool LevelHostTrial => raidTrial is "levelhost" or "levellost" or "levelthree";
        // With three games the third player is dead when the host leaves, and has to come along.
        private static int levelMates => raidTrial == "levelthree" ? 2 : 1;
        private bool levelHeals = true;

        private void UpdateLevelHostTrial()
        {
            if (trioStarted || !session.PartyReady && !guest || !session.HasPage || session.Tracks.Count != levelMates) return;
            trioStarted = homeLeft = true;
            StartCoroutine(Guarded(Nested(ownTrial == "host" ? LevelLeaves() : ownTrial == "guest" ? LevelGoesOn() : LevelThird())));
            StartCoroutine(HomeFault());
            StartCoroutine(LevelHeals());
        }

        private IEnumerator LevelHeals()
        {
            while (true)
            {
                if (player) player.invincible = true;
                if (levelHeals && !guest && session != null && session.Playing && local != null)
                {
                    local.Heal(local.Maximum);
                    foreach (var target in targets.Values) target.Member.Heal(target.Member.Maximum);
                }
                yield return Rest(.3f);
            }
        }

        private bool InLevel(int stage) => session?.Playing == true && session.StageNumber == stage && player && player.Head && Facility.Run != null;
        private static string LevelMap()
        {
            var map = Object.FindFirstObjectByType<Facility>().levelGen.level.layout;
            int sum = 17;
            foreach (var room in map.rooms) sum = unchecked(sum * 31 + room.position.GetHashCode() * 7 + room.rotation.GetHashCode());
            return $"{Facility.Run.GetCurrentLevel().level.RefId} {map.rooms.Count} rooms {sum:X8}";
        }

        // Exercise the same friend exchange on disposable LAN profiles without
        // changing the user's Epic device identity. Never write codes to the log.
        private IEnumerator VerifyScoreboardFriend(ulong peer, string code)
        {
            RaidNeed(code != null, "no friend proof in level one");
            yield return Until(() => session.Resting && session.Tracks.ContainsKey(peer), "missing scoreboard peer", 120);
            yield return Until(() => session.Resting && session.CodeOf(peer) == code, "friend proof missing at scoreboard", 9);
            yield return Until(() => session.Rest == PoseSession.RestStep.Count, "no scoreboard countdown", 90);
            RaidNeed(session.CodeOf(peer) == code, "friend lost before Continue");
            yield return Until(() => InLevel(1) && session.CodeOf(peer) == code, "friend missing in level two", 180);
            RaidPass("verified the same friend at the scoreboard, countdown and level two");
        }

        private IEnumerator LevelLeaves()
        {
            yield return Rest(12);
            campaign.StartOwnTrial();
            yield return Until(() => InLevel(0) && session.Tracks.Count == levelMates, "level 1 never came", 200);
            yield return Await("guest", "level 1", 60);
            if (levelMates == 2) yield return Await("third-guest", "level 1", 60);
            yield return Rest(8);
            foreach (var one in targets.Values) one.RecordHit(Unity.Entities.Entity.Null, 5);
            Tell("hit");
            var security = drones.TrialBeam(player.transform.position);
            if (security)
            {
                yield return Rest(1);
                drones.TrialHold(security);
            }
            Tell("drone", security ? "1" : "0");
            yield return Await("guest", "saw the drone", 60);
            if (security) security.GetComponentInChildren<WeenieModuleSec>().enabled = true;
            int slot = campaign.Doors.TrialGrid(out var wall, out var key);
            if (slot >= 0)
            {
                var card = Items.SpawnItem(key, player.Head.position, Quaternion.identity).GetComponent<Interactable>();
                RaidNeed(campaign.Doors.Swipe(slot, card, session.LocalId), "the alarm's reader refuses the card");
                yield return Until(() => FacilityDoors.TrialLasers(wall) == 0, "the card does not turn off the alarm here", 20);
            }
            Tell("card", slot.ToString());
            yield return Await("guest", "saw the card", 60);
            StandAt(campaign.TrialNext);
            yield return Rest(2);
            ulong peer = raidTrial == "levelhost" ? session.Tracks.Keys.Single() : 0;
            string proof = session.CodeOf(peer);
            campaign.TrialNext.GrindPlayer();
            if (raidTrial == "levelhost") yield return VerifyScoreboardFriend(peer,proof);
            yield return Until(() => InLevel(1) && session.Tracks.Count == levelMates, "level 2 never came", 200);
            RaidPass($"is in level 2, headset {player.Head.position.y - player.transform.position.y:F2} m up, {LevelMap()}");
            yield return Await("guest", "at the place", 90);
            levelHeals = false;
            var other = targets[ulong.Parse(Said("guest", "id"))];
            if (levelMates == 2)
            {
                yield return Await("third-guest", "level 2", 90);
                var third = targets[ulong.Parse(Said("third-guest", "id"))];
                third.Member.Damage(third.Member.Maximum * 3);
                yield return Await("third-guest", "down", 40);
                yield return Rest(65);
                RaidNeed(third.Member.Phase == Life.Down, "the third player bled out");
                RaidPass("sees the third player still down after 65 seconds");
            }
            other.Member.Damage(other.Member.Maximum * .4f);
            Tell("hurt");
            yield return Await("guest", "ready", 90);
            RaidNeed(HasHeir && plan.Heirs.Count == levelMates && plan.Heirs[0] == ulong.Parse(Said("guest", "id")) && plan.Starts == levelMates && LeaveText().StartsWith("The others go on"), "the wrist menu does not say that the others go on: " + LeaveText());
            if (raidTrial != "levellost") LeaveFromWrist();
            else
            {
                // As after a crash: not a word to the others.
                ForgetRoom();
                LostHostGuard.Begin();
                StopSession();
                lostHubAt = clock.ElapsedMilliseconds;
                StartCoroutine(ReturnAfterFailedLoad(false));
            }
            Tell("left");
            for (float end = Time.realtimeSinceStartup + 120; Time.realtimeSinceStartup < end; )
            {
                if (lostHubAt == 0 && session == null && !FLSceneManager.IsLoadingNewScene && FindFirstObjectByType<HubManager>()) break;
                yield return null;
            }
            RaidNeed(lostHubAt == 0 && session == null && !FLSceneManager.IsLoadingNewScene && FindFirstObjectByType<HubManager>(),
                $"did not come to the Hub, waiting={lostHubAt}, session={session != null}, loading={FLSceneManager.IsLoadingNewScene}");
            RaidPass("left the level and is in the Hub");
            yield return Await("guest", "done", 500);
            StartCoroutine(QuitAfterCleanup());
        }

        private IEnumerator LevelGoesOn()
        {
            // Later this one is the host, and must not heal before the health is compared.
            levelHeals = false;
            Tell("id", session.LocalId.ToString());
            yield return Until(() => player && player.Head, "has no player", 30);
            yield return TakePistol();
            yield return Until(() => InLevel(0) && session.Tracks.Count == levelMates, "level 1 never came", 220);
            EnemyPart limb = null;
            yield return Until(() => (limb = FindFirstObjectByType<EnemyPart>()) != null, "sees no enemy", 30);
            var middle = limb.transform.position;
            int walks = player.CharacterController.Motor.CollidableLayers;
            Debug.Log($"[Walk] An enemy's limb is on layer {LayerMask.LayerToName(limb.gameObject.layer)}, this player's body is stopped by it: {(walks >> limb.gameObject.layer & 1) != 0}");
            limb.BluntHit(new BluntHitSummary { position = middle - Vector3.forward * .1f, normal = Vector3.back, relativeVelocity = Vector3.forward * 5, strength = 2, soundClass = MeleeWeapon.BluntSoundClass.Punch });
            float gave = 0;
            for (float until = Time.time + .2f; Time.time < until;) { yield return null; if (limb) gave = Mathf.Max(gave, (limb.transform.position - middle).magnitude); }
            RaidNeed(gave > .05f, $"an enemy that is punched moves only {gave:F3} m");
            RaidPass($"a punch at 5 m/s shows at once, {gave:F2} m");
            int slot = campaign.Doors.TrialGrid(out var wall, out _), lit = FacilityDoors.TrialLasers(wall);
            int hurts = HurtsShown;
            Tell("level 1");
            yield return Await("host", "hit", 90);
            yield return Until(() => HurtsShown > hurts, "is hit without the flash and the sound", 10);
            RaidPass("sees and hears that it is hit");
            yield return Await("host", "drone", 90);
            if (Said("host", "drone") == "1")
            {
                yield return Until(() => drones.TrialBeamSeen, "does not see the drone's laser", 20);
                RaidPass("sees the security drone's laser");
            }
            else Debug.Log("[Raid] NOTE no security drone or door to try here.");
            Tell("saw the drone");
            yield return Await("host", "card", 90);
            RaidNeed(Said("host", "card") == slot.ToString(), $"picked reader {slot}, the host {Said("host", "card")}");
            if (slot >= 0)
            {
                yield return Until(() => FacilityDoors.TrialLasers(wall) == 0, $"{lit} alarm lasers stay on after the card", 20);
                RaidNeed(lit > 0, "the alarm had no lasers before the card");
                RaidPass($"a keycard turned off the alarm here too, {lit} grids");
            }
            else Debug.Log("[Raid] NOTE no alarm with a card reader in this level.");
            Tell("saw the card");
            if (raidTrial == "levelhost") yield return VerifyScoreboardFriend(session.HostId,session.CodeOf(session.HostId));
            yield return Until(() => InLevel(1) && session.Tracks.Count == levelMates, "level 2 never came", 260);
            yield return Rest(5);
            RaidNeed(Pistols() == 1, "came without the pistol");
            // The best filled place far from the start.
            var start = player.transform.position;
            Vector3 best = default;
            int most = 0;
            foreach (var point in FindObjectsByType<LootPoint>(FindObjectsSortMode.None))
            {
                if ((point.transform.position - start).sqrMagnitude < 20 * 20) continue;
                if (!UnityEngine.AI.NavMesh.SamplePosition(point.transform.position, out var near, 2, UnityEngine.AI.NavMesh.AllAreas)) continue;
                int here = LootPlanned(near.position);
                if (here > most) { most = here; best = near.position; }
            }
            RaidNeed(most > 0, "there is no loot in this level");
            player.Teleport(best + Vector3.up * .05f, Vector3.forward);
            yield return Rest(3);
            Tell("at the place");
            yield return Await("host", "hurt", levelMates == 2 ? 180 : 60);
            yield return Until(() => plan is { Raid: false } && plan.Heirs.Contains(session.LocalId) && player.CurrentHealth < player.MaxHealth * .7f, "knows no plan or is not hurt", 60);
            yield return Rest(1);
            string map = LevelMap();
            int score = Facility.Run.GetTotalScore(), level = Facility.Run.currentStage.stage;
            uint options = session.CampaignOptions, rooms = session.RoomEligibility;
            float health = player.CurrentHealth;
            var at = player.transform.position;
            RaidNeed(score > 0, "level 1 gave no points");
            var oldFacility = Singleton<Facility>.I;
            Tell("ready");
            yield return Until(() => takeover != null, "heard nothing of the host leaving", 180);
            float from = Time.realtimeSinceStartup;
            yield return Until(() => InLevel(0) && takeover == null, "the level does not go on", 240);
            float took = Time.realtimeSinceStartup - from;
            if (ForceFallback) RaidNeed(oldFacility != Singleton<Facility>.I, "fallback kept the old scene");
            if (KeepLanMap && !ForceFallback)
                RaidNeed(oldFacility && Singleton<Facility>.I == oldFacility, "facility reloaded during in-place takeover");
            yield return Rest(4);
            float moved = Vector3.ProjectOnPlane(player.transform.position - at, Vector3.up).magnitude;
            Debug.Log($"[Raid] Took over: host {!guest}, leads {leads}, {map} and {LevelMap()}, score {score} and {Facility.Run.GetTotalScore()}, stage {level} and {Facility.Run.currentStage.stage}, " +
                $"options {options:X8} and {session.CampaignOptions:X8}, rooms {rooms:X8} and {session.RoomEligibility:X8}, moved {moved:F1} m, health {health:F0} and {player.CurrentHealth:F0}, loot at the place {most} and {LootPlanned(best)}.");
            RaidNeed(!guest && leads && !session.Raid, "does not lead the room");
            RaidNeed(map == LevelMap() && level == Facility.Run.currentStage.stage && options == session.CampaignOptions && rooms == session.RoomEligibility, "it is not the same level");
            RaidNeed(score == Facility.Run.GetTotalScore(), "the points of level 1 are lost");
            RaidNeed(moved < 4 && Mathf.Abs(player.CurrentHealth - health) < player.MaxHealth * .12f, "is at another place or got well");
            RaidNeed(Pistols() == 1, $"has the pistol {Pistols()} times now");
            RaidNeed(LootPlanned(best) == 0, "the loot at the old place is back");
            int all = LootPlanned(null), enemies = Singleton<AIManager>.I.sosigs.Count(s => s && s.isActiveAndEnabled);
            if (KeepLanMap && !ForceFallback)
                RaidNeed(enemies > 5 && shared.States().Any(s => s.Owner == 0), "missing guards or loose items after the switch");
            RaidNeed(all > 0 && enemies > 0, $"the rest of the level is empty: {all} things, {enemies} enemies");
            RaidPass($"runs level 2 after {took:F0} s, {moved:F1} m from the old place, {all} things and {enemies} enemies left, headset {player.Head.position.y - player.transform.position.y:F2} m up");
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(RecompPaths.PersistentDataPath, "level-goes-on.png"));
            yield return Rest(1);
            if (levelMates == 2)
            {
                yield return Await("third-guest", "follows", 60);
                RaidNeed(session.Tracks.Count == 1 && targets.Values.Single().Member.Phase == Life.Down, "the third player did not stay down");
                var patient = session.Tracks.Keys.Single();
                squad.Wake(patient, session.LocalId, 25);
                RaidNeed(squad.Wake(patient, session.LocalId, 25), "cannot revive after the switch");
                yield return Await("third-guest", "awake", 30);
            }
            levelHeals = true;
            StandAt(campaign.TrialNext);
            yield return Rest(2);
            campaign.TrialNext.GrindPlayer();
            yield return Until(() => InLevel(1), "level 3 never came", 200);
            yield return Rest(3);
            RaidNeed(Facility.Run.currentStage.stage != level && Facility.Run.GetTotalScore() > score, $"stage {Facility.Run.currentStage.stage}, score {Facility.Run.GetTotalScore()}");
            RaidPass($"goes on to level 3 with {Facility.Run.GetTotalScore()} points");
            StandAt(campaign.TrialHome);
            yield return Rest(2);
            campaign.TrialHome.GrindPlayer();
            yield return Until(() => session != null && InHub && !session.CampaignSeed.HasValue && !guest, "did not come to the Hub", 200);
            yield return Rest(5);
            RaidNeed(leads && !ActingHost && Pistols() == 1, $"leads={leads} acting={ActingHost} pistols={Pistols()}");
            RaidPass("is in the Hub with an open room and leads it");
            Tell("done");
            StartCoroutine(QuitAfterCleanup());
        }

        private IEnumerator LevelThird()
        {
            levelHeals = false;
            Tell("id", session.LocalId.ToString());
            yield return Until(() => InLevel(0) && session.Tracks.Count == 2, "level 1 never came", 220);
            Tell("level 1");
            yield return Until(() => InLevel(1) && session.Tracks.Count == 2, "level 2 never came", 260);
            yield return Rest(5);
            string map = LevelMap();
            Tell("level 2");
            yield return Until(() => appliedPhase == Life.Down, "does not go down", 60);
            var priorFacility = Singleton<Facility>.I;
            Tell("down");
            yield return Until(() => takeover != null, "heard nothing of the host leaving", 180);
            yield return Until(() => InLevel(0) && takeover == null && session.Tracks.Count == 1, "does not come along", 240);
            yield return Rest(3);
            RaidNeed(guest && !leads && map == LevelMap() && appliedPhase == Life.Down, $"guest={guest} leads={leads} {map} and {LevelMap()}, {appliedPhase}");
            if (KeepLanMap && !ForceFallback) RaidNeed(priorFacility && priorFacility == Singleton<Facility>.I, "guest facility was reloaded");
            Tell("follows");
            Vector3? lastFoot = null;
            yield return Until(() =>
            {
                if (appliedPhase == Life.Standing && player.CurrentHealth == 1) return true;
                if (BodyFor(session.LocalId) is { Length: 4 } links) lastFoot = At(links[0]);
                return false;
            }, "not revived with 1 HP", 40);
            RaidNeed(lastFoot.HasValue && Vector3.ProjectOnPlane(player.transform.position - lastFoot.Value, Vector3.up).magnitude < .8f,
                $"revival missed the feet at {lastFoot}, stood at {player.transform.position}");
            yield return Until(() => Mathf.Abs(player.Head.position.y - player.transform.position.y - 1.83f) < .05f, "still on the ground after revival", 15);
            RaidPass($"stayed down through the host switch and revived with 1 HP, headset {player.Head.position.y - player.transform.position.y:F2} m up");
            Tell("awake");
            yield return Until(() => session != null && InHub && guest && session.Tracks.Count == 1, "is not in the new host's Hub", 400);
            RaidPass("is in the new host's Hub");
            yield return Await("guest", "done", 60);
            StartCoroutine(QuitAfterCleanup());
        }

        // What the game placed near a spot, whether it lies there already or comes with the opening of a box.
        private static int LootPlanned(Vector3? at)
        {
            var layout = HarmonyLib.AccessTools.Field(typeof(LootPoint), "_currentLayout");
            var item = HarmonyLib.AccessTools.Property(HarmonyLib.AccessTools.Inner(typeof(LootPoint), "LayoutItem"), "LootItem");
            return FindObjectsByType<LootPoint>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(p => at == null || (p.transform.position - at.Value).sqrMagnitude < 2.5f * 2.5f)
                .Sum(p => ((IEnumerable)layout.GetValue(p)).Cast<object>().Count(i => item.GetValue(i, null) is LootItem what && what.ItemDef && !what.ItemDef.name.StartsWith("SecCard")));
        }
    }
}
