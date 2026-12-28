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

        private IEnumerator BestHostFails()
        {
            bool leader = ownTrial == "host";
            yield return Until(() => hop != null, "never moved", 90);
            float from = Time.realtimeSinceStartup;
            if (leader) yield return Until(() => session != null && !guest && hop == null && session.Tracks.Count == 1 && session.HasPage, "did not open the room again", 120);
            else yield return Until(() => guest && session?.HasPage == true && hop == null && session.Tracks.Count == 1, "did not get back into the room", 140);
            RaidPass($"is back in the room {Time.realtimeSinceStartup - from:F0} s after a move that failed");
            yield return Rest(25);
            RaidNeed(hop == null && session != null && session.Tracks.Count == 1 && guest != leader, "the room moved again");
            RaidPass("stays there");
            Tell("done");
            yield return Await(leader ? "guest" : "host", "done", 60);
            StartCoroutine(QuitAfterCleanup());
        }

        private IEnumerator BestHostLeader()
        {
            friendlyFire.Value = false;
            LevelExtras.Guns.Value = true;
            RunSquads.Others.Value = 37;
            yield return Until(() => player && player.Head, "has no player", 30);
            var at = player.Head.position;
            RaidNeed(!guest, "is not the host");
            yield return Until(() => hop != null, "never moved", 90);
            float from = Time.realtimeSinceStartup;
            yield return Until(() => guest && session?.HasPage == true && session.MayPull && hop == null && player && player.Head, "is not in the other PC's room as its leader", 60);
            var moved = player.Head.position - at;
            RaidNeed(new Vector2(moved.x, moved.z).magnitude < 1.5f, $"was moved {moved}");
            RaidPass($"leads the room on the other PC after {Time.realtimeSinceStartup - from:F1} s, still in place, head {player.Head.position.y - player.transform.position.y:F2} m up. {HostText()}");
            yield return Await("guest", "settings", 60);
            campaign.PullServerTrial(4242);
            yield return Until(() => session?.Playing == true && player && session.Tracks.Count == 1, "the level never came", 150);
            RaidNeed(guest && session.MayPull, "does not lead in the level");
            yield return Until(() => enemies != null && session.Enemies.Count > 0, "sees no enemies", 60);
            RaidPass($"started a level on the other PC, sees {session.Enemies.Count} enemies, friendly fire {session.HostFriendlyFire}, gun rooms {LevelExtras.BetterGuns}");
            RaidNeed(session.HostFriendlyFire == false && LevelExtras.BetterGuns, "the leader's settings do not count");
            Tell("in level");
            yield return Until(() => session == null, "did not hear that the host left", 60);
            yield return Until(() => session != null && !guest && hop == null && InHub, "did not open the own room again", 120);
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
            yield return Until(() => ActingHost && session.LeaderHere && hop == null, "does not run the leader's room", 60);
            RaidPass("runs the leader's room. " + HostText());
            yield return Until(() => RunSquads.Others.Value == 37, "does not go by the leader's settings", 20);
            RaidNeed(!friendlyFire.Value && LevelExtras.Guns.Value && !Config.SaveOnConfigSet, "took only some settings");
            RaidNeed(!System.IO.File.ReadAllText(Config.ConfigFilePath).Contains("Additional squads = 37"), "wrote the leader's settings to the own file");
            // Its own lever does nothing.
            CampaignTravel.Notice = null;
            campaign.PullServerTrial(1);
            yield return Rest(1);
            RaidNeed(!campaign.Counting && CampaignTravel.Notice?.Contains("leads this room") == true, "the own lever works: " + CampaignTravel.Notice);
            RaidPass("goes by the leader's settings and leaves the levers to the leader");
            Tell("settings");
            yield return Until(() => session?.Playing == true && player, "the level never came", 150);
            RaidPass("runs the level that the leader started");
            yield return Await("host", "in level", 120);
            yield return Rest(5);
            LeaveFromWrist();
            yield return Until(() => session == null && lostHubAt == 0 && !FLSceneManager.IsLoadingNewScene && FindFirstObjectByType<HubManager>(), "did not get to the Hub", 90);
            yield return Until(() => RunSquads.Others.Value == 81, "did not get the own settings back", 15);
            RaidNeed(friendlyFire.Value == fire && LevelExtras.Guns.Value == guns && Config.SaveOnConfigSet == saves, $"lost own settings: fire {fire} {friendlyFire.Value}, guns {guns} {LevelExtras.Guns.Value}, saves {saves} {Config.SaveOnConfigSet}");
            RaidPass("left the level and has the own settings back");
            yield return Await("host", "done", 120);
            StartCoroutine(QuitAfterCleanup());
        }
    }
}
