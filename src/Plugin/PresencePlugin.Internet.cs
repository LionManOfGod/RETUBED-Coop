using System.Net;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        internal enum Networks { Automatic, Internet, Tailscale, LAN }
        private const int SignInMs = 12000, EnterMs = 30000, SearchMs = 10000;
        private bool internet, entering, internetTried, internetWanted;
        private long signInSince, nextSearch, lastSearch, aloneSince;

        private string NetName => internet ? "INTERNET" : privateRoom != null ? "TAILSCALE" : "LAN";

        // Runs in every scene: Epic drops a player who stops answering.
        private void PumpInternet(long now)
        {
            EpicNet.Tick(now);
            Friendship.Update();
            CheckFriends(now);
            TrackMatch(now);
            TellBestHost(now);
            if (EpicNet.Entry == EpicNet.Step.Idle) return;
            if (EpicNet.Hosting) EpicNet.Place(session == null || !session.Playing ? serving ? "Server in Hub" : "In the Hub" : session.Raid ? serving ? "Server in raid" : "In a raid" : serving ? "Server in run" : "In a run");
            // Between two scenes, or on the way into a running level, there is no session for a moment.
            if (session != null || discovery != null || entering || pendingLevel != null) { aloneSince = now; return; }
            if (now - aloneSince > 3000) EpicNet.Leave();
        }

        private readonly System.Collections.Generic.Dictionary<ulong, long> unproven = new System.Collections.Generic.Dictionary<ulong, long>();
        private long nextFriendCheck;

        // A friends room keeps only those who prove that they are on the host's list.
        private void CheckFriends(long now)
        {
            if (session == null || now < nextFriendCheck) return;
            nextFriendCheck = now + 500;
            session.Identity ??= Friendship.Me;
            Friendship.Seen(session);
            // Strangers in a raid are no friends, and leave after it.
            if (!EpicNet.FriendsOnly || matching || matched) { unproven.Clear(); return; }
            foreach (ulong id in session.Tracks.Keys)
            {
                if (Friendship.Is(session, id)) { unproven.Remove(id); continue; }
                if (!unproven.TryGetValue(id, out long since)) unproven[id] = since = now;
                if (now - since < 10000) continue;
                if (guest) { if (id == session.HostId) { EpicNet.Mistrust(); return; } continue; }
                unproven.Remove(id);
                Debug.Log("[Friends] Somebody who is not on the list had to leave.");
                EpicNet.Remove(session.RouteOf(id), false);
                return;
            }
        }

        private bool InternetPending => EpicNet.Included && !internetTried && !NetworkTrial &&
            (networkChoice.Value == Networks.Automatic || networkChoice.Value == Networks.Internet);

        // True while the internet is still being tried, or chosen.
        private bool TryInternet(long now)
        {
            if (!InternetPending) return false;
            if (!NetworkIdle || !station.Front) return true;
            if (signInSince == 0) signInSince = now;
            EpicNet.Start(PlayerName.Clean(playerName.Value));
            message = "Connecting...";
            if (EpicNet.SignIn == EpicNet.Step.Ready) { SelectNetwork(null, true); return true; }
            if (EpicNet.SignIn != EpicNet.Step.Failed && now - signInSince < SignInMs) return true;
            internetTried = true;
            message = "The internet rooms do not answer. Using LAN.";
            return false;
        }

        // The Network page.
        private bool PickInternet(int action)
        {
            if (action == HubStation.Internet)
            {
                internetWanted = true;
                EpicNet.Start(PlayerName.Clean(playerName.Value), true);
            }
            else if (action >= 0) internetWanted = false;
            if (!internetWanted) return false;
            station.NetworkMessage = EpicNet.SignIn == EpicNet.Step.Failed ? EpicNet.Problem : "Connecting...";
            if (EpicNet.SignIn == EpicNet.Step.Failed) internetWanted = false;
            if (EpicNet.SignIn != EpicNet.Step.Ready) return true;
            internetWanted = false;
            networkChosen = true;
            networkChoice.Value = Networks.Internet;
            SelectNetwork(null, true);
            return true;
        }

        private void ListInternet(long now)
        {
            if (now >= System.Math.Max(nextSearch, lastSearch + 2000) && !EpicNet.Searching)
            {
                lastSearch = now;
                nextSearch = now + SearchMs;
                EpicNet.Search(RoomFingerprint());
            }
            station.ShowRooms(EpicNet.Rooms);
            station.RoomMessage = EpicNet.Rooms.Count != 0 ? "Choose a room" : EpicNet.Problem != "" ? EpicNet.Problem :
                EpicNet.Searching ? "Looking for open rooms..." : "No public rooms right now. Host one, or use a code.";
        }

        // Opens or finds a room on Epic. The code check and everything after it are the same as on LAN.
        private bool EnterInternet(int action, RoomBrowser.Room picked, long now)
        {
            if (!entering)
            {
                if (action != HubStation.Join && action != HubStation.HostPublic && action != HubStation.HostCode && action != HubStation.HostFriends && action != HubStation.HostMatch) return false;
                if (action != HubStation.Join && hop == null) RoomBrowser.OwnAbout = action == HubStation.HostMatch ? "" : OwnAbout;
                if (action != HubStation.Join) EpicNet.Host(PlayerName.Clean(RoomTitle), RoomFingerprint(), action == HubStation.HostPublic || action == HubStation.HostMatch, action == HubStation.HostFriends ? Friendship.RoomTag(Friendship.Me.Code) : null, action == HubStation.HostMatch);
                else if (picked != null) EpicNet.Enter(picked);
                else if (EpicNet.Read(groupCode ?? station.Code, out uint lookup, out uint selector)) EpicNet.Enter(lookup, selector, RoomFingerprint());
                else { message = "That code is not right."; return true; }
                entering = true;
                deadline = now + EnterMs;
                message = action == HubStation.Join ? picked != null ? "Joining " + picked.Name + "..." : "Looking for the room..." : "Opening the room...";
                return true;
            }
            if (EpicNet.Entry == EpicNet.Step.Working && now < deadline) return true;
            entering = false;
            if (EpicNet.Entry != EpicNet.Step.Ready)
            {
                message = EpicNet.Entry == EpicNet.Step.Failed ? EpicNet.Problem : "Epic does not answer. Try again.";
                EpicNet.Leave();
                return true;
            }
            if (EpicNet.Hosting)
            {
                roomCode = EpicNet.Selector;
                var key = System.Guid.NewGuid();
                discovery = new HubDiscovery(IPAddress.Loopback, RoomFingerprint(), roomCode, key, null, null, EpicNet.Link(true, true));
                Connect(IPAddress.Loopback, null, key, true);
                Debug.Log("[Hub] Hosting over the internet.");
            }
            else
            {
                discovery = new HubDiscovery(IPAddress.Loopback, RoomFingerprint(), EpicNet.Selector, System.Guid.Empty, null, EpicNet.Owner, EpicNet.Link(true, false));
                deadline = now + 20000;
            }
            return true;
        }
    }
}
