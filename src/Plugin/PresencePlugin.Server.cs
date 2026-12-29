using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using Footlong;
using FMODUnity;
using UnityEngine;

namespace RetubedCoop
{
    // A room that stays open on a PC where nobody plays. It runs inside the game, without a headset. The host's
    // player stands in the first room, is not shown to anybody, and every enemy leaves it alone.
    public sealed partial class PresencePlugin
    {
        internal enum ServerDoor { Public, Friends, Code }
        private const int EmptyMs = 60000, RestMs = 60000, RetryMs = 15000;
        private static ConfigEntry<bool> serverAuto;
        private static ConfigEntry<string> serverName;
        private static ConfigEntry<ServerDoor> serverDoor;
        private bool serving, serverOffered, serverStops;
        private bool ServerTrial => ownTrial != null && (raidTrial == "server" || raidTrial == "servermods");
        private ServerPanel serverPanel;

        private long serverNext, serverAlive, serverLost, serverCount, serverEase;
        private (PoseSession.LeverPull Pull, long Until)? serverAsked;
        private readonly Dictionary<Camera, int> serverViews = new Dictionary<Camera, int>();
        private (int Rate, int Sync, bool Background) serverBefore;

        private void BindServer()
        {
            serverAbout = Config.Bind("Server", "Description", "", "What the room list says about a server that this PC runs. Up to 160 characters.");
            serverName = Config.Bind("Server", "Name", "Server", "What the room list calls a server that this PC runs. Up to 16 letters, numbers, spaces and - _ . '.");
            serverDoor = Config.Bind("Server", "Who can join", ServerDoor.Public, "Public: anyone, from the room list. Friends: only players on this PC's friends list. Code: whoever has the room's code.");
            BindHostMods();
            serverAuto = Config.Bind("Server", "Start automatically", false, "Opens the server as soon as the game has started. Only when the game runs without a headset.");
        }

        private static string ServerName { get { string name = PlayerName.Clean(serverName.Value); return name == "" ? "Server" : name; } }
        private BepInEx.Configuration.ConfigEntry<string> serverAbout;
        private string OwnRoomName => serving ? ServerName : playerName.Value;
        // A headset that was there once only sleeps.
        private bool headsetSeen;
        private bool NoHeadset => menu && !smoke && (ownTrial == null || ServerTrial) &&
            !(headsetSeen |= UnityEngine.XR.XRSettings.isDeviceActive || !string.IsNullOrEmpty(UnityEngine.XR.XRSettings.loadedDeviceName));
        // The game's opening and the ranges have no room to open. The server goes to the Hub by itself.
        private bool serverFree;
        private long serverFreeSince, serverWalk;

        private void WalkToHub(long now)
        {
            if (session != null || entering || discovery != null || returningAfterFailure || lostHubAt != 0 || FLSceneManager.IsLoadingNewScene ||
                station != null && station.Visible) { serverWalk = 0; return; }
            if (serverWalk == 0) serverWalk = now + 2000;
            if (now < serverWalk) return;
            serverWalk = now + 30000;
            if (UnityEngine.Object.FindFirstObjectByType<HubManager>()) return;
            Logger.LogInfo("[Server] Going to the Hub.");
            StartCoroutine(ReturnAfterFailedLoad(false));
        }

        private void StartServer()
        {
            if (serving || session != null) return;
            serving = ownLevel = true;
            serverStops = false;
            serverNext = serverEase = 0;
            serverBefore = (Application.targetFrameRate, QualitySettings.vSyncCount, Application.runInBackground);
            Logger.LogInfo("[Server] Started as " + ServerName);
        }

