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
        private bool ServerTrial => ownTrial != null && raidTrial == "server";
        private ServerPanel serverPanel;

        private long serverNext, serverAlive, serverLost, serverCount, serverEase;
        private (PoseSession.LeverPull Pull, long Until)? serverAsked;
        private readonly Dictionary<Camera, int> serverViews = new Dictionary<Camera, int>();
        private (int Rate, int Sync, bool Background) serverBefore;

        private void BindServer()
        {
            serverName = Config.Bind("Server", "Name", "Server", "What the room list calls a server that this PC runs. Up to 16 letters, numbers, spaces and - _ . '.");
            serverDoor = Config.Bind("Server", "Who can join", ServerDoor.Public, "Public: anyone, from the room list. Friends: only players on this PC's friends list. Code: whoever has the room's code.");
            serverAuto = Config.Bind("Server", "Start automatically", false, "Opens the server as soon as the game is in the Hub. Only when the game runs without a headset.");
        }

        private static string ServerName { get { string name = PlayerName.Clean(serverName.Value); return name == "" ? "Server" : name; } }
        private string OwnRoomName => serving ? ServerName : playerName.Value;
        private bool NoHeadset => menu && !smoke && (ownTrial == null || ServerTrial) && !UnityEngine.XR.XRSettings.isDeviceActive;

        private void StartServer()
        {
            if (serving || session != null) return;
            serving = true;
            serverStops = false;
            serverNext = serverEase = 0;
            serverBefore = (Application.targetFrameRate, QualitySettings.vSyncCount, Application.runInBackground);
            Logger.LogInfo("[Server] Started as " + ServerName);
        }

        private void StopServer()
        {
            if (!serving) return;
            serving = false;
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
            bool draws = NoHeadset && (serving || session == null && station != null && station.Visible);
            if (draws) serverPanel ??= MakeServerPanel();
            serverPanel?.Update(draws);
            if (ServerTrial && ownTrial == "host") StartServerTrial();
            if (!serving)
            {
                // A room on its way between two levels closes as soon as it can.
                if (serverStops && session == null && discovery == null && !entering && !FLSceneManager.IsLoadingNewScene) serverStops = false;
                else if (serverStops && session != null && now >= serverNext) { serverNext = now + 1000; LeaveFromWrist(); }
                if (serverAuto.Value && !serverOffered && session == null && NoHeadset && station != null && station.Visible) { serverOffered = true; StartServer(); }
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
            if (!session.StillInRaid.Any()) { if (now > rest.Since + 5000) score.ButtonExitToHub(); }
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

        private ServerPanel MakeServerPanel()
        {
            var panel = new ServerPanel(() => serverName.Value, name => serverName.Value = name);
            panel.Add("text", () => serving ? "Co-op server\n" + ServerText() : "Co-op server\nKeeps a room open on this PC without a player. Up to 3 players can join, and any of them can start a level.", null, 100);
            panel.Add("name", () => serving ? null : "Name: " + serverName.Value + (serverPanel?.Typing == true ? "_" : "   (click to change)"), () => { });
            panel.Add("door", () => serving ? null : "Who can join: " + (serverDoor.Value == ServerDoor.Public ? "anyone" : serverDoor.Value == ServerDoor.Friends ? "friends on this PC's list" : "whoever has the code"),
                () => serverDoor.Value = (ServerDoor)(((int)serverDoor.Value + 1) % 3));
            panel.Add("auto", () => "Start automatically next time: " + (serverAuto.Value ? "yes" : "no"), () => serverAuto.Value = !serverAuto.Value);
            panel.Add("run", () => serving ? "Stop server" : "Start server", () => { if (serving) StopServer(); else StartServer(); });
            return panel;
        }
    }
}
