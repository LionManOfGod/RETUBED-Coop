using System;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignTravel
    {
        // A level that began on another PC. Everything that the map depends on is as it was there.
        internal sealed class KeptLevel
        {
            internal int Seed;
            internal uint Options, Rooms;
            internal FacilityRun.StagePointer At;
            internal object Scores;

            internal static KeptLevel Of(PoseSession session)
            {
                var run = Facility.Run;
                return new KeptLevel { Seed = run.seed, Options = session.CampaignOptions, Rooms = session.RoomEligibility, At = run.currentStage, Scores = CampaignTransit.Finished(run) };
            }

            internal void Restore(FacilityRun run)
            {
                run.currentStage = At;
                var level = run.GetCurrentLevel() ?? throw new InvalidOperationException("The level to go on with is not in this campaign.");
                try { CampaignTransit.Refill(run, Scores); }
                catch (Exception error) { Debug.LogWarning("[Campaign] Goes on without the scores of the levels before. " + error.Message); }
                Debug.Log($"[Campaign] Goes on in {level.level.RefId} at {At.biome}/{At.stage}, seed {level.seed}.");
            }
        }

        internal KeptLevel Kept;
        // The first level of this session is one that goes on: no new kit, and nothing new where the players have been.
        internal bool GoesOn;
        internal Func<Vector3, bool> Visited;
        private bool FirstOfKept => GoesOn && network.StageNumber == 0;

        internal bool LaunchKept()
        {
            if (client || PanelGrinding || Kept == null || network.CampaignSeed.HasValue || !network.PartyReady) return false;
            var catalog = Campaigns();
            network.NextRaid = PoseSession.RaidSquads.Off;
            goNow = true;
            try { Load(Kept.Seed, false, 0, catalog[CampaignRoute.Index(Kept.Options, catalog.Length)], (Kept.Options & 1) != 0); }
            finally { goNow = false; }
            return PanelGrinding;
        }
    }
}
