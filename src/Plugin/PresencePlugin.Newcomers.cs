using System;
using System.Net;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Guest: the way into a level that is already running.
        private (GuestTicket Ticket, IPAddress Bind, bool Fresh)? pendingLevel;

        // Host: the room stays open while the party is out. The screen that shows it is in the Hub.
        private void KeepRoom(long now)
        {
            checkingStation = null;
            CloseRooms();
            station?.Dispose();
            station = null;
            if (session.Returning || session.Tracks.Count >= PoseSession.MaxPeers) return;
            discovery.Players = 1 + session.Tracks.Count;
            try { discovery.Poll(now, out _); }
            catch (System.Net.Sockets.SocketException error)
            {
                Logger.LogWarning("Nobody can join until the next visit to the Hub. " + error.Message);
                discovery.Dispose();
                discovery = null;
            }
        }

        private string RoomText()
        {
            // In the Hub, the same as on the screen there.
            if (station != null && station.Visible) return (station.Asking ? "" : message) + (session.Tracks.Count < 3 && station.RoomNote != "" ? "\n" + station.RoomNote : "") + (session.Tracks.Count < 3 && HostText() is { Length: > 0 } who ? "\n" + who : "");
            string runs = HostText();
            if (guest || discovery == null || session == null) return runs;
            if (discovery.Locked) return "Too many wrong codes. Host again to let others in.";
            if (session.Tracks.Count >= PoseSession.MaxPeers) return runs;
            return runs + (internet && EpicNet.Listed ? "Others can join now. This room is on the list." : "Others can join now. Room " + (internet ? PrivateRoom.Group(EpicNet.Code) : privateRoom != null ? PrivateRoom.Group(privateRoom.Code(roomCode)) : roomCode.ToString()));
        }

        // True when the join screen has nothing more to do this frame.
        private bool JoinRunningLevel(long now)
        {
            if (pendingLevel is { } next && session == null)
            {
                pendingLevel = null;
                EnterLevel(next.Bind, next.Ticket, next.Fresh, now);
                return true;
            }
            if (session == null || !guest || session.Tracks.Count != 0 || now - session.JoiningAt > 5000) return false;
            switch (session.Joining)
            {
                case PoseSession.JoinAnswer.Loading:
                    // Their level can take minutes to load.
                    deadline = now + 12000;
                    message = "The host is between two levels. Please wait...";
                    return false;
                case PoseSession.JoinAnswer.Full:
                case PoseSession.JoinAnswer.Ended:
                case PoseSession.JoinAnswer.Range:
                case PoseSession.JoinAnswer.Raid:
                    var why = session.Joining;
                    StopSession();
                    message = why == PoseSession.JoinAnswer.Full ? "That room is full." :
                        why == PoseSession.JoinAnswer.Raid ? "They are in a raid. Join when everyone is back." :
                        why == PoseSession.JoinAnswer.Range ? "They are at the shooting range. Join when they are back." :
                        "Their level just ended. Join again.";
                    return true;
                case PoseSession.JoinAnswer.Ticket:
                    // The level uses its own connection, as after a restart. The Hub's
                    // shops have to let go of this one before that opens.
                    pendingLevel = (session.JoinTicket, session.LocalEndpoint.Address, session.JoinsFresh);
                    StopSession();
                    message = "Joining their level...";
                    Logger.LogInfo("[Join] The host let this player into the running level.");
                    return true;
                default:
                    return false;
            }
        }

        private void EnterLevel(IPAddress bind, GuestTicket ticket, bool fresh, long now)
        {
            if (!OwnSaves.Active && beforeGuest == null) beforeGuest = CampaignOrders.Snapshot(Singleton<WorkOrderManager>.I);
            Connect(bind, new IPEndPoint(IPAddress.Parse(ticket.Host), ticket.Port), ticket.Session, true);
            session.BeginRejoin(ticket, now);
            campaign.Rejoining = ticket;
            campaign.Newcomer = fresh;
            arrived = true;
        }
    }
}
