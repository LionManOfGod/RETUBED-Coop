using System.Net.Sockets;
using System.Threading.Tasks;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private RoomBrowser browser;
        private BepInEx.Configuration.ConfigEntry<string> roomAbout;
        private string OwnAbout => RoomAbout.Clean(serving ? serverAbout.Value : roomAbout.Value);
        private Task<TailnetClient.Result> roomCheck;
        private bool roomsChecked;

        // Runs only while the Join page is open. Reading the Tailscale list
        // again each time also picks up newly shared PCs.
        private void UpdateRooms(long now)
        {
            station.Browse = !smoke && (internet || (ownTrial != null ? privateRoom != null : TailnetClient.Installed));
            if (TrialRooms != null)
            {
                station.Browse = true;
                if (NetworkIdle) { station.ShowRooms(TrialRooms); station.RoomMessage = "Choose a room"; }
                return;
            }
            if (!station.RoomPage || !NetworkIdle)
            {
                CloseRooms();
                return;
            }
            if (internet) { ListInternet(now); return; }
            if (!roomsChecked)
            {
                roomsChecked = true;
                station.RoomMessage = "Checking Tailscale...";
                var trial = ownTrial != null ? privateRoom : null;
                roomCheck = trial != null ? Task.FromResult(new TailnetClient.Result(null,trial)) :
                    Task.Run(() => TailnetClient.Run(false,true));
            }
            if (roomCheck?.IsCompleted == true)
            {
                var result = roomCheck.Status == TaskStatus.RanToCompletion ? roomCheck.Result : null;
                roomCheck = null;
                station.RoomMessage = result?.Message ?? "Could not check Tailscale.";
                if (result?.Room != null)
                {
                    try { browser = new RoomBrowser(result.Room,RoomFingerprint()); }
                    catch (SocketException error)
                    {
                        Logger.LogWarning(error);
                        station.RoomMessage = "Check Tailscale and ports";
                    }
                }
            }
            if (browser == null) return;
            try { browser.Poll(now); }
            catch (SocketException error)
            {
                Logger.LogWarning(error);
                browser.Dispose();
                browser = null;
                station.ShowRooms(null);
                station.RoomMessage = "Check Tailscale and ports";
                return;
            }
            int count = browser.Rooms.Count;
            station.RoomMessage = count == 0 ? "Looking for open rooms..." : "Choose a room";
            station.ShowRooms(browser.Rooms);
        }

        // Join through the same checked path as a typed code.
        private RoomBrowser.Room PickRoom(RoomBrowser.Room room)
        {
            if (TrialRooms != null) return room;
            if (internet) return room?.Compatible == true && NetworkIdle ? room : null;
            var network = browser?.Network;
            if (room == null || network == null || !room.Compatible || !NetworkIdle) return null;
            CloseRooms();
            SelectNetwork(network);
            Debug.Log("[Hub] Joining a listed Tailscale room.");
            return room;
        }

        private void CloseRooms()
        {
            browser?.Dispose();
            browser = null;
            roomCheck = null;
            roomsChecked = false;
            nextSearch = 0;
            station?.ShowRooms(null);
        }
    }
}
