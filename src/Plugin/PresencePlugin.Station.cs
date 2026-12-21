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
        private bool menu, trialGuest, spawning, arrived;
        private long deadline, nextLookup;
        private string message = "Touch a button and pull the trigger", profileFolder;
        private Guid launchId;
        private uint roomCode;
        private int trialStep;
        private bool trialDisconnected;
        private static readonly int[] TrialJoin = { HubStation.Join, 0, 1, 2, 3, 4, 5, 11 };

        private void CloseStation()
        {
            station?.Dispose();
            station = null;
            discovery?.Dispose();
            discovery = null;
        }

        private void UpdateStation(long now)
        {
            if (station == null || !station.Visible)
            {
                if (now < nextLookup) return;
                nextLookup = now + 500;
                var hub = UnityEngine.Object.FindFirstObjectByType<HubManager>();
                if (!hub || !hub.mainExtruder || !Singleton<Player>.I) return;
                station?.Dispose();
                station = new HubStation(hub.mainExtruder, Singleton<Player>.I, smoke);
            }
            var actor = Singleton<Player>.I;
            if (!actor) return;
            int simulate = -1;
            if (smoke && session == null && discovery == null && !station.Machine.Extruding)
            {
                if (trialGuest && trialStep < TrialJoin.Length) simulate = TrialJoin[trialStep++];
                if (!trialGuest && trialStep++ == 0) simulate = HubStation.Host;
            }
            if (smoke && trialGuest && arrived && !trialDisconnected) simulate = HubStation.Disconnect;
            bool ranges = session != null && !guest && campaign != null && session.ProfilesReady &&
                session.Tracks.Count > 0 && !session.CampaignSeed.HasValue;
            int action = station.Input(actor, session != null || discovery != null, message, simulate, ranges);
            if (ranges && (action == HubStation.Range || action == HubStation.LargeRange))
            {
                if (!campaign.LaunchRange(action == HubStation.Range)) message = "Range unavailable";
                return;
            }
            if (action == HubStation.Disconnect || session?.HubClosed == true)
            {
                if (smoke && trialGuest)
                {
                    trialDisconnected = true;
                    trialStep = 0;
                    Debug.Log("[Hub] Guest pressed Disconnect.");
                }
                bool closed = session?.HubClosed == true;
                if (!closed) session?.DisconnectHub();
                StopSession();
                message = closed ? "Host disconnected" : "Disconnected";
                return;
            }
            var bind = smoke ? IPAddress.Loopback : IPAddress.Any;
            try
            {
                if (action == HubStation.Host)
                {
                    roomCode = smoke ? 123456 : 100000 + BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0) % 900000;
                    Guid key = Guid.NewGuid();
                    discovery = new HubDiscovery(bind, RoomFingerprint(), roomCode, key);
                    Connect(bind, null, key, true);
                    Debug.Log("[Hub] Hosting from respawner station.");
                }
                else if (action == HubStation.Join)
                {
                    discovery = new HubDiscovery(bind, RoomFingerprint(), station.Code, Guid.Empty);
                    message = "Looking for room " + station.Code.ToString("D6");
                    deadline = now + 12000;
                }
                if (discovery != null && (session == null || session.Tracks.Count < PoseSession.MaxPeers))
                {
                    var endpoint = discovery.Poll(now, out var key);
                    if (endpoint != null)
                    {
                        discovery.Dispose();
                        discovery = null;
                        Connect(bind, endpoint, key, true);
                        deadline = now + 12000;
                        message = "Joining room...";
                    }
                }
            }
            catch (System.Net.Sockets.SocketException error) when (!smoke)
            {
                Logger.LogWarning(error);
                StopSession();
                message = "LAN unavailable. Check network or ports.";
                return;
            }
            if (session != null && !guest)
            {
                message = $"Room {roomCode}     /     {1 + session.Tracks.Count} of 4 players";
                return;
            }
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
                message = arrived ? "Connected     /     " + (1 + session.Tracks.Count) + " of 4 players" : "Spawning...";
            }
            else if ((session != null || discovery != null) && now >= deadline)
            {
                StopSession();
                message = "Room unavailable. Check code and LAN.";
                if (smoke) throw new TimeoutException(message);
            }
        }
    }
}
