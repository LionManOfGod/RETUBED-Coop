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
        private PoseSession.RaidSquads raidSquads = PoseSession.RaidSquads.Pairs;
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
            settings?.Dispose();
            settings = null;
            discovery?.Dispose();
            discovery = null;
        }

        private string friendNews;

        private void UpdateFriendPage()
        {
            station.HasFriends = Friendship.Me != null && Friendship.List != null;
            station.ShowFriends(Friendship.List?.Friends, friendNews ?? (Friendship.Problem != "" ? Friendship.Problem : "Your code:  " + Friendship.Code));
            if (!station.FriendPage) friendNews = null;
        }

        private bool HandleFriends(int action)
        {
            if (action == HubStation.FriendCode) friendNews = Friendship.Add(station.TypedCode);
            else if (station.FriendAt(action) is { } friend) { Friendship.Remove(friend.Code); friendNews = "Removed."; }
            else return false;
            return true;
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
                station = new HubStation(hub.mainExtruder, Singleton<Player>.I, smoke, NetName);
                settings?.Dispose();
                settings = OwnSaves.Active ? new HubSettings(station.Panel) : null;
                AttachRaidScreen();
                PrepareShareTrial();
            }
            var actor = Singleton<Player>.I;
            if (!actor) return;
            UpdateSettings(actor);
            if (CheckNetworkResult()) return;
            station.NetworkBusy = networkCheck != null;
            DefaultNetwork(now);
            bool blocked = needsRefresh || DefaultPending;
            station.NeedsRefresh = blocked;
            UpdateRooms(now);
            if (JoinRunningLevel(now)) return;
            station.HasInternet = EpicNet.Included;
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
            string status = storage?.RewardsUnsaved == true ? "Save failed. Keep host open. Check disk." : message;
            if (menuShopWaitUntil != 0 && storage?.RewardsUnsaved != true)
                status = "Release shop items and close shop dialogue.";
            station.Asking = guest && session?.Guard.Asking == true;
            if (station.Asking) status = session.Guard.Question;
            station.PlayerName = PlayerName.Clean(playerName.Value);
            UpdateFriendPage();
            if (session == null) CampaignTravel.Notice = null;
            station.RoomNote = session == null ? "" : CampaignTravel.Notice is { } notice ? notice : session.LeaderHere && !session.MayPull ? $"You go along when {session.NameOf(session.LeaderId) ?? "the leader"} pulls a lever." : guest && !session.MayPull ? "You go along when the host pulls a lever." :
                "Pull the lever at the facility or range screen. Everybody comes along.";
            if (session != null && RoomBrowser.OwnAbout != "") station.RoomNote += "\n\n" + RoomBrowser.OwnAbout;
            station.Describes = !smoke && (internet || privateRoom != null);
            station.About = RoomAbout.Clean(roomAbout.Value);
            station.AutoClothes = customClothes.Value;
            if (station.SettingsPage) station.Outfits = Clothes.List.Approved;
            int action = station.Input(actor, session != null || discovery != null || entering, status, simulate, canRejoin);
            if (station.About != roomAbout.Value) roomAbout.Value = station.About;
            if (leaveAsked && session != null && action < 0) action = HubStation.Disconnect;
            leaveAsked = false;
            int wanted = roomPage?.TakeHost() ?? -1;
            if (wanted >= 0 && action < 0 && session == null && discovery == null && !entering && !matching && !autoHost)
            {
                action = wanted;
                Logger.LogInfo("[Hub] Hosts from the wrist menu.");
            }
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
            if (action == HubStation.ForgetClothes) { Clothes.ForgetApproved(); return; }
            if (action == HubStation.AllowClothes) { customClothes.Value = !customClothes.Value; return; }
            if (HandleFriends(action)) return;
            if (HandleNetwork(action)) return;
            if (action == HubStation.Refresh) { nextSearch = System.Math.Min(nextSearch, lastSearch + 2000); return; }
            if (action != HubStation.Disconnect && session?.HubClosed == true && RoomGoesHome()) return;
            if (action == HubStation.Disconnect || session?.HubClosed == true)
            {
                ForgetRoom();
                groupCode = null;
                if (smoke && trialGuest)
                {
                    trialDisconnected = true;
                    trialStep = 0;
                    Debug.Log("[Hub] Guest pressed Disconnect.");
                }
                bool closed = session?.HubClosed == true;
                if (!closed && (matching || autoHost)) EndMatch("Cancelled.");
                if (!closed) session?.DisconnectHub();
                StopSession();
                message = closed ? "Host disconnected" : "Disconnected";
                return;
            }
            RoomBrowser.Room picked = null;
            var listed = station.RoomAt(action) ?? (action < 0 && session == null && discovery == null && !entering && !matching && !autoHost ? roomPage?.Take() : null);
            if (listed != null)
            {
                picked = PickRoom(listed);
                if (picked == null) return;
                action = HubStation.Join;
            }
            action = ServerAction(now, MatchAction(now, HopAction(now, action), ref picked));
            var bind = privateRoom?.Bind ?? (internet || smoke || ownTrial != null ? IPAddress.Loopback : IPAddress.Any);
            // A trial has all players on one PC, where the raid's host still holds the ports. The Hub to meet in gets an address of its own.
            if (ownTrial != null && !internet && privateRoom == null && hop?.Meet == true && takeover == null) bind = IPAddress.Parse("127.0.0.2");
            if (OwnSaves.Active && session == null && discovery == null && !entering &&
                (action == HubStation.Host || action == HubStation.HostPublic || action == HubStation.HostCode || action == HubStation.HostFriends || action == HubStation.HostMatch || action == HubStation.Join || action == HubStation.Rejoin))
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
                if (internet && EnterInternet(action, picked, now)) return;
                if (action == HubStation.Host)
                {
                    var random = BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0);
                    roomCode = privateRoom != null ? (smoke ? 12345u : 10000 + random % 90000) :
                        (smoke || ownTrial != null ? 123456u : 100000 + random % 900000);
                    if (hop != null) roomCode = hop.Card.Selector;
                    else RoomBrowser.OwnAbout = privateRoom != null ? OwnAbout : "";
                    Guid key = Guid.NewGuid();
                    discovery = new HubDiscovery(bind, RoomFingerprint(), roomCode, key, privateRoom);
                    Connect(bind, null, key, true);
                    Debug.Log("[Hub] Hosting from respawner station.");
                }
                else if (action == HubStation.Join)
                {
                    IPAddress target = null;
                    uint selector;
                    if (hop == null) RoomBrowser.OwnAbout = picked?.About ?? "";
                    if (picked != null) { target = picked.Address; selector = picked.Selector; }
                    else if (privateRoom == null) selector = uint.Parse(groupCode ?? station.Code);
                    else if (!privateRoom.Resolve(station.Code, out target, out selector))
                    {
                        message = "Unknown Tailscale peer";
                        return;
                    }
                    discovery = new HubDiscovery(bind, RoomFingerprint(), selector, Guid.Empty, privateRoom, target);
                    message = picked != null ? "Joining " + picked.Name + "..." :
                        privateRoom == null ? "Looking for room " + (groupCode ?? station.Code) : "Looking for private room...";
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
                    internet ? $"{(EpicNet.Problem != "" ? EpicNet.Problem : EpicNet.Listed ? "Public room" : EpicNet.FriendsOnly ? "Friends room" : PrivateRoom.Group(EpicNet.Code))}   /   {1 + session.Tracks.Count} of {PoseSession.MaxPeers + 1}" :
                    privateRoom != null ? $"{PrivateRoom.Group(privateRoom.Code(roomCode))}   /   {1 + session.Tracks.Count} of {PoseSession.MaxPeers + 1}" :
                    $"Room {roomCode}     /     {1 + session.Tracks.Count} of {PoseSession.MaxPeers + 1} players";
                return;
            }
            if (guest && EpicNet.Kicked)
            {
                bool friends = EpicNet.FriendsOnly;
                StopSession();
                message = friends ? "Only friends can stay there. You both need to add each other's code." : "The host removed you from the room.";
                return;
            }
            if (LacksMods()) return;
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
                message = arrived ? "Connected     /     " + session.People + " of " + session.Seats + " players" + (guest && session.HostMods.Count > 0 ? "     /     modded" : "") : "Spawning...";
            }
            else if ((session != null || discovery != null) && now >= deadline)
            {
                if (session != null && RoomGoesHome()) return;
                string mismatch = discovery?.BuildMismatch == true ? discovery.Difference : null;
                StopSession();
                message = mismatch ?? (
                    internet ? "Could not connect. Check the code or try again." :
                    privateRoom == null ? "Room unavailable. Check code and LAN." : "Check code and Tailscale");
                if (smoke) throw new TimeoutException(message);
            }
        }
    }
}