        private void StopServer()
        {
            if (!serving) return;
            serving = ownLevel = false;
            serverAsked = null;
            (Application.targetFrameRate, QualitySettings.vSyncCount, Application.runInBackground) = serverBefore;
            foreach (var view in serverViews) if (view.Key) view.Key.cullingMask = view.Value;
            serverViews.Clear();
            RuntimeManager.MuteAllEvents(false);
            Logger.LogInfo("[Server] Stopped.");
            serverStops = true;
            serverNext = 0;
            if (session != null || discovery == null && !entering) return;
            entering = false;
            discovery?.Dispose();
            discovery = null;
            EpicNet.Leave();
        }

        // Every frame. The room opens again by itself, whatever ended it.
        private void TickServer(long now)
        {
            if (session != null || FLSceneManager.IsLoadingNewScene || !Camera.main) serverFreeSince = now;
            serverFree = session == null && now - serverFreeSince > 2000;
            bool draws = NoHeadset && (serving || serverFree || serverPanel?.Shown == true && session == null);
            if (draws) serverPanel ??= MakeServerPanel();
            serverPanel?.Update(draws);
            if (ServerTrial && ownTrial == "host") StartServerTrial();
            if (!serving)
            {
                // A room on its way between two levels closes as soon as it can.
                if (serverStops && session == null && discovery == null && !entering && !FLSceneManager.IsLoadingNewScene) serverStops = false;
                else if (serverStops && session != null && now >= serverNext) { serverNext = now + 1000; LeaveFromWrist(); }
                if (serverAuto.Value && !serverOffered && serverFree && NoHeadset) { serverOffered = true; StartServer(); }
                return;
            }
            if (now >= serverEase)
            {
                serverEase = now + 2000;
                // Nobody looks or listens here, and the window is rarely the one in front.
                Application.runInBackground = true;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                RuntimeManager.MuteAllEvents(true);
                foreach (var gone in serverViews.Keys.Where(c => !c).ToArray()) serverViews.Remove(gone);
                foreach (var view in Camera.allCameras)
                    if (view.cullingMask != 0) { serverViews[view] = view.cullingMask; view.cullingMask = 0; }
            }
            WalkToHub(now);
            if (session == null || guest) { serverAsked = null; serverLost = 0; return; }
            if (campaign?.Counting != true) serverCount = 0;
            else if (serverCount == 0) serverCount = now;
            if (campaign?.Counting == true && session.Tracks.Count == 0) campaign.CallOff();
            if (serverAsked is { } asked && (now > asked.Until || session.CampaignSeed.HasValue || campaign?.LaunchAsked(asked.Pull) == true)) serverAsked = null;
            // Nobody can find or enter the room any more: a new one takes its place while it is empty.
            bool shut = discovery == null || discovery.Locked || internet && (EpicNet.Entry != EpicNet.Step.Ready || EpicNet.Problem != "");
            if (!shut || session.CampaignSeed.HasValue || session.Tracks.Count != 0) { serverLost = 0; return; }
            if (serverLost == 0) serverLost = now;
            if (now - serverLost < 10000) return;
            Logger.LogWarning("[Server] Nobody can join this room. Opening a new one.");
            session.DisconnectHub();
            StopSession();
            EpicNet.Leave();
            serverNext = now + 5000;
        }

        // The Hub's screen asks what to do next.
        private int ServerAction(long now, int action)
        {
            if (!serving || action >= 0 || session != null || discovery != null || entering || matching || autoHost ||
                needsRefresh || DefaultPending || !NetworkIdle || now < serverNext) return action;
            serverNext = now + RetryMs;
            if (!internet) return HubStation.Host;
            return serverDoor.Value == ServerDoor.Public ? HubStation.HostPublic :
                serverDoor.Value == ServerDoor.Friends && Friendship.List != null ? HubStation.HostFriends : HubStation.HostCode;
        }

