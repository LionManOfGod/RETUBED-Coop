using System;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private HubLanding landing;
        private HubManager landingTried;
        private float nextLandingLook;
        private HubStations stations;
        private StationDesk desk;
        private HubRecyclers recyclers;
        private PoseSession deskSession;
        internal static long Clock => walker.clock.ElapsedMilliseconds;

        private void CloseStations()
        {
            desk?.Dispose();
            recyclers?.Dispose();
            recyclers = null;
            stations?.Dispose();
            desk = null;
            stations = null;
            deskSession = null;
        }

        private void UpdateStations()
        {
            if (landing == null || !landing.Hub) return;
            var player = Singleton<Player>.I;
            if (!OwnSaves.Active || smoke || !player || !Singleton<InventoryManager>.I) return;
            try
            {
                FriendVendo.Now ??= () => Clock;
                stations ??= new HubStations(landing) { Choose = (use, who) => sharing[use].Value = who };
                var room = session != null && !session.Playing && session.LocalId != 0 ? session : null;
                if (room != deskSession || desk == null && room != null && shared != null)
                {
                    desk?.Dispose();
                    desk = room == null || shared == null ? null : new StationDesk(room, shared.Catalog, stations.Machine, guest);
                    recyclers?.Dispose();
                    recyclers = desk == null ? null : new HubRecyclers(room, shared, stations, guest,
                        item => Handovers.Echo(item) || hubLoans?.Away(item) == true || handovers?.Returning(item) == true);
                    deskSession = room;
                }
                desk?.Update();
                recyclers?.Update(Clock);
                stations.Update(room, shared?.Catalog, player, Clock, handovers == null ? null : handovers.Borrowed);
            }
            catch (Exception error)
            {
                Logger.LogError("[Station] " + error);
                CloseStations();
                stationsBroken = true;
            }
        }
        private bool stationsBroken;

        // Every Hub gets the longer landing, with and without a session.
        private void UpdateLanding()
        {
            if (landing != null && !landing.Hub) { CloseStations(); landing.Dispose(); landing = null; stationsBroken = false; }
            landing?.OpenEyes();
            if (landing != null && !stationsBroken) UpdateStations();
            if (landing != null || Time.unscaledTime < nextLandingLook) return;
            nextLandingLook = Time.unscaledTime + .5f;
            var hub = Present.First<HubManager>();
            if (!hub || hub == landingTried) return;
            landingTried = hub;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                landing = new HubLanding(hub);
                Logger.LogInfo($"[Landing] The Facility landing reaches over the tracks ({clock.ElapsedMilliseconds} ms).");
            }
            catch (Exception error)
            {
                // The Hub works as it always did without it.
                Logger.LogWarning("[Landing] " + error);
            }
        }
    }
}
