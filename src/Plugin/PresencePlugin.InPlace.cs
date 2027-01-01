using System;
using System.Linq;
using System.Collections.Generic;
using System.Net;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    internal sealed partial class CampaignTravel
    {
        internal static readonly bool InPlaceTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_INPLACE") == "1";
        internal static bool InPlaceEnabled;
        private DoorPieces retainedPieces;
        private bool transferRaid;
        private readonly List<(SosigProfile Profile, AIManager.Team Team)> population = new();

        private void RememberPopulation(Sosig actor)
        {
            if (InPlaceEnabled && actor.profile && population.Count < 512 && !population.Contains((actor.profile, actor.team)))
                population.Add((actor.profile, actor.team));
        }

        internal sealed class Continuation
        {
            internal Facility Facility;
            internal DoorPieces Pieces;
            internal RaidMode Raid;
            internal int Seed;
            internal uint Options, Rooms;
            internal uint Layout, Alarm, Remaining;
            internal Dictionary<RaidBots.Kind, (int Number, Vector3 At)[]> Squads;
            internal ItemState[] Loose;
            internal CombatItems Catalog;
            internal bool Started;
            private Player held;
            private bool protectedBefore, walking;

            internal void Hold(Player actor)
            {
                if (!actor) return;
                held = actor;
                protectedBefore = actor.invincible;
                actor.invincible = true;
                walking = actor.LocomotionController && actor.LocomotionController.enabled;
                if (walking) actor.LocomotionController.enabled = false;
            }

            internal void Release()
            {
                if (!held) return;
                held.invincible = protectedBefore;
                if (walking && held.LocomotionController) held.LocomotionController.enabled = true;
                held = null;
            }
            internal long NextReport;
            internal List<(SosigProfile Profile, AIManager.Team Team, Vector3 At)> Guards = new();
            internal FacilityLoot Loot;
        }

        // Remote tracks expire before the connection timeout. Retain one frame per facility.
        private Facility observed;
        private readonly List<EnemySnapshot> rememberedActors = new();
        private readonly List<ItemState> rememberedLoose = new();
        internal void RememberScene(PoseSession session, SharedItems shared, long now)
        {
            if (!client || !generated || shared == null || !session.Playing ||
                !session.Tracks.TryGetValue(session.HostId, out var host) || now - host.ReceivedAt > 300) return;
            observed = generated;
            rememberedActors.Clear();
            foreach (var track in session.Enemies.Values) rememberedActors.Add(track.Latest);
            rememberedLoose.Clear();
            foreach (var item in shared.States()) if (item.Owner == 0 && item.Pose.IsValid) rememberedLoose.Add(item);
        }

        internal Continuation CapturePopulation(PoseSession session, CombatItems catalog)
        {
            if (!generated || generated != observed || !generated.levelGen.DoneGenerating || !Singleton<AIManager>.I) return null;
            var result = new Continuation { Facility = generated, Loot = Loot, Layout = fingerprint };
            var models = new Dictionary<uint, (SosigProfile Profile, AIManager.Team Team)>();
            foreach (var candidate in population)
                if (candidate.Profile && candidate.Profile.SosigBody.TryGetAsset(out var body) && catalog.TryGetId(body, out var id))
                    models[id] = candidate;
            foreach (var state in rememberedActors)
            {
                if (state.Dead || state.Bot != 0 || !models.TryGetValue(state.Body, out var model)) continue;
                var p = state.Links[0];
                if (NavMesh.SamplePosition(new Vector3(p.X,p.Y,p.Z), out var floor, 3, NavMesh.AllAreas))
                    result.Guards.Add((model.Profile, model.Team, floor.position));
            }
            Debug.Log($"[InPlace] Matched {result.Guards.Count} living guards from {rememberedActors.Count} records.");
            result.Catalog = catalog;
            result.Loose = rememberedLoose.ToArray();
            result.Pieces = Doors.ReleasePieces();
            result.Seed = Facility.Run.seed;
            result.Options = session.CampaignOptions;
            result.Rooms = session.RoomEligibility;
            if (session.Raid)
            {
                result.Raid = Raid;
                result.Alarm = session.ExitAlarm.State;
                result.Remaining = session.ExitAlarm.Remaining;
                result.Squads = rememberedActors.Where(e => e.BotNumber != 0)
                    .GroupBy(e => (RaidBots.Kind)e.BotKind).ToDictionary(g => g.Key,
                        g => g.Where(e => !e.Dead).Select(e => (e.BotNumber, Floor(e.Links[0]))).ToArray());
                Vector3 Floor(TrackedPose p)
                {
                    var at = new Vector3(p.X, p.Y, p.Z);
                    return NavMesh.SamplePosition(at, out var floor, 3, NavMesh.AllAreas) ? floor.position : at;
                }
                transferRaid = true;
            }
            return result;
        }

        private uint? originalLayout;

        internal void ResumeHere(Continuation from, KeptLevel level, long now)
        {
            if (!from.Facility || Facility.Run.seed != from.Seed || network.CampaignSeed.HasValue != client)
                throw new InvalidOperationException("Facility changed while switching hosts.");
            retainedPieces = from.Pieces;
            Kept = level;
            loading = GoesOn = launched = true;
            originalLayout = from.Layout;
            if (client) return;
            network.CaptureRoomEligibility = () => from.Rooms;
            network.StartCampaign(from.Seed, now, from.Options);
            Facility.Run.config.disableRepopulation = false;
            if (from.Raid != null)
            {
                Raid.Returning = from.Squads;
                Raid.ResumeAlarm(from.Alarm, from.Remaining, now);
            }
            from.Loot.RestoreHidden(from.Catalog, from.Loose, Visited);
            int seed = from.Seed;
            foreach (var guard in from.Guards)
                Singleton<AIManager>.I.SpawnSosig(guard.Profile, guard.At, Quaternion.identity, guard.Team, false, ++seed);
        }
    }

    public sealed partial class PresencePlugin
    {
        private CampaignTravel.Continuation sameScene;
        private bool ForceFallback => ownTrial != null && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_INPLACE") == "fallback";
        private static readonly IPAddress TrialAddress = IPAddress.Parse("127.0.0.3");
        private long sameSceneSince;

        private bool WaitInPlace(long now)
        {
            try
            {
                if (ForceFallback || now - sameSceneSince > 20000 || !sameScene.Facility || FLSceneManager.IsLoadingNewScene)
                    throw new TimeoutException("Facility was unavailable.");
                // The former host can still be bound on this machine while returning to the Hub.
                var bind = ownTrial != null ? TrialAddress : IPAddress.Any;
                if (session == null && discovery == null)
                {
                    if (now - sameSceneSince < 900) return true;
                    roomCode = hop.Card.Selector;
                    var key = hop.Host ? Guid.NewGuid() : Guid.Empty;
                    discovery = new HubDiscovery(bind, RoomFingerprint(), roomCode, key, null);
                    if (hop.Host) Connect(bind, null, key, true);
                }
                if (discovery != null)
                {
                    var endpoint = discovery.Poll(now, out var id);
                    if (endpoint != null)
                    {
                        discovery.Dispose();
                        discovery = null;
                        Connect(bind, endpoint, id, true);
                    }
                }
                if (session == null) return true;
                var actor = Singleton<Player>.I;
                session.Pump(now);
                if (!session.CampaignSeed.HasValue)
                {
                    var head = Capture(actor.Head);
                    session.Publish(new PoseFrame(sequence++, session.PacketTime(now), head, head, head));
                    // The guest needs the new host's account scope before it can register its profile.
                    if (!guest) session.PublishBalances(wallets);
                    TickTakeover(now, -1);
                    if (!takeover.Launched)
                    {
                        if (now >= sameScene.NextReport)
                        {
                            sameScene.NextReport = now + 2000;
                            Debug.Log($"[InPlace] Gathering guest={guest} tracks={session.Tracks.Count} ready={session.PartyReady} records={takeover.Others.Count}.");
                        }
                        return true;
                    }
                }
                if (!sameScene.Started)
                {
                    if (!OwnSaves.Active) throw new InvalidOperationException("Expected a local campaign profile.");
                    if (!guest)
                    {
                        orders.Open(beforeGuest, false);
                        beforeGuest = null;
                        foreach (var id in takeover.Others.Keys) squad.Join(id, actor.MaxHealth);
                        if (sameScene.Raid != null)
                        {
                            session.KeptSquads = takeover.Others.ToDictionary(o => o.Key, o => o.Value.Squad);
                            session.KeptSquads[session.LocalId] = takeover.Squad;
                            session.KeptStarts = takeover.Plan.Starts;
                            session.KeptRooms = takeover.Plan.Rooms;
                            RaidMode.WithBots = takeover.Plan.Bots;
                            session.NextRaid = PoseSession.RaidSquads.Kept;
                        }
                        inherited = takeover.Plan;
                        inherited.Round++;
                        plan = null;
                    }
                    if (sameScene.Raid == null) leads = !guest;
                    local = squad.Join(session.LocalId, actor.MaxHealth);
                    campaign.Visited = at => trail.Near(at, 4);
                    campaign.ResumeHere(sameScene, takeover.Level, now);
                    sameScene.Started = true;
                    Debug.Log("[InPlace] Started the existing stage.");
                }
                if (campaign.Wait(session, guest, now, LeaveScene)) return true;
                if (!session.Playing) return true;
                LostHostGuard.End();
                EndHop("Continued in the loaded facility.");
                sameScene.Release();
                takeover.InPlace = true;
                sameScene = null;
                Debug.Log("[InPlace] Retained the live facility.");
                return false;
            }
            catch (Exception error)
            {
                Debug.LogWarning("[InPlace] Reloading through the Hub. " + error);
                sameScene.Release();
                sameScene.Pieces?.Dispose();
                if (campaign == null) sameScene.Raid?.Dispose();
                if (ForceFallback) Debug.Log("[InPlace] Deliberately testing the ordinary reload.");
                sameScene = null;
                takeover.Launched = false;
                bool opens = hop.Host;
                takeover.Since = -1;
                takeover.Others.Clear();
                StartHop(opens, false, "");
                hop.OpenAfter = opens ? 0 : 35000;
                hop.Meet = true;
                lostHubAt = now;
                StartCoroutine(ReturnAfterFailedLoad(true));
                return true;
            }
        }
    }
}
