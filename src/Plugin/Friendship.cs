using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace RetubedCoop
{
    // This player's friend code and the friends they added. A friend is somebody this player added.
    // The other one adds this player for the way back.
    internal static class Friendship
    {
        private static Task<FriendIdentity> opening;
        internal static FriendIdentity Me { get; private set; }
        internal static FriendList List { get; private set; }
        internal static string Problem { get; private set; } = "";

        internal static void Open(string folder)
        {
            if (opening != null || Me != null) return;
            try { List = new FriendList(Path.Combine(folder, "friends.txt")); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Fail(error); }
            opening = Task.Run(() => FriendIdentity.Open(Path.Combine(folder, "friend-key.xml")));
        }

        private static void Fail(Exception error)
        {
            Problem = "Your friends file cannot be read.";
            Debug.LogWarning("[Friends] " + error.GetType().Name + ": " + error.Message);
        }

        internal static void Update()
        {
            if (opening?.IsCompleted != true) return;
            if (opening.Status == TaskStatus.RanToCompletion) { Me = opening.Result; Debug.Log("[Friends] Ready."); }
            else Fail(opening.Exception.GetBaseException());
            opening = null;
        }

        internal static string Code => Me == null ? null : FriendIdentity.Show(Me.Code);

        internal static bool Is(PoseSession session, ulong id) => session?.CodeOf(id) is { } code && List?.Find(code) != null;

        // What the friends page says after trying to add a code.
        internal static string Add(string typed, string name = "")
        {
            if (List == null || Me == null) return "Friends are not ready yet.";
            string code = FriendIdentity.Read(typed);
            if (code == null) return "That is not a friend code.";
            if (code == Me.Code) return "That is your own code.";
            if (List.Find(code) != null) return "Already on your list.";
            try { return List.Add(code, Me.Code, name) ? "Added. They need to add you too." : "Your list is full."; }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Fail(error); return "Could not save your list."; }
        }

        internal static void Remove(string code)
        {
            try { List?.Remove(code); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Fail(error); }
        }

        internal static void Toggle(PoseSession session, ulong id)
        {
            if (!(session.CodeOf(id) is { } code) || List == null) return;
            if (List.Find(code) != null) Remove(code); else Add(code, session.NameOf(id) ?? "");
        }

        internal static void Seen(PoseSession session)
        {
            if (List == null) return;
            foreach (ulong id in session.Tracks.Keys)
                if (session.CodeOf(id) is { } code && List.Find(code) != null && session.NameOf(id) is { } name)
                    try { List.Seen(code, name); }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Fail(error); }
        }

        // What a friends room shows Epic instead of the host's code.
        internal static string RoomTag(string code)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.ASCII.GetBytes("LionMan Coop friends room " + code)), 0, 16).Replace("-", "");
        }

        internal static bool Hosts(string tag)
        {
            if (List != null && tag.Length == 32) foreach (var friend in List.Friends) if (RoomTag(friend.Code) == tag) return true;
            return false;
        }
    }
}
