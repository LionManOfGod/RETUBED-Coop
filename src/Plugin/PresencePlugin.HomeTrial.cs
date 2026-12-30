using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Footlong;
using Footlong.SharedUI;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private bool homeLeft;
        private Transform homeParent, homeOpen;
        private void HomeMenuBack()
        {
            if (homeOpen && homeParent) homeOpen.SetParent(homeParent, true);
            homeOpen = homeParent = null;
        }
        private const string HomeOther = "guest";

        // Both are down in the Hub at once and come out of a spawner. The guest leaves from the wrist menu, joins again from
        // its room list, does the same in a level, and then the host leaves the level.
        private void UpdateHomeTrial()
        {
            if (trioStarted || !session.PartyReady && !guest || !session.HasPage || session.Tracks.Count != 1) return;
            trioStarted = true;
            StartCoroutine(Guarded(Nested(raidTrial == "homesgrind" ? GrindAll2() : raidTrial == "homeschute" ? guest ? ChuteGuest() : ChuteHost() : guest ? HomeGuest() : HomeHost())));
            StartCoroutine(HomeFault());
        }

        // Without a room nothing else would notice a fault.
        private IEnumerator HomeFault()
        {
            while (soundFault == null) yield return null;
            Debug.LogError("[Trio] FAILED home trial: " + soundFault);
            Application.Quit(1);
        }

        private bool HomeReady => InHub && session.Tracks.Count == 1 && player && player.Head;

        private IEnumerator HomeFall(string other)
        {
            Tell("here", session.LocalId.ToString());
            yield return Await(other, "here", 150);
            yield return Rest(10);
            ulong them = session.Tracks.Keys.Single();
            // Whoever holds a trigger while falling has to let go first.
            TrialHold = true;
            Tell("holding");
            yield return Await(other, "holding");
            if (!guest) { local.Damage(local.Maximum * 2); targets[them].Member.Damage(targets[them].Member.Maximum * 2); }
            yield return Until(() => appliedPhase == Life.Down, "did not go down");
            yield return Rest(5);
            RaidNeed(appliedPhase == Life.Down && Respawns == 0, "the trigger that was pulled in the fall counted");
            RaidNeed(respawnNote && respawnNote.enabled && respawnNote.text.Contains("Hold a trigger"), "nothing says how to respawn");
            Tell("fell");
            yield return Await(other, "fell");
            TrialHold = false;
            yield return Rest(.5f);
            TrialHold = true;
            yield return Rest(2);
            TrialHold = false;
            yield return Rest(2);
            RaidNeed(appliedPhase == Life.Down && Respawns == 0, "two seconds were enough");
            var was = player.Head.position;
            int shown = ArrivalsShown;
            Tell("short");
            yield return Await(other, "short");
            TrialHold = true;
            float from = Time.realtimeSinceStartup;
            yield return Until(() => Respawns == 1, "did not respawn", 8);
            float took = Time.realtimeSinceStartup - from;
            TrialHold = false;
            RaidNeed(took > 2.9f && took < 4.5f, $"it took {took:F1} s");
            yield return Until(() => appliedPhase == Life.Standing && !Spawners().Any(m => m.ExtrudingPlayer), "is still down");
            yield return Rest(4);
            RaidNeed(player.CurrentHealth >= player.MaxHealth - .5f && appliedPhase == Life.Standing, $"has {player.CurrentHealth} health");
            RaidNeed(!LastSpawner.Contains("Foremeat") && !LastSpawner.Contains("Onboarding") && NavMeshNear(player.transform.position), "came out where nobody can stand");
            yield return Until(() => ArrivalsShown > shown, "did not see the other one come out", 10);
            RaidPass($"respawned at {LastSpawner} after {took:F1} s, one of {SpawnersSeen} spawners, {(player.Head.position - was).magnitude:F0} m away, and saw the other one come out");
            Tell("up");
            foreach (var machine in SosigExtruder.All.Where(m => m && m.isActiveAndEnabled))
            {
                var path = new UnityEngine.AI.NavMeshPath();
                bool Near(Vector3 at, out Vector3 spot) { bool ok = UnityEngine.AI.NavMesh.SamplePosition(at, out var hit, 4, -1); spot = hit.position; return ok; }
                bool way = Near(machine.transform.position, out var a) && Near(FindFirstObjectByType<HubManager>().mainExtruder.transform.position, out var b) && UnityEngine.AI.NavMesh.CalculatePath(a, b, -1, path);
                var hub = FindFirstObjectByType<HubManager>();
                if (machine == hub.onBoardingLargeRoomExtruder) { var door = WayOut(machine, hub); Debug.Log($"[Trio] the way out is {door} at {(door ? door.transform.position : default):F0} locked={(door ? door.IsLocked : (bool?)null)} open={(door ? door.IsOpen : (bool?)null)}"); }
                Debug.Log($"[Trio] spawner {machine.name} {machine.transform.position:F0} shut={Shut(machine)} way={way} {path.status}");
                StashPanel.Capture(machine.transform.position + Vector3.up * 9 + machine.transform.forward * 5, machine.transform, "spawner-" + machine.name + ".png", ~0, 1, 90);
            }
            yield return Await(other, "up");
        }

        private static bool NavMeshNear(Vector3 at) => Physics.Raycast(at + Vector3.up, Vector3.down, 4, ~0, QueryTriggerInteraction.Ignore);

        // The wrist menu, open in front of the eyes.
        private IEnumerator HomeMenu(string picture)
        {
            var menu = FindFirstObjectByType<WristMenuManager>(FindObjectsInactive.Include);
            var open = (GameObject)AccessTools.Field(typeof(WristMenuManager), "wristMenuOpen").GetValue(menu);
            menu.enabled = false;
            if (homeParent == null) homeParent = open.transform.parent;
            homeOpen = open.transform;
            open.transform.SetParent(null, true);
            open.transform.localScale = Vector3.one;
            open.transform.SetPositionAndRotation(player ? player.Head.position + Vector3.up * 1.2f : Singleton<Player>.I.Head.position + Vector3.up * 1.2f, Quaternion.identity);
            open.SetActive(true);
            yield return Rest(1);
            VoicePage.TrialNext = true;
            WristTab tab = session != null ? voicePage : (WristTab)roomPage;
            RaidNeed(tab?.Page, "there is no Co-op tab");
            if (!tab.Open) tab.Handler.GetComponentsInChildren<WristMenuStateButton>(true).First(b => b.name == "Co-op voice tab").GetComponent<ReactiveButton>().DebugClick();
            yield return Rest(1);
            RaidNeed(tab.Open, "the Co-op tab does not open");
            tab.Draw();
            StashPanel.Capture(tab.Page.transform.position - tab.Page.transform.forward * .33f, tab.Page.transform, picture);
        }

        private bool trialDescribes;
        private bool Wrist(int index) => roomPage.Buttons.TryGetValue("hub" + index, out var button) && button.gameObject.activeSelf;

        // Presses a button on the wrist, or none, and compares the wrist menu with the Hub's screen.
        private IEnumerator Both(int index, string picture = null)
        {
            if (index >= 0)
            {
                RaidNeed(Wrist(index), $"the wrist has no button {index}");
                roomPage.Click(index);
            }
            yield return Rest(.35f);
            roomPage.Draw();
            string differs = roomPage.Differs();
            RaidNeed(differs == null, $"after button {index} the wrist menu differs: {differs}");
            if (picture == null) yield break;
            picture = picture.Replace(".png", "");
            StashPanel.Capture(roomPage.Page.transform.position - roomPage.Page.transform.forward * .33f, roomPage.Page.transform, "both-" + picture + "-wrist.png", sharp: 2);
            StashPanel.Capture(station.Panel.position - station.Panel.forward * 1.15f, station.Panel, "both-" + picture + "-hub.png", sharp: 2);
        }

        private IEnumerator HomeLeave(string picture)
        {
            yield return HomeMenu(picture);
            voicePage.Buttons["leave"].DebugClick();
            yield return Rest(1);
            RaidNeed(session != null && !leaveAsked, "one press was enough");
            voicePage.Draw();
            StashPanel.Capture(voicePage.Page.transform.position - voicePage.Page.transform.forward * .33f, voicePage.Page.transform, "sure-" + picture);
            homeLeft = true;
            voicePage.Buttons["leave"].DebugClick();
            HomeMenuBack();
            yield return Until(() => session == null, "did not leave", 10);
        }

        private IEnumerator HomeJoin(string picture)
        {
            yield return Until(() => roomPage?.Page && station != null && station.Visible && Singleton<Player>.I, "there is no room list", 60);
            TrialRooms = Enumerable.Range(0, 6).Select(i => new RoomBrowser.Room { Name = i == 1 ? "Lion's room" : "Room <b>" + i, Address = IPAddress.Loopback, Selector = 123456, Players = i == 2 ? PoseSession.MaxPeers + 1 : 1, Version = i == 4 ? "" : i == 3 ? "0.52.0" : RoomBrowser.OwnVersion, Lobby = "trial" + i, About = i % 2 == 1 ? "Raids tonight, beginners welcome. Bring a flashlight and share your ammo with the squad." : "", Other = i == 3 ? "Other Multiplayer version" : null,
                Compatible = i != 3, Place = i == 1 ? "In a run" : "In the Hub", Friend = i == 1 }).ToList();
            yield return Rest(6); // The host lets the old player go.
            yield return HomeMenu(picture);
            Config.SaveOnConfigSet = false;
            bool auto = customClothes.Value;
            yield return Both(HubStation.Settings);
            yield return Both(HubStation.AllowClothes);
            RaidNeed(customClothes.Value != auto && Clothes.Auto != auto, "the clothes switch does nothing");
            yield return Both(HubStation.AllowClothes);
            RaidNeed(customClothes.Value == auto, "the clothes switch does not go back");
            yield return Both(HubStation.SettingsBack);
            yield return Both(HubStation.Join, "list-" + picture);
            RaidNeed(Wrist(HubStation.FirstRoom + 3) && Wrist(HubStation.Older), "the list is wrong");
            yield return Both(HubStation.Older);
            RaidNeed(Wrist(HubStation.FirstRoom + 1) && !Wrist(HubStation.FirstRoom + 2), "the second page is wrong");
            yield return Both(HubStation.Newer);
            foreach (int closed in new[] { HubStation.FirstRoom + 2, HubStation.FirstRoom + 3 })
            {
                yield return Both(closed);
                RaidNeed(Wrist(HubStation.RoomJoin) && !Wrist(HubStation.FirstRoom + 1), "the room's page does not open");
                yield return Both(HubStation.RoomJoin);
                RaidNeed(session == null && discovery == null, "joined a closed room");
                yield return Both(HubStation.RoomClose);
                RaidNeed(!Wrist(HubStation.RoomJoin) && Wrist(HubStation.FirstRoom + 1), "the X does not go back");
            }
            yield return Both(HubStation.FirstRoom + 1, "details-" + picture);
            roomPage.Click(HubStation.RoomJoin);
            HomeMenuBack();
            yield return Until(() => session != null || discovery != null, "the list joins nothing", 10);
        }

        private IEnumerator HomeGuest()
        {
            yield return HomeFall("host");
            yield return Until(() => session != null && session.Tracks.Keys.Any(Clothes.Has), "the host's outfit does not come", 20);
            yield return HomeLeave("wrist-hub.png");
            RaidPass("left the room in the Hub from the wrist menu");
            Tell("left");
            yield return Await("host", "alone");
            yield return HomeJoin("wrist-rooms.png");
            yield return Until(() => HomeReady, "is not back in the room", 40);
            RaidPass("joined the room from the wrist menu's list");
            Tell("back");
            yield return Until(() => session?.Playing == true && player, "the level never came", 150);
            yield return Rest(5);
            yield return HomeLeave("wrist-level.png");
            Tell("leaves");
            yield return Until(() => lostHubAt == 0 && !FLSceneManager.IsLoadingNewScene && FindFirstObjectByType<HubManager>(), "did not get to the Hub", 90);
            RaidNeed(session == null && message == "You left the room.", "the message is " + message);
            RaidPass("left in the middle of a level and is in the own Hub");
            Tell("left level");
            yield return Await("host", "alone in level", 60);
            yield return HomeJoin("wrist-rooms-2.png");
            yield return Until(() => session?.Playing == true && player && session.Tracks.Count == 1, "is not back in the level", 150);
            RaidPass("joined the running level from the wrist menu's list");
            yield return Rest(5);
            Tell("in level");
            yield return Await("host", "leaving", 30);
            float from = Time.realtimeSinceStartup;
            yield return Until(() => session == null, "did not hear that the host left", 15);
            yield return Until(() => lostHubAt == 0 && !FLSceneManager.IsLoadingNewScene && FindFirstObjectByType<HubManager>(), "did not get to the Hub", 90);
            RaidNeed(message == "The host left. The room is closed.", "the message is " + message);
            RaidPass($"is in the Hub {Time.realtimeSinceStartup - from:F0} s after the host left");
            Tell("done");
            yield return Rest(2);
            StartCoroutine(QuitAfterCleanup());
        }

        private IEnumerator HomeHost()
        {
            Paint("front", Color.blue, Color.yellow);
            yield return HomeFall(HomeOther);
            yield return Await("guest", "left");
            yield return Until(() => session.Tracks.Count == 0, "the guest is still there");
            Tell("alone");
            yield return Await("guest", "back", 90);
            yield return Until(() => HomeReady && session.PartyReady, "the guest is not back", 30);
            yield return Rest(3);
            campaign.StartOwnTrial();
            yield return Until(() => session?.Playing == true, "the level never came", 150);
            yield return Await("guest", "leaves", 150);
            float gone = Time.realtimeSinceStartup;
            yield return Until(() => session.Tracks.Count == 0, "the guest is still in the level", 60);
            Debug.Log($"[Trio] the guest was gone after {Time.realtimeSinceStartup - gone:F1} s");
            yield return Await("guest", "left level", 150);
            RaidNeed(session.Playing, "the level ended");
            RaidPass("plays on after the guest left the level");
            Tell("alone in level");
            yield return Await("guest", "in level", 200);
            yield return HomeMenu("wrist-host.png");
            voicePage.Buttons["leave"].DebugClick();
            yield return Rest(.5f);
            homeLeft = true;
            Tell("leaving");
            voicePage.Buttons["leave"].DebugClick();
            HomeMenuBack();
            yield return Until(() => session == null, "did not leave", 10);
            yield return Until(() => lostHubAt == 0 && !FLSceneManager.IsLoadingNewScene && FindFirstObjectByType<HubManager>(), "did not get to the Hub", 90);
            RaidPass("closed the room in the middle of a level and is in the own Hub");
            yield return Await("guest", "done", 90);
            yield return Until(() => roomPage?.Page && station != null && station.Visible, "there is no room list", 60);
            yield return Rest(3);
            yield return HomeMenu("wrist-front.png");
            Config.SaveOnConfigSet = false;
            yield return Both(-1, "front");
            // Presses on the Hub's screen have to show on the wrist as well.
            station.Press(HubStation.Name);
            yield return Both(-1, "name");
            station.Press(HubStation.ClearName);
            yield return Both(-1);
            foreach (char key in "BOB") yield return Both(HubStation.KeyFor(key));
            RaidNeed(playerName.Value != "Bob", "a name counts before it is saved");
            yield return Both(HubStation.SaveName);
            RaidNeed(playerName.Value == "Bob" && station.Front, "the name is " + playerName.Value);
            yield return Both(HubStation.Network, "network");
            yield return Both(HubStation.Network);
            TrialRooms = null;
            yield return Rest(.5f);
            yield return Both(HubStation.Join);
            foreach (int key in new[] { 0, 1, 2, 9, 4 }) yield return Both(key);
            yield return Both(-1, "code");
            foreach (int key in new[] { 9, 9, 9, 9 }) yield return Both(key);
            RaidNeed(station.Front, "Back does not leave the code");
            if (station.HasFriends)
            {
                yield return Both(HubStation.Friends, "friends");
                yield return Both(HubStation.AddFriend);
                yield return Both(HubStation.CancelName);
                yield return Both(HubStation.FriendBack);
            }
            // The pages that only Epic has.
            station.SetNetwork("INTERNET");
            yield return Both(HubStation.Host, "host");
            yield return Both(HubStation.HostBack);
            yield return Both(HubStation.Host);
            station.Describes = trialDescribes = true;
            yield return Both(HubStation.HostPublic, "describe");
            yield return Both(HubStation.CancelName);
            trialDescribes = false;
            station.SetNetwork("LAN");
            yield return Both(-1);
            RaidPass("saw the same on the wrist and on the Hub's screen, page by page");
            roomPage.Click(HubStation.Host);
            yield return Until(() => session != null && !guest && voicePage != null, "the wrist menu hosts nothing", 15);
            HomeMenuBack();
            yield return HomeMenu("wrist-hosting.png");
            HomeMenuBack();
            RaidPass("hosted a room from the wrist menu");
            StartCoroutine(QuitAfterCleanup());
        }
    }
}
