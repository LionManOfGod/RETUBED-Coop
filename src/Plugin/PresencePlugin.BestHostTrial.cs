using System.Collections;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // The guest's PC is said to be much faster. The room has to move there, and the player who opened it keeps the levers
    // and the settings. Then the new host leaves a level, and the room goes back. In the other trial the new host cannot open it.
    public sealed partial class PresencePlugin
    {
        private static bool BestHostTrial => raidTrial?.StartsWith("besthost") == true;
        private bool TrialShut => raidTrial == "besthostfail" && ownTrial == "guest";

        private void UpdateBestHostTrial()
        {
            if (trioStarted || !session.PartyReady && !guest || !session.HasPage || session.Tracks.Count != 1) return;
            trioStarted = homeLeft = true;
            StartCoroutine(Guarded(Nested(raidTrial == "besthostfail" ? BestHostFails() : ownTrial == "host" ? BestHostLeader() : BestHostRunner())));
            StartCoroutine(HomeFault());
        }

        private void CheckMovedKit()
        {
            var actual = Facility.Run.config.GetLoadout();
            RaidNeed(actual && (actual.name == "FLoadout_0_Scavenger") == (ownTrial == "guest"), "received another player's kit");
            RaidPass("kept local kit " + actual.name);
        }

        private IEnumerator BestHostFails()
        {
            bool leader = ownTrial == "host";
            if (leader) yield return PullHere();
            yield return Until(() => hop != null, "never moved", 90);
            float from = Time.realtimeSinceStartup;
            if (leader) yield return Until(() => session != null && !guest && hop == null && session.Tracks.Count == 1 && session.HasPage, "did not open the room again", 120);
            else yield return Until(() => guest && session?.HasPage == true && hop == null && session.Tracks.Count == 1, "did not get back into the room", 140);
            RaidPass($"is back in the room {Time.realtimeSinceStartup - from:F0} s after a move that failed");
            yield return Until(() => session?.Playing == true && session.Tracks.Count == 1 && player && player.Head, "the level never came", 150);
            CheckMovedKit();
            RaidNeed(guest != leader, "another PC runs it");
            RaidPass($"is in the level anyway, headset {player.Head.position.y - player.transform.position.y:F2} m up");
            Tell("done");
            yield return Await(leader ? "guest" : "host", "done", 60);
            StartCoroutine(QuitAfterCleanup());
        }

        // The lever of a campaign, once the other PC is measured.
        private IEnumerator PullHere()
        {
            yield return Until(() => session != null && !guest && session.PartyReady && BetterHost(clock.ElapsedMilliseconds, out _) != 0, "the other PC is never found better", 90);
            campaign.OpenLeaderTrial();
            yield return Rest(6);
            RaidNeed(hop == null && session.MovingTo == 0 && !guest, "the room moved while everybody stood in the Hub");
            campaign.PullServerTrial(4242);
            RaidNeed(session.MovingTo != 0 && !campaign.Counting, "the lever did not move the room");
        }

        private IEnumerator BestHostLeader()
        {
            friendlyFire.Value = false;
            LevelExtras.Guns.Value = true;
            RunSquads.Others.Value = 37;
            yield return Until(() => player && player.Head, "has no player", 30);
            RaidNeed(!guest, "is not the host");
            yield return PullHere();
            float from = Time.realtimeSinceStartup;
            yield return Until(() => guest && session?.CampaignSeed.HasValue == true, "the level does not start on the other PC", 60);
            float moved = Time.realtimeSinceStartup - from;
            yield return Until(() => session?.Playing == true && player && player.Head && session.Tracks.Count == 1, "the level never came", 150);
            CheckMovedKit();
            RaidPass($"went along: the level started {moved:F0} s after the lever, on the other PC, headset {player.Head.position.y - player.transform.position.y:F2} m up");
            RaidNeed(guest && session.MayPull, "does not lead in the level");
            yield return Until(() => enemies != null && session.Enemies.Count > 0, "sees no enemies", 60);
            RaidPass($"started a level on the other PC, sees {session.Enemies.Count} enemies, friendly fire {session.HostFriendlyFire}, gun rooms {LevelExtras.BetterGuns}");
            RaidNeed(session.HostFriendlyFire == false && LevelExtras.BetterGuns, "the leader's settings do not count");
            var run = Facility.Run;
            var seed = session.CampaignSeed;
            Tell("in level");
            yield return Until(() => session == null, "did not hear that the host left", 60);
            yield return Until(() => session?.Playing == true && !guest && hop == null && !InHub, "did not resume the level as host", 120);
            RaidNeed(ReferenceEquals(run, Facility.Run) && seed == session.CampaignSeed, "replaced the running facility");
            RaidNeed(friendlyFire.Value == false && RunSquads.Others.Value == 37 && !ActingHost, "is not a normal host again");
            RaidPass("has the room on the own PC again after the other one left");
            Tell("done");
            yield return Rest(2);
            StartCoroutine(QuitAfterCleanup());
        }

        private IEnumerator BestHostRunner()
        {
            RunSquads.Others.Value = 81;
            bool fire = friendlyFire.Value, guns = LevelExtras.Guns.Value, saves = Config.SaveOnConfigSet;
            yield return Until(() => hop != null, "never moved", 90);
            yield return Until(() => ActingHost && session.Playing && player && player.Head, "the level never came", 200);
            CheckMovedKit();
            RaidPass($"runs the level that the leader started, headset {player.Head.position.y - player.transform.position.y:F2} m up. " + HostText());
            RaidNeed(RunSquads.Others.Value == 37 && !friendlyFire.Value && LevelExtras.Guns.Value && !Config.SaveOnConfigSet, "does not go by the leader's settings");
            RaidNeed(!System.IO.File.ReadAllText(Config.ConfigFilePath).Contains("Additional squads = 37"), "wrote the leader's settings to the own file");
            RaidPass("goes by the leader's settings");
            yield return Await("host", "in level", 120);
            yield return new WaitForSeconds(8);
            LeaveFromWrist();
            yield return Until(() => session == null && lostHubAt == 0 && !FLSceneManager.IsLoadingNewScene && FindFirstObjectByType<HubManager>(), "did not get to the Hub", 90);
            yield return Until(() => RunSquads.Others.Value == 81, "did not get the own settings back", 15);
            RaidNeed(friendlyFire.Value == fire && LevelExtras.Guns.Value == guns && Config.SaveOnConfigSet == saves, $"lost own settings: fire {fire} {friendlyFire.Value}, guns {guns} {LevelExtras.Guns.Value}, saves {saves} {Config.SaveOnConfigSet}");
            RaidPass("left the level and has the own settings back");
            yield return Await("host", "done", 155);
            StartCoroutine(QuitAfterCleanup());
        }
    }
}
