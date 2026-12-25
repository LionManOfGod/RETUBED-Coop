using System;
using System.Net;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private HubStation station;
        private HubDiscovery discovery;
        private PrivateRoom privateRoom;
        private static readonly int[] PrivateJoin = { HubStation.Join, 10, 10, 10, 10, 10, 10, 0, 0, 1, 2, 3, 4, 11 };
        private bool menu, trialGuest, spawning, arrived;
        private long deadline, nextLookup;
        private PoseSession.RaidSquads raidSquads = PoseSession.RaidSquads.Together;
        private string message = "Touch a button and pull the trigger", profileFolder;
        private Guid launchId;
        private uint roomCode;
        private int trialStep;
        private bool trialDisconnected;
        private static readonly int[] TrialJoin = { HubStation.Join, 0, 1, 2, 3, 4, 5, 11 };

        private void CloseStation()
        {
            checkingStation = null;
            CloseRooms();
            station?.Dispose();
            station = null;
            discovery?.Dispose();
            discovery = null;
        }

        private void UpdateStation(long now)
        {
            if (campaign?.PanelGrinding == true)
            {
                // Never tear down the campaign hooks in the middle of the
                // native launch. LateUpdate still pumps the existing party.
                if (station != null && station.Visible) station.ShowShopWait(campaign.PullInterrupted
                    ? "Party changed. Rejoin and retry." : "Launching campaign...");
                return;
            }
            if (station == null || !station.Visible)
            {
                if (now < nextLookup) return;
                nextLookup = now + 500;
                var hub = UnityEngine.Object.FindFirstObjectByType<HubManager>();
                if (!hub || !hub.mainExtruder || !Singleton<Player>.I) return;
                station?.Dispose();
                station = new HubStation(hub.mainExtruder, Singleton<Player>.I, smoke, privateRoom != null);
            }
            var actor = Singleton<Player>.I;
            if (!actor) return;
            if (CheckNetworkResult()) return;
            station.NetworkBusy = networkCheck != null;
            DefaultNetwork(now);
            bool blocked = needsRefresh || DefaultPending;
            station.NeedsRefresh = blocked;
            UpdateRooms(now);
            if (JoinRunningLevel(now)) return;
            bool canRejoin = !blocked && CanReturn(now);
            if ((RejoinTrial == "read" || RejoinTrial == "offline") && !canRejoin && session == null && discovery == null)
                throw new InvalidOperationException("Missing or incompatible guest return ticket.");
            int simulate = -1;
            if (smoke && session == null && discovery == null && !station.Machine.Extruding)
            {
                var sequence = privateRoom == null ? TrialJoin : PrivateJoin;
                if (canRejoin) simulate = HubStation.Rejoin;
                else if (trialGuest && trialStep < sequence.Length) simulate = sequence[trialStep++];
                if (!trialGuest && trialStep++ == 0) simulate = HubStation.Host;
            }
            if (smoke && trialGuest && arrived && !trialDisconnected) simulate = HubStation.Disconnect;
            if (ownTrial != null)
            {
                OwnTrialLeft(now);
                simulate = OwnTrialReward(now) ?? OwnTrialPress(now);
            }
            bool ranges = session != null && !guest && campaign != null && session.PartyReady && !session.CampaignSeed.HasValue;
            string status = storage?.RewardsUnsaved == true ? "Save failed. Keep host open. Check disk." : message;
            if (menuShopWaitUntil != 0 && storage?.RewardsUnsaved != true)
                status = "Release shop items and close shop dialogue.";
            station.Asking = guest && session?.Guard.Asking == true;
            if (station.Asking) status = session.Guard.Question;
            station.PlayerName = PlayerName.Clean(playerName.Value);
            station.BotText = raidBots.Value ? "Bots: on" : "Bots: off";
            station.SquadText = "Squads: " + (raidSquads == PoseSession.RaidSquads.Together ? "together" : raidSquads == PoseSession.RaidSquads.Pairs ? "pairs" : "alone");
            int action = station.Input(actor, session != null || discovery != null, status, simulate, ranges, canRejoin);
            if (action == HubStation.KeepReward || action == HubStation.RefuseReward)
            {
                if (action == HubStation.KeepReward) session?.Guard.Accept();
                else session?.Guard.Refuse();
                return;
            }
            if (action == HubStation.SaveName)
            {
                playerName.Value = station.PlayerName;
                return;
            }
            if (HandleNetwork(action)) return;
            if (ranges && (action == HubStation.Range || action == HubStation.LargeRange))
            {
                if (!campaign.LaunchRange(action == HubStation.Range)) message = "Range unavailable";
                return;
            }
            if (action == HubStation.RaidSquads)
            {
                raidSquads = raidSquads == PoseSession.RaidSquads.Alone ? PoseSession.RaidSquads.Together : raidSquads + 1;
                return;
            }
            if (action == HubStation.RaidBots)
            {
                raidBots.Value = !raidBots.Value;
                return;
            }
            if (ranges && action == HubStation.Raid)
            {
                RaidMode.WithBots = raidBots.Value;
                if (!campaign.LaunchRaid(raidSquads)) message = "The raid cannot start yet";
                return;
            }
            if (action == HubStation.Disconnect || session?.HubClosed == true)
            {
                if (smoke && trialGuest)
                {
                    trialDisconnected = true;
                    trialStep = 0;
                    Debug.Log("[Hub] Guest pressed Disconnect.");
                }
                bool closed = session?.HubClosed == true;
                if (!closed) session?.DisconnectHub();
                StopSession();
                message = closed ? "Host disconnected" : "Disconnected";
                return;
            }
            RoomBrowser.Room picked = null;
            if (station.RoomAt(action) != null)
            {
                picked = PickRoom(action);
                if (picked == null) return;
                action = HubStation.Join;
            }
            var bind = privateRoom?.Bind ?? (smoke || ownTrial != null ? IPAddress.Loopback : IPAddress.Any);
            if (OwnSaves.Active && session == null && discovery == null &&
                (action == HubStation.Host || action == HubStation.Join || action == HubStation.Rejoin))
            {
                try { OwnSaves.Backup(); }
                catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException)
                {
                    Logger.LogError(error);
                    message = "Save backup failed. Check disk space.";
                    return;
                }
            }
            try
            {
                if (action == HubStation.Rejoin && canRejoin)
                {
                    StartGuestReturn(bind,now);
                    return;
                }
                if (action == HubStation.Host)
                {
                    var random = BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0);
                    roomCode = privateRoom != null ? (smoke ? 12345u : 10000 + random % 90000) :
                        (smoke || ownTrial != null ? 123456u : 100000 + random % 900000);
                    Guid key = Guid.NewGuid();
                    discovery = new HubDiscovery(bind, RoomFingerprint(), roomCode, key, privateRoom);
                    Connect(bind, null, key, true);
                    Debug.Log("[Hub] Hosting from respawner station.");
                }
                else if (action == HubStation.Join)
                {
                    IPAddress target = null;
                    uint selector;
                    if (picked != null) { target = picked.Address; selector = picked.Selector; }
                    else if (privateRoom == null) selector = uint.Parse(station.Code);
                    else if (!privateRoom.Resolve(station.Code, out target, out selector))
                    {
                        message = "Unknown Tailscale peer";
                        return;
                    }
                    discovery = new HubDiscovery(bind, RoomFingerprint(), selector, Guid.Empty, privateRoom, target);
                    message = picked != null ? "Joining " + picked.Name + "..." :
                        privateRoom == null ? "Looking for room " + station.Code : "Looking for private room...";
                    // In desktop pairs the guest can load first under asset contention.
                    deadline = now + (smoke ? 90000 : 12000);
                }
                if (discovery != null && (session == null || session.Tracks.Count < PoseSession.MaxPeers))
                {
                    if (session != null) discovery.Players = 1 + session.Tracks.Count;
                    var endpoint = discovery.Poll(now, out var key);
                    if (endpoint != null)
                    {
                        discovery.Dispose();
                        discovery = null;
                        Connect(bind, endpoint, key, true);
                        if (privateRoom != null) Debug.Log("[Hub] Private unicast room joined.");
                        deadline = now + 12000;
                        message = "Joining room...";
                    }
                }
            }
            catch (System.Net.Sockets.SocketException error) when (!smoke)
            {
                Logger.LogWarning(error);
                StopSession();
                message = privateRoom == null ? "LAN unavailable. Check network or ports." : "Check Tailscale and ports";
                return;
            }
            if (session != null && !guest)
            {
                message = discovery?.Locked == true ? "Too many wrong codes. Host again for a new one." :
                    privateRoom != null ? $"{PrivateRoom.Group(privateRoom.Code(roomCode))}   /   {1 + session.Tracks.Count} of 4" :
                    $"Room {roomCode}     /     {1 + session.Tracks.Count} of 4 players";
                return;
            }
            if (session != null && session.HasPage && session.Tracks.Count != 0)
            {
                deadline = now + 12000;
                if (!arrived && !spawning && !station.Machine.Extruding && station.Machine.isActiveAndEnabled)
                {
                    station.Machine.ExtrudePlayer();
                    spawning = station.Machine.ExtrudingPlayer;
                    if (spawning) Debug.Log("[Hub] Guest spawning from central respawner.");
                }
                if (spawning && !station.Machine.ExtrudingPlayer)
                {
                    arrived = true;
                    spawning = false;
                    if (trialDisconnected)
                    {
                        if (session.StashCount != 1) throw new InvalidOperationException("Missing guest stash on rejoin.");
                        Debug.Log("[Hub] PASS guest rejoined with original stash.");
                    }
                    Debug.Log("[Hub] PASS guest emerged from central respawner.");
                }
                message = arrived ? "Connected     /     " + (1 + session.Tracks.Count) + " of 4 players" : "Spawning...";
            }
            else if ((session != null || discovery != null) && now >= deadline)
            {
                bool mismatch = discovery?.BuildMismatch == true;
                StopSession();
                message = mismatch ? "Game or mod versions differ" :
                    privateRoom == null ? "Room unavailable. Check code and LAN." : "Check code and Tailscale";
                if (smoke) throw new TimeoutException(message);
            }
        }
    }
}