        private void OnLever(ulong id, PoseSession.LeverPull pull)
        {
            long now = clock.ElapsedMilliseconds;
            Logger.LogInfo($"[Server] {session.NameOf(id) ?? "A player"} pulled {pull.Kind}.");
            if (!session.Server && LeaderAsks(pull)) return;
            if (pull.Kind == PoseSession.Lever.Continue)
            {
                if (rest != null && session.StageNumber == pull.A) session.StartCountdown(now);
                return;
            }
            if (session.CampaignSeed.HasValue || campaign == null || campaign.PanelGrinding) return;
            // Two who pull at once want the same. A pull later on calls it off.
            if (campaign.Counting) { if (serverCount != 0 && now - serverCount > 2000) campaign.CallOff(); return; }
            serverAsked ??= (pull, now + 5000);
        }

        // Host, before the health of everybody is settled. In the Hub nothing can hurt the server's player. In a
        // level it is out from the start, so enemies ignore it and it saves nobody from a wipe.
        private void KeepServer(long now)
        {
            if (!session.Playing)
            {
                serverAlive = 0;
                if (local.Phase == Life.Down) squad.Respawn(session.LocalId);
                else local.Heal(local.Maximum);
                return;
            }
            if (local.Phase != Life.Out && local.Phase != Life.Wiped) local.Retire();
            if (serverAlive == 0 || targets.Values.Any(t => t.Member.Connected)) serverAlive = now;
        }

        // Everybody is gone. They get a minute to come back before the level ends.
        private bool ServerWaits(long now) => session.Server && !guest && now - serverAlive < EmptyMs && !targets.Values.Any(t => t.Member.Connected);

        // The server at the scoreboard: a player's Continue starts the countdown, and nobody waits for one forever.
        private void ServerRests(FacilityScoreboard score, long now)
        {
            if (rest.Final) { if (now > rest.Since + (session.Tracks.Count == 0 ? 10000 : RestMs)) session.StartCountdown(now); }
            else if (!session.StillInRaid.Any()) { if (now > rest.Since + 5000) score.ButtonExitToHub(); }
            else if (now > rest.Since + RestMs) session.StartCountdown(now);
        }

        private string ServerText()
        {
            if (session == null) return message == "" ? "Opening the room..." : message;
            string where = session.Resting ? "at the scoreboard" : !session.CampaignSeed.HasValue ? "in the Hub" : session.Sandbox ? "at a range" : session.Raid ? "in a raid" : "in a level";
            string room = internet ? (EpicNet.Listed ? "Public room" : EpicNet.FriendsOnly ? "Friends room" : "Room code " + PrivateRoom.Group(EpicNet.Code)) :
                privateRoom != null ? "Tailscale room " + PrivateRoom.Group(privateRoom.Code(roomCode)) : "LAN room " + roomCode;
            string names = string.Join(", ", session.Tracks.Keys.Select(id => session.NameOf(id) ?? "Player"));
            return $"Open. {room}\n{session.People} of {session.Seats} players, {where}" + (names == "" ? "" : "\n" + names);
        }

        // The window has a front and two pages behind it.
        private int serverPage;

