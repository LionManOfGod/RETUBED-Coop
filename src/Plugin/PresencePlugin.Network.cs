using System.Threading.Tasks;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private Task<TailnetClient.Result> networkCheck;
        private HubStation checkingStation;
        private long nextAppCheck;
        private bool needsRefresh;

        private bool NetworkIdle => menu && !smoke && session == null && discovery == null && !entering &&
            pendingShopReturn == null && menuShopWaitUntil == 0 && station != null && station.Visible &&
            !station.Machine.Extruding && campaign?.PanelGrinding != true;

        private const int DefaultRetryMs = 15000;
        private Task<TailnetClient.Result> defaultCheck;
        private bool networkChosen, defaultTried;
        private long nextDefaultCheck;

        // Rooms use Tailscale unless the player picks LAN. While Tailscale is not ready the
        // station stays on LAN and looks again now and then.
        private void DefaultNetwork(long now)
        {
            if (smoke || ownTrial != null && !NetworkTrial && !EpicTrial || networkChosen || privateRoom != null || internet) return;
            if (networkChoice.Value == Networks.LAN) { networkChosen = true; return; }
            if (TryInternet(now)) return;
            if (defaultCheck == null)
            {
                if (now < nextDefaultCheck || !NetworkIdle || !station.Front || !TailnetClient.Installed || EpicTrial) return;
                if (!defaultTried) message = "Checking Tailscale...";
                defaultCheck = NetworkTrial && !defaultTried ? Task.FromResult(new TailnetClient.Result("Connect Tailscale first.")) :
                    Task.Run(() => TailnetClient.Run(false,true));
                return;
            }
            if (!defaultCheck.IsCompleted) return;
            var result = defaultCheck.Status == TaskStatus.RanToCompletion ? defaultCheck.Result : null;
            defaultCheck = null;
            nextDefaultCheck = now + DefaultRetryMs;
            bool first = !defaultTried;
            defaultTried = true;
            if (!NetworkIdle || !station.Front) return;
            if (result?.Room != null) SelectNetwork(result.Room);
            else if (first) message = "Using LAN. " + (result?.Message ?? "Could not check Tailscale.");
        }

        // The first answer takes a moment. Until then a room could open on the wrong network.
        private bool DefaultPending => !smoke && (ownTrial == null || NetworkTrial || EpicTrial) && !networkChosen && !defaultTried &&
            privateRoom == null && !internet && (InternetPending || TailnetClient.Installed);

        private void SelectNetwork(PrivateRoom room, bool epic = false)
        {
            if (!NetworkIdle) return;
            needsRefresh = false;
            privateRoom = room;
            internet = epic;
            ticketAvailable = false;
            nextTicketCheck = 0;
            message = epic ? "Ready. Host a room or join one." : room == null ? "LAN selected" : "Tailscale selected";
            station.SetNetwork(NetName);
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
                networkChosen = true;
                networkChoice.Value = Networks.Tailscale;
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
            if (PickInternet(action)) return true;
            long now = System.DateTime.UtcNow.Ticks;
            if (action < 0 && now >= nextAppCheck)
            {
                nextAppCheck = now + 2 * System.TimeSpan.TicksPerSecond;
                station.RefreshAppLabel();
            }
            if (action == HubStation.Lan)
            {
                checkingStation = null;
                networkChosen = true;
                networkChoice.Value = Networks.LAN;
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
