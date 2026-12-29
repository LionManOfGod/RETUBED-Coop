using System.Collections;
using System.Linq;
using Footlong;
using PortTest;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Three games: a server that nobody plays and two players. They call a level off, start one, go on to the next, die,
        // go to a range and back, die in a raid, and leave a level that ends without them. Then the room opens anew.
        private void UpdateServerTrial()
        {
            if (trioStarted || !guest || !InHub || session.Tracks.Count != 2) return;
            trioStarted = true;
            StartCoroutine(Guarded(Nested(ServerGuest(ownTrial == "guest"))));
            StartCoroutine(HomeFault());
        }

        private void StartServerTrial()
        {
            if (trioStarted || !serverFree) return;
            trioStarted = homeLeft = true;
            Config.SaveOnConfigSet = false;
            serverName.Value = "Test server";
            RunSquads.TrialOdds(0, 0);
            StartCoroutine(Guarded(Nested(ServerHost())));
            StartCoroutine(HomeFault());
        }

        private bool ServerFull => InHub && session.PartyReady && targets.Count == 2 && targets.Values.All(t => t.Member.Connected);
        private IEnumerator ServerKills(string what)
        {
            foreach (string role in new[] { "guest", "third-guest" }) yield return Await(role, what, 150);
            RaidNeed(local.Phase == Life.Out && local.Health == 0, $"the server's player is {local.Phase} with {local.Health}");
            RaidNeed(!fallen.ContainsKey(session.LocalId), "the server's player lies about");
            foreach (var target in targets.Values) target.Member.Damage(target.Member.Maximum * 2);
        }

        private IEnumerator ServerHost()
        {
            yield return Rest(3);
            Debug.Log($"[Trio] server begins in {UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}, Hub={(bool)FindFirstObjectByType<HubManager>()}");
            RaidNeed(NoHeadset && serverPanel?.Shown == true, "the server window is not drawn");
            serverPanel.Press("name");
            serverName.Value = "";
            foreach (char c in "My<serverx\b\r") serverPanel.Letter(c);
            RaidNeed(serverName.Value == "Myserver" && !serverPanel.Typing, "the name is " + serverName.Value);
            HostMods.Pretended = new PoseSession.ModEntry("test.lab.mod", "1.2.0", "Lab mod");
            serverMods.Value = false;
            serverLevel.Value = ServerLevel.Easy;
            foreach (string page in new[] { "", "rules", "mods" })
            {
                if (page != "") serverPanel.Press(page);
                yield return Rest(1);
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(RecompPaths.PersistentDataPath, $"server-off{page}.png"));
                yield return Rest(1);
                if (page == "rules") { serverPanel.Press("level"); serverPanel.Press("level"); }
                if (page != "") serverPanel.Press(page + " back");
            }
            RaidNeed(serverPage == 0 && serverLevel.Value == ServerLevel.Hard, "the pages do not work");
            ServerPanel.AnyFocus = true;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            Debug.Log($"[Trio] mouse={mouse != null} focus={Application.isFocused} button at {serverPanel.At("run")} of {Screen.width}x{Screen.height}");
            if (mouse != null)
            {
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState { position = serverPanel.At("run") });
                yield return Rest(.3f);
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState { position = serverPanel.At("run"), buttons = 1 });
                yield return Rest(.3f);
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState { position = serverPanel.At("run") });
                yield return Rest(.3f);
            }
            if (serving) RaidPass("was started with the mouse"); else { Debug.Log("[Trio] the click did nothing"); serverPanel.Press("run"); }
            StopServer();
            serverAuto.Value = true;
            serverOffered = false;
            yield return Until(() => serving, "does not start by itself", 20);
            RaidPass("starts by itself");
            yield return Until(() => session != null && InHub && player, "opened no room", 60);
            RaidPass("opened a room by itself");
            yield return Rest(3);
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(RecompPaths.PersistentDataPath, "server-on.png"));
            yield return Until(() => ServerFull, "the players never came", 200);
            RaidNeed(session.People == 2 && session.Seats == PoseSession.MaxPeers && local.Phase == Life.Standing, "counts itself");
            // The short trial: only what happens without the server's mods.
            if (raidTrial == "servermods") goto Mods;
            foreach (int stage in new[] { 0, 1 })
            {
                yield return Until(() => session?.Playing == true && session.StageNumber == stage && player && local != null, "never came to level " + stage, 200);
                yield return Rest(8);
                RaidNeed(local.Phase == Life.Out && !session.Returning, "the server's player counts in level " + stage);
                RaidPass($"runs level {stage} without a player");
                Tell("level " + stage);
            }
            yield return ServerKills("may die");
            yield return Until(() => session == null || session.Returning, "the run goes on without anybody", 20);
            yield return Until(() => ServerFull, "the room is not open after a run", 200);
            RaidPass("came back to the Hub after everybody was down");
            Tell("home 1");
            yield return Until(() => session?.Sandbox == true && session.Playing, "never came to the range", 200);
            yield return Until(() => ServerFull, "the room is not open after the range", 200);
            RaidPass("came back from the range");
            Tell("home 2");
            yield return Until(() => session?.Raid == true && session.Playing && player && local != null && targets.Count == 2, "never came to the raid", 200);
            yield return Rest(6);
            yield return ServerKills("may die in raid");
            yield return Until(() => ServerFull, "the room is not open after the raid", 200);
            RaidPass("came back from the raid");
            Mods:
            if (raidTrial == "servermods") { yield return Await("guest", "knows mods", 150); yield return Await("third-guest", "knows mods", 150); }
            RaidNeed(Singleton<DifficultyManager>.I.GetCurrentDifficulty().playerDamageReceived == DifficultyManager.Damage.Full, "the difficulty is not hard");
            serverMods.Value = true;
            Tell("home 3");
            yield return Until(() => session?.Playing == true && player, "never came to the last level", 200);
            foreach (string role in new[] { "guest", "third-guest" }) yield return Await(role, "gone", 200);
            float from = Time.realtimeSinceStartup;
            yield return Until(() => InHub && player && session.HasPage, "does not leave the empty level", 180);
            RaidPass($"left the empty level and has an open room again after {Time.realtimeSinceStartup - from:F0} s");
            var old = session;
            StopSession();
            yield return Until(() => session != null && session != old && InHub, "does not open another room", 60);
            RaidPass("opened a new room after the old one was lost");
            StopServer();
            yield return Until(() => session == null, "does not stop", 20);
            yield return Rest(20);
            RaidNeed(session == null && discovery == null && !Camera.allCameras.Any(c => c == player?.Head.GetComponentInChildren<Camera>() && c.cullingMask == 0), "the server came back");
            RaidPass("stopped and stays closed");
            StartCoroutine(QuitAfterCleanup());
        }

        private void ServerHidden(string where)
        {
            ulong server = session.HostId;
            RaidNeed(session.Server && server != 0 && session.IsServer(server) && session.Tracks.ContainsKey(server), "does not know the server in " + where);
            RaidNeed(!avatars.ContainsKey(server) && !viewsByPlayer.ContainsKey(server) && !fallen.ContainsKey(server), "sees the server in " + where);
            RaidNeed(session.People == 2 && avatars.Count == 1, $"counts {session.People} players and sees {avatars.Count} in {where}");
        }

        private IEnumerator ServerHome(bool first, string which)
        {
            yield return Await("host", which, 200);
            yield return Until(() => InHub && player && session.Tracks.Count == 2 && session.Server && avatars.Count == 1, "is not in the server's Hub", 60);
            yield return Rest(5);
            ServerHidden("the Hub");
            Tell("ready " + which);
            yield return Await(first ? "third-guest" : "guest", "ready " + which);
        }

        private IEnumerator ServerGuest(bool first)
        {
            string other = first ? "third-guest" : "guest";
            Tell("here", session.LocalId.ToString());
            yield return Await(other, "here", 150);
            yield return Until(() => session.Server && player && avatars.Count == 1, "never heard that it is a server");
            yield return Rest(10);
            ServerHidden("the Hub");
            RaidPass("joined a server and sees only the other player");
            RaidNeed(session.HostMods.Any(m => m.Id == "test.lab.mod" && m.Version == "1.2.0" && m.Name == "Lab mod") && !session.ModsNeeded && message.EndsWith("modded"), $"does not hear of the mods: {session.HostMods.Count}, {message}");
            RaidNeed(session.Difficulty is byte hard && (hard & 3) == (int)DifficultyManager.Damage.Full, "plays with difficulty " + session.Difficulty);
            RaidPass("hears of the server's mods and difficulty");
            // Only this one has the mod that the server asks for later.
            if (first) HostMods.Pretended = new PoseSession.ModEntry("test.lab.mod", "1.2.0", "Lab mod");
            Tell("knows mods");
            if (raidTrial == "servermods") goto Mods;
            if (first)
            {
                campaign.PullServerTrial(-2000510018);
                yield return Until(() => session.LevelIn(clock.ElapsedMilliseconds) > 0, "the lever starts no countdown", 10);
                Tell("counts");
                yield return Await(other, "called off");
                yield return Rest(2);
                campaign.PullServerTrial(-2000510018);
            }
            else
            {
                yield return Await(other, "counts");
                yield return Rest(4);
                campaign.PullServerTrial(5);
                yield return Until(() => session.LevelIn(clock.ElapsedMilliseconds) == 0, "a second pull does not call it off", 4);
                yield return Rest(1);
                RaidNeed(InHub, "the level started anyway");
                RaidPass("called the level off");
                Tell("called off");
            }
            yield return Until(() => session?.Playing == true && player, "the level never came", 200);
            RaidNeed(Facility.Run.seed == -2000510018, "it is another level: " + Facility.Run.seed);
            yield return Await("host", "level 0", 60);
            yield return Rest(3);
            ServerHidden("the level");
            RaidNeed(appliedPhase == Life.Standing, "is " + appliedPhase);
            RaidPass("plays the level that the lever was pulled for");
            Tell("in level");
            yield return Await(other, "in level");
            if (first) { StandAt(campaign.TrialNext); yield return Rest(2); campaign.TrialNext.GrindPlayer(); }
            yield return Until(() => rest != null && rest.Settled && rest.Markers.Count == 1, "does not see the other player at the scoreboard", 120);
            yield return Rest(4);
            RaidNeed(rest.Markers.Count == 1 && rest.Copies.Count == 1 && !rest.Markers.ContainsKey(session.HostId) && !rest.Copies.ContainsKey(session.HostId), $"sees {rest.Markers.Count} players and {rest.Copies.Count} boards");
            Tell("rests");
            yield return Await(other, "rests");
            if (!first) rest.Score.ButtonContinue();
            yield return Until(() => rest == null || session.CountdownLeft(clock.ElapsedMilliseconds) > 0, "Continue does nothing", 10);
            RaidPass("went on from the scoreboard");
            yield return Until(() => session?.Playing == true && session.StageNumber == 1 && player, "the next level never came", 200);
            yield return Await("host", "level 1", 60);
            Tell("may die");
            yield return ServerHome(first, "home 1");
            RaidPass("is back in the Hub after everybody was down");
            if (!first) Debug.Log("[Trio] range " + campaign.PullRangeTrial());
            yield return Until(() => session?.Sandbox == true && session.Playing && player, "the range never came", 200);
            yield return Rest(6);
            ServerHidden("the range");
            Tell("at range");
            yield return Await(other, "at range");
            if (first) session.PullExit(clock.ElapsedMilliseconds, true);
            yield return ServerHome(first, "home 2");
            RaidPass("went to a range and back");
            raidKind.Value = RaidKind.Online;
            RaidNeed(RaidProblem() != null, "a server looks for players");
            raidKind.Value = RaidKind.Room;
            raidSquads = PoseSession.RaidSquads.Alone;
            raidBots.Value = false;
            RaidNeed(RaidProblem() == null, "the raid lever does not work: " + RaidProblem());
            if (first) StartRaid();
            yield return Until(() => session?.Raid == true && session.Playing && player, "the raid never came", 200);
            yield return Rest(8);
            ulong foe = session.Tracks.Keys.First(id => id != session.HostId);
            RaidNeed(!session.Teammate(foe) && session.OwnSquad == (session.LocalId < foe ? 1 : 2), $"is in squad {session.OwnSquad} against {session.SquadOf(foe)}");
            RaidNeed(!avatars.ContainsKey(session.HostId), "sees the server in the raid");
            RaidPass("is in a raid as squad " + session.OwnSquad);
            Tell("may die in raid");
            Mods:
            homeLeft = true;
            yield return Await("host", "home 3", 200);
            if (first)
            {
                yield return Await(other, "gone", 200);
                yield return Until(() => InHub && player && session.ModsNeeded && session.Tracks.Count == 1, "is not alone with the server", 60);
                yield return Rest(5);
                campaign.PullServerTrial(-2000510018);
                yield return Until(() => session?.Playing == true && player, "the last level never came", 200);
                yield return Rest(6);
                HostMods.Pretended = null;
            }
            yield return Until(() => session == null, "stays without the mod", 60);
            RaidNeed(lacking.Count == 1 && message == LackingText && message.Contains("Lab mod 1.2.0"), "says " + message);
            RaidPass("may not stay without the server's mod");
            Tell("gone");
            yield return Until(() => lostHubAt == 0 && !FLSceneManager.IsLoadingNewScene && FindFirstObjectByType<HubManager>(), "did not get to the Hub", 90);
            RaidPass("left the server's level");
            if (first)
            {
                lacking = new System.Collections.Generic.List<PoseSession.ModEntry> { new PoseSession.ModEntry("flickpull.retubed", "1.3.0", "Flick Pull") };
                yield return Until(() => roomPage?.Page && roomPage.Offer != null, "offers no mods", 60);
                roomPage.Buttons["yes"].DebugClick();
                yield return Until(() => fetch != null && fetch.Now != ModFetch.Step.Looking, "never found the list", 60);
                RaidNeed(fetch.Now == ModFetch.Step.Asking && fetch.Items.Count == 1, "cannot get the mod: " + fetch.Why);
                string home = System.IO.Path.Combine(BepInEx.Paths.PluginPath, "flickpull.retubed");
                RaidNeed(!System.IO.Directory.Exists(home), "got the mod without asking");
                roomPage.Buttons["yes"].DebugClick();
                yield return Until(() => fetch.Now != ModFetch.Step.Getting, "never got the mod", 120);
                RaidNeed(fetch.Now == ModFetch.Step.Done && System.IO.Directory.GetFiles(home, "*.dll", System.IO.SearchOption.AllDirectories).Length > 0, "has no mod: " + fetch.Why);
                System.IO.Directory.Delete(home, true);
                RaidPass("gets the mod that the server needs");
            }
            StartCoroutine(QuitAfterCleanup());
        }
    }
}