        private ServerPanel MakeServerPanel()
        {
            var panel = new ServerPanel(key => key == "about" ? serverAbout.Value : serverName.Value, (key, text) => { if (key == "about") serverAbout.Value = text; else serverName.Value = text; });
            void Row(int page, string key, Func<string> text, Action press, float height = 34) => panel.Add(key, () => serverPage == page ? text() : null, press, height);
            string YesNo(bool on) => on ? "yes" : "no";
            Row(0, "text", () => serving ? "Co-op server\n" + ServerText() : $"Co-op server\nKeeps a room open on this PC without a player. Up to {PoseSession.MaxPeers} players can join, and any of them can start a level.", null, 100);
            Row(0, "name", () => serving ? null : "Name: " + serverName.Value + (serverPanel?.Typed == "name" ? "_" : "   (click to change)"), () => { });
            Row(0, "about", () => serving ? null : "Description: " + serverAbout.Value + (serverPanel?.Typed == "about" ? "_" : serverAbout.Value == "" ? "none   (click to write one)" : ""), () => { }, 92);
            Row(0, "door", () => serving ? null : "Who can join: " + (serverDoor.Value == ServerDoor.Public ? "anyone" : serverDoor.Value == ServerDoor.Friends ? "friends on this PC's list" : "whoever has the code"),
                () => serverDoor.Value = (ServerDoor)(((int)serverDoor.Value + 1) % 3));
            Row(0, "rules", () => "Host settings...", () => serverPage = 1);
            Row(0, "mods", () => HostMods.Own() is var on && on.Count == 0 ? "Mods: none..." : $"Mods: {on.Count} on...", () => serverPage = 2);
            Row(0, "auto", () => "Start automatically next time: " + YesNo(serverAuto.Value), () => serverAuto.Value = !serverAuto.Value);
            Row(0, "run", () => serving ? "Stop server" : "Start server", () => { if (serving) StopServer(); else StartServer(); });

            Row(1, "rules text", () => "Host settings\nThey also work while the server runs. Players are warned 10 seconds before friendly fire changes.", null, 72);
            Row(1, "fire", () => "Friendly fire: " + (friendlyFire.Value ? "on" : "off"), () => friendlyFire.Value = !friendlyFire.Value);
            Row(1, "level", () => "Difficulty: " + serverLevel.Value.ToString().ToLowerInvariant(), () => serverLevel.Value = (ServerLevel)(((int)serverLevel.Value + 1) % 3));
            Row(1, "bots", () => "Bosses in normal levels: " + (RunSquads.On.Value ? "on..." : "off..."), () => serverPage = 3);
            Row(1, "exits", () => "Better guns at the exits: " + (LevelExtras.Guns.Value ? "on" : "off"), () => LevelExtras.Guns.Value = !LevelExtras.Guns.Value);
            Row(1, "keepers", () => "Shopkeepers always in their levels: " + (LevelExtras.Keepers.Value ? "on" : "off"), () => LevelExtras.Keepers.Value = !LevelExtras.Keepers.Value);
            Row(1, "doors", () => "Doors can be shot down: " + (LevelExtras.Doors.Value ? "on" : "off"), () => LevelExtras.Doors.Value = !LevelExtras.Doors.Value);
            Row(1, "rules back", () => "Back", () => serverPage = 0);

            Row(3, "bosses text", () => "Bosses\nSquads from the raids in normal levels. Each one that is not there yet can come as an additional boss.", null, 72);
            Row(3, "bosses on", () => "Bosses in normal levels: " + (RunSquads.On.Value ? "on" : "off"), () => RunSquads.On.Value = !RunSquads.On.Value);
            for (int i = 0; i < RunSquads.Bosses.Length; i++)
            {
                int at = i;
                Row(3, "boss" + i, () => !RunSquads.On.Value ? null : $"Level {at + 1} {RunSquads.Bosses[at].Name}: {RunSquads.Chances[at].Value}%", () => RunSquads.Chances[at].Value = Next(RunSquads.Chances[at].Value));
            }
            Row(3, "others", () => !RunSquads.On.Value ? null : $"Additional squads (100 = usual): {RunSquads.Others.Value}%", () => RunSquads.Others.Value = Next(RunSquads.Others.Value));
            Row(3, "bosses back", () => "Back", () => serverPage = 1);

            Row(2, "mods text", () => "Mods\nOn now: " + (HostMods.Own() is var on && on.Count == 0 ? "none" : HostMods.Names(on, 6)) + "\nTurn other mods on or off in the launcher.", null, 122);
            Row(2, "same", () => "Players need the same mods: " + YesNo(serverMods.Value), () => serverMods.Value = !serverMods.Value);
            foreach (var (label, setting) in Extras.Switches)
                Row(2, label, () => $"{label}: {(setting.Value ? "on" : "off")}", () => setting.Value = !setting.Value);
            Row(2, "mods back", () => "Back", () => serverPage = 0);
            return panel;
        }
        // Whatever was set elsewhere moves on to the next step.
        private static int Next(int percent) => percent >= 100 ? 0 : (percent / 20 + 1) * 20;
    }
}
