using System;
using System.IO;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // The guest finds a friends room, has to leave because the host has not added them, and may stay once the host has.
        private static readonly bool FriendTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_FRIENDS") == "1";
        private static string FriendFile(string role) => Path.Combine(Path.GetTempPath(), "retubed-coop-friend-" + role + ".txt");
        private bool friendAdded;
        private string friendCode;

        private static string OtherCode(string role)
        {
            try { return File.Exists(FriendFile(role)) ? File.ReadAllText(FriendFile(role)) : null; }
            catch (IOException) { return null; }
        }

        // Types the other player's code on the screen's keyboard.
        private int AddFriendPress()
        {
            if (!station.FriendPage) return HubStation.Friends;
            if (epicKey == 0) { epicKey++; return HubStation.AddFriend; }
            if (epicKey <= friendCode.Length) return HubStation.KeyFor(friendCode[epicKey++ - 1]);
            if (epicKey == friendCode.Length + 1) { epicKey++; return HubStation.SaveName; }
            if (epicKey++ < friendCode.Length + 30) return -1;
            if (Friendship.List.Friends.Count != 1) throw new InvalidOperationException("The typed code was not added: " + friendNews);
            EpicPhoto("friends.png");
            friendAdded = true;
            epicKey = 0;
            return HubStation.FriendBack;
        }

        private int FriendPress(long now)
        {
            bool hosting = EpicRole.EndsWith("host");
            string own = hosting ? "host" : "guest", other = hosting ? "guest" : "host";
            if (epicAt == 0)
            {
                if (Friendship.Me == null) return -1;
                epicAt = now;
                Config.SaveOnConfigSet = false;
                playerName.Value = hosting ? "Trial Host" : "Trial Guest";
                File.WriteAllText(FriendFile(own), Friendship.Code);
            }
            if (now - epicAt > 120000) throw new TimeoutException($"Friend trial {own} step {epicStep}: {message} / {EpicNet.Problem}");
            friendCode ??= OtherCode(other);
            if (friendCode == null) return -1;
            bool met = session != null && session.Tracks.Count == 1;
            if (hosting)
                switch (epicStep)
                {
                    case 0:
                        if (session != null) { if (!EpicNet.FriendsOnly) throw new InvalidOperationException("Not a friends room."); EpicPass("host opened a friends room", now); return -1; }
                        if (entering) return -1;
                        if (!station.HostPage) return HubStation.Host;
                        if (epicKey++ < 30) return -1;
                        epicKey = 0;
                        EpicPhoto("host-choices.png");
                        return HubStation.HostFriends;
                    case 1: if (met) EpicPass("host sees somebody arrive", now); return -1;
                    case 2:
                        if (met) return -1;
                        if (Friendship.Add(friendCode) != "Added. They need to add you too.") throw new InvalidOperationException("Could not add the friend.");
                        EpicPass("host turned away somebody who is not on the list, and adds them now", now);
                        return -1;
                    case 3: if (met) EpicPass("host sees the friend arrive", now); return -1;
                    case 4:
                        if (!met) throw new InvalidOperationException("The friend had to leave.");
                        if (now - epicAt < 14000) return -1;
                        foreach (ulong id in session.Tracks.Keys) if (!Friendship.Is(session, id)) throw new InvalidOperationException("The friend has no proof.");
                        if (Friendship.List.Friends[0].Name != "Trial Guest") throw new InvalidOperationException("The friend's name was not kept.");
                        EpicPass("host keeps the friend, " + Friendship.List.Friends[0].Name, now);
                        return -1;
                    case 5: if (!met || now - epicAt > 40000) { epicStep++; FinishAloneTrial(); } return -1;
                    default: return -1;
                }
            if (!friendAdded) return AddFriendPress();
            switch (epicStep)
            {
                case 0:
                case 2:
                    if (session != null) { if (met && arrived) EpicPass(epicStep == 0 ? "guest found the friend's room" : "guest is back in the friend's room", now); return -1; }
                    if (entering || discovery != null || now - epicAt < 3000) return -1;
                    if (!station.RoomPage) return HubStation.Join;
                    for (int i = 0; i < HubStation.RoomRows; i++)
                        if (station.RoomAt(HubStation.FirstRoom + i) is { Compatible: true, Friend: true })
                        {
                            if (epicKey++ < 60) return -1;
                            epicKey = 0;
                            EpicPhoto("friend-room.png");
                            return HubStation.FirstRoom + i;
                        }
                    return -1;
                case 1:
                    if (session != null) return -1;
                    if (!message.StartsWith("Only friends")) throw new InvalidOperationException("Left for another reason: " + message);
                    EpicPass("guest had to leave: " + message, now);
                    return -1;
                case 3:
                    if (session == null) throw new InvalidOperationException("The friend had to leave: " + message);
                    if (now - epicAt < 18000) return -1;
                    EpicPass("guest may stay", now);
                    FinishAloneTrial();
                    return -1;
                default: return -1;
            }
        }
    }
}
