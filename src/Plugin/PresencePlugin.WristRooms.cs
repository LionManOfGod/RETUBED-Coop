using System;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // Leaving a room and finding one from the wrist menu.
    public sealed partial class PresencePlugin
    {
        private RoomPage roomPage;
        private bool leaveAsked;
        internal static System.Collections.Generic.List<RoomBrowser.Room> TrialRooms;

        private void UpdateRoomPage(long now)
        {
            if (session != null || !menu && ownTrial == null || smoke || returningAfterFailure || FLSceneManager.IsLoadingNewScene || !Singleton<Player>.I)
            {
                roomPage?.Dispose();
                roomPage = null;
                return;
            }
            roomPage ??= new RoomPage { AutoClothes = customClothes };
            bool hub = station != null && station.Visible;
            roomPage.Rooms = hub ? station.AllRooms : null;
            if (TrialRooms != null && hub) roomPage.Rooms = TrialRooms;
            roomPage.Busy = discovery != null || entering || !NetworkIdle || matching || autoHost;
            roomPage.Note = !hub ? "Go to the Hub to see and join rooms." : roomPage.Busy ? message : !station.Browse ? "LAN rooms need their code. Use the screen in the Hub." :
                station.RoomMessage ?? "Looking for open rooms...";
            OfferMods();
            roomPage.Kinds = !hub || roomPage.Busy ? null : TrialKinds ?? HostKinds(internet, Friendship.Me != null && Friendship.List != null);
            roomPage.Description = internet || privateRoom != null ? RoomAbout.Clean(roomAbout.Value) : "";
            roomPage.Refresh = () => nextSearch = System.Math.Min(nextSearch, lastSearch + 2000);
            roomPage.Update(now);
        }

        internal static (int, string)[] TrialKinds;
        internal static (int, string)[] HostKinds(bool internet, bool friends)
        {
            if (!internet) return new[] { (HubStation.Host, "Host\n<size=75%>Whoever has the code can join</size>") };
            var kinds = new System.Collections.Generic.List<(int, string)> { (HubStation.HostPublic, "Public\n<size=75%>Anyone can join</size>") };
            if (friends) kinds.Add((HubStation.HostFriends, "Friends\n<size=75%>Only people you added</size>"));
            kinds.Add((HubStation.HostCode, "Private\n<size=75%>Whoever has the code can join</size>"));
            return kinds.ToArray();
        }

        private string LeaveText()
        {
            string room = guest ? "" : session?.LeaderHere == true ? $"The others go to {session.NameOf(session.LeaderId) ?? "the leader"}'s PC. " : "The room closes for everybody. ";
            return session == null || !session.CampaignSeed.HasValue ? room + "You stay in your Hub." : session.Resting ? room + "Your run is saved." :
                session.Sandbox ? room + "You go back to the Hub." : room + "You lose this run and what you carry.";
        }

        private void LeaveFromWrist()
        {
            if (session == null || FLSceneManager.IsLoadingNewScene || campaign?.PanelGrinding == true || session.Returning) return;
            if (!session.CampaignSeed.HasValue) { leaveAsked = true; return; }
            if (session.Resting)
            {
                var score = UnityEngine.Object.FindFirstObjectByType<FacilityScoreboard>();
                if (score) score.ButtonExitToHub();
                return;
            }
            if (!session.Playing) return;
            // The guests hear it at once. They would wait a minute for a host who went silent.
            session.DisconnectHub();
            ForgetRoom();
            try { LostHostGuard.Begin(); }
            catch (Exception error) { Logger.LogWarning("Could not guard the outgoing facility. " + error.Message); }
            try { StopSession(); }
            catch { LostHostGuard.End(); throw; }
            leftOnPurpose = message = "You left the room.";
            lostHubAt = clock.ElapsedMilliseconds;
            Logger.LogInfo("[Hub] Left the room from the wrist menu, in a level.");
            StartCoroutine(ReturnAfterFailedLoad(false));
        }
    }
}
