using System;
using System.IO;
using System.Linq;
using System.Text;
using Footlong;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignStorage
    {
        internal string HistoryPath => Path.Combine(slot,"run-history.json");
    }

    internal sealed partial class CampaignTravel
    {
        private string historyPath;
        private bool recordedRun;

        // Native campaign history normally belongs to the transient game
        // profile. Only the co-op host owns the slot and can change its list.
        private void PatchHistory(string path)
        {
            historyPath = path;
            void Hook(string name,string method) => patch.Patch(AccessTools.Method(typeof(Facility),name),
                prefix:new HarmonyMethod(typeof(CampaignTravel),method));
            Hook(nameof(Facility.LoadRunHistory),nameof(LoadHistory));
            Hook(nameof(Facility.SaveRunHistory),nameof(SaveHistory));
            Hook(nameof(Facility.ClearRunHistory),nameof(ClearHistory));
        }

        private Facility.RunHistorySaveData ReadHistory()
        {
            var result = new Facility.RunHistorySaveData();
            if (client || !File.Exists(historyPath)) return result;
            var runs = JsonConvert.DeserializeObject<Facility.HistoricRun[]>(File.ReadAllText(historyPath));
            if (runs == null || runs.Any(r => r.date == default || r.depthBiome < 0 || r.depthLevel < 0))
                throw new InvalidDataException("Invalid campaign run history.");
            result.Runs.AddRange(runs);
            return result;
        }

        private void WriteHistory(Facility.RunHistorySaveData history)
        {
            var bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(history.Runs));
            string temp = historyPath + ".new";
            Directory.CreateDirectory(Path.GetDirectoryName(historyPath));
            using (var file = new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None))
            {
                file.Write(bytes,0,bytes.Length);
                file.Flush(true);
            }
            if (File.Exists(historyPath)) File.Replace(temp,historyPath,historyPath + ".bak");
            else File.Move(temp,historyPath);
        }

        private static bool LoadHistory(ref Facility.RunHistorySaveData __result)
        {
            if (active == null) return true;
            try { __result = active.ReadHistory(); }
            catch (Exception error) when (HistoryError(error))
            {
                __result = new Facility.RunHistorySaveData();
                Debug.LogWarning("[History] Could not open co-op history. " + error.Message);
            }
            return false;
        }

        private static bool HistoryError(Exception error) =>
            HostExtraction.SaveError(error) || error is JsonException;

        private static bool SaveHistory(Facility.HistoricRun __0)
        {
            var owner = active;
            if (owner == null) return true;
            if (owner.client || owner.network.Sandbox || !owner.network.Returning || owner.recordedRun) return false;
            try
            {
                var history = owner.ReadHistory();
                history.Runs.Add(__0);
                owner.WriteHistory(history);
                owner.recordedRun = true;
                Debug.Log($"[History] Saved run biome={__0.depthBiome} stage={__0.depthLevel} died={__0.died} score={__0.score}");
            }
            catch (Exception error) when (HistoryError(error))
            {
                Debug.LogWarning("[History] Could not save co-op history. " + error.Message);
            }
            return false;
        }

        private static bool ClearHistory()
        {
            if (active == null) return true;
            if (active.client || active.network.CampaignSeed.HasValue) return false;
            try { active.WriteHistory(new Facility.RunHistorySaveData()); }
            catch (Exception error) when (HistoryError(error))
            {
                Debug.LogWarning("[History] Could not clear co-op history. " + error.Message);
            }
            return false;
        }

        internal void VerifyHistory(bool extracted)
        {
            var runs = Facility.LoadRunHistory().Runs;
            if (client ? runs.Count != 0 : runs.Count == 0 || runs.Last().died == extracted)
                throw new InvalidDataException("Unexpected campaign history after Hub return.");
            if (!client)
            {
                var run = runs.Last();
                if (runs.Count > 1)
                {
                    var previous = JsonConvert.DeserializeObject<Facility.HistoricRun[]>(File.ReadAllText(historyPath+".bak"));
                    if (previous == null || !runs.Take(runs.Count-1).SequenceEqual(previous))
                        throw new InvalidDataException("Earlier campaign history changed during Hub return.");
                }
                Debug.Log($"[History] Reopened run biome={run.depthBiome} stage={run.depthLevel} died={run.died} score={run.score}");
            }
        }
    }
}
