using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Footlong;
using Footlong.Serialization;
using Newtonsoft.Json;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignTransit
    {
        // Preserve scoreboard inputs only. Extracted items already belong to
        // their accounts and must never be deposited by a restored result.
        private sealed class CompletedLevel
        {
            public FacilityRun.StagePointer From, To;
            public int Seed;
            public FacilityScore Score;
        }

        private static CompletedLevel[] Scores(FacilityRun run)
        {
            return run.bakedCampaign.SelectMany(b => b.levels)
                .Where(level => level != null && level.played && level.results != null)
                .Select(level => new CompletedLevel {
                    From = level.pointer, To = level.results.nextStage, Seed = level.seed,
                    Score = level.results.score
                }).ToArray();
        }

        // The levels before this one, for a run that goes on at another PC.
        internal static object Finished(FacilityRun run) => new Snapshot { Version = 4, Stage = 65535, Completed = Scores(run), TotalScore = run.GetTotalScore() };
        internal static void Refill(FacilityRun run, object finished)
        {
            if (finished is Snapshot { Completed: { Length: > 0 } } saved) RestoreScores(run, saved);
        }

        private static FacilityRun.Level FindLevel(FacilityRun run,FacilityRun.StagePointer pointer)
        {
            if ((uint)pointer.biome < run.bakedCampaign.Length)
            {
                var levels = run.bakedCampaign[pointer.biome].levels;
                if ((uint)pointer.stage < levels.Length && levels[pointer.stage] != null)
                    return levels[pointer.stage];
            }
            throw new InvalidDataException("Invalid campaign history stage.");
        }

        private static void RestoreScores(FacilityRun run,Snapshot saved)
        {
            if (saved.Version == 1) return;
            var history = saved.Completed;
            if (history == null || history.Length == 0 || history.Length > run.bakedCampaign.Sum(b => b.levels.Length))
                throw new InvalidDataException("Missing or excessive campaign scores.");
            var levels = new Dictionary<FacilityRun.Level,CompletedLevel>();
            foreach (var row in history)
            {
                if (row?.Score == null || row.Score.died)
                    throw new InvalidDataException("Missing successful level score.");
                var level = FindLevel(run,row.From);
                if (level.seed != row.Seed || level.level.RefId != row.Score.level.RefId ||
                    level.weather.RefId != row.Score.weather.RefId || run.config.mode.RefId != row.Score.gameMode.RefId ||
                    levels.ContainsKey(level) || level == run.GetCurrentLevel())
                    throw new InvalidDataException("Saved score does not match the campaign map.");
                levels.Add(level,row);
            }
            // Walk backwards from the destination. A resumed v1 run or a guest
            // joining mid-campaign may have only the most recent part of a run.
            var cursor = run.GetCurrentLevel();
            for (int i=0;i<history.Length;i++)
            {
                var previous = levels.Where(p => FindLevel(run,p.Value.To) == cursor).ToArray();
                if (previous.Length != 1) throw new InvalidDataException("Broken campaign score route.");
                cursor = previous[0].Key;
                levels.Remove(cursor);
            }
            foreach (var row in history)
            {
                var level = FindLevel(run,row.From);
                level.played = true;
                level.results = new FacilityRun.Level.Results {
                    endType = FacilityRun.Level.Results.End.Extracted,
                    nextStage = row.To, score = row.Score,
                    extractedLoot = new List<CompoundObjectState>()
                };
            }
            VerifyScores(run,saved);
        }

        private static void VerifyScores(FacilityRun run,Snapshot saved)
        {
            var settings = SaveManager.GetJsonSettings();
            if (run.GetTotalScore() != saved.TotalScore ||
                JsonConvert.SerializeObject(Scores(run),settings) != JsonConvert.SerializeObject(saved.Completed,settings))
                throw new InvalidDataException("Campaign score changed during recovery.");
        }
    }
}
