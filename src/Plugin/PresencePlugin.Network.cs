using System.Threading.Tasks;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private Task<TailnetClient.Result> networkCheck;
        private HubStation checkingStation;
        private long nextAppCheck;
        private bool needsRefresh;

        private bool NetworkIdle => menu && !smoke && session == null && discovery == null &&
            pendingShopReturn == null && menuShopWaitUntil == 0 && station != null && station.Visible &&
            !station.Machine.Extruding && campaign?.PanelGrinding != true;

        private void SelectNetwork(PrivateRoom room)
        {
            if (!NetworkIdle) return;
            needsRefresh = false;
            privateRoom = room;
            ticketAvailable = false;
            nextTicketCheck = 0;
            message = room == null ? "LAN selected" : "Tailscale selected";
            station.SetNetwork(room != null);
        }

        private bool CheckNetworkResult()
        {
            if (networkCheck == null || !networkCheck.IsCompleted) return false;
            var task = networkCheck;
            networkCheck = null;
            var owner = checkingStation;
            checkingStation = null;
            if (owner != station || !NetworkIdle || !station.NetworkPage) return false;
            if (task.Status == TaskStatus.RanToCompletion && task.Result.Room != null)
            {
                SelectNetwork(task.Result.Room);
                return true;
            }
            station.NetworkMessage = task.Status == TaskStatus.RanToCompletion
                ? task.Result.Message : "Could not check Tailscale.";
            return false;
        }

        private bool HandleNetwork(int action)
        {
            if (!station.NetworkPage || !NetworkIdle)
            {
                checkingStation = null;
                return false;
            }
            long now = System.DateTime.UtcNow.Ticks;
            if (action < 0 && now >= nextAppCheck)
            {
                nextAppCheck = now + 2 * System.TimeSpan.TicksPerSecond;
                station.RefreshAppLabel();
            }
            if (action == HubStation.Lan)
            {
                checkingStation = null;
                SelectNetwork(null);
            }
            else if (networkCheck == null && (action == HubStation.RefreshTail || action == HubStation.OpenTail))
            {
                checkingStation = station;
                bool open = action == HubStation.OpenTail;
                bool installed = station.AppInstalled;
                if (!open && privateRoom != null)
                {
                    needsRefresh = true;
                    ticketAvailable = false;
                    message = "Network required. Retry or use LAN.";
                }
                station.NetworkMessage = open ? "Opening Tailscale..." : "Checking Tailscale...";
                networkCheck = Task.Run(() => TailnetClient.Run(open,installed));
            }
            return true;
        }
    }
}
