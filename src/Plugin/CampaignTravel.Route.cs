using System;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignTravel
    {
        internal const string ShuffleId = "local.retubed.facilityshuffle";
        internal static System.Reflection.Assembly ShuffleAssembly =>
            BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(ShuffleId,out var info) && info.Instance
                ? info.Instance.GetType().Assembly : null;

        // Ask the installed mod for its exact permutation. Only level references
        // move. Weather, seed, completed scores and exit pointers stay in place.
        private static int[] ShuffleOrder(FacilityRun run)
        {
            var assembly = ShuffleAssembly;
            if (assembly == null || run.bakedCampaign.Length != 1 || run.bakedCampaign[0].levels.Length != 6)
                return null;
            var method = assembly.GetType("Route")?.GetMethod("Order",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic,
                null,new[] { typeof(int) },null);
            var order = method?.Invoke(null,new object[] { run.seed }) as int[];
            if (order == null || !order.OrderBy(i => i).SequenceEqual(Enumerable.Range(0,6)) || order[5] != 5)
                throw new InvalidOperationException("Unsupported Facility Shuffle route. Use the same compatible build on both PCs.");
            return order;
        }

        // Every PC builds the level itself, so guests use the host's size. The
        // host reads it for the exact level being entered, since exits can skip.
        private int HostLevelSize()
        {
            var method = ShuffleAssembly?.GetType("StageSize")?.GetMethod("Local",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            if (method == null) return 0;
            var pointer = FindExit(network.TravelExit)?.Level?.pointer ?? Facility.Run.currentStage;
            return (int)method.Invoke(null,new object[] { Facility.Run,pointer });
        }

        private static System.Reflection.FieldInfo SharedSize => ShuffleAssembly?.GetType("StageSize")?
            .GetField("Shared",System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);

        // Zero lets Facility Shuffle use the local setting outside a co-op run.
        // A checkpoint from before sizes were shared used the game's own size.
        private static int SharedLevelSize()
        {
            var session = active?.network;
            if (session == null || !session.CampaignSeed.HasValue) return 0;
            return session.LevelSize == 0 ? 100 : session.LevelSize;
        }

        private FacilityBiome.Stage[] routeStages;
        private FacilityLevel[] routeLevels;
        private int routeCursor;

        private static FacilityBiome.Stage[] Stages(FacilityCampaign campaign) =>
            campaign.biomes.SelectMany(b => b.GetAsset().stages).ToArray();

        internal static uint RouteOptions(FacilityRun run)
        {
            var catalog = Campaigns();
            var campaign = run.config.GetCampaign();
            var stages = Stages(campaign);
            var levels = run.bakedCampaign.SelectMany(b => b.levels).ToArray();
            if (levels.Length != stages.Length) throw new InvalidOperationException("Incomplete host campaign.");
            var order = ShuffleOrder(run);
            if (order != null)
            {
                var native = new FacilityRun.Level[levels.Length];
                for (int i=0;i<order.Length;i++) native[order[i]] = levels[i];
                levels = native;
            }
            var choices = stages.Select(s => s.GetLevels().ToArray()).ToArray();
            var selected = choices.Select((row,i) => Array.FindIndex(row,x => x.RefId == levels[i].level.RefId)).ToArray();
            return CampaignRoute.Pack(Array.IndexOf(catalog,campaign),catalog.Length,run.config.randomizeWeather,
                choices.Select(row => row.Length).ToArray(),selected,order != null);
        }

        // The game filters variations using local play counts, experience and
        // unlocks. Substitute the host's picks only during native run creation,
        // before the game rolls each level's weather and creates its exits.
        private static void BeforeRun(FacilityRun.Config __0)
        {
            var c = active;
            if (c == null || !__0.isMultiLevelRun) return;
            uint? route = c.client ? c.network.CampaignOptions : c.Transit?.SavedRoute;
            if (route.HasValue) c.ApplyRoute(__0,route.Value);
        }

        internal static FacilityRun PreviewCheckpoint(FacilityRun.Config config,uint? saved)
        {
            var c = active ?? throw new InvalidOperationException("No active campaign.");
            if (c.client && saved.HasValue && saved.Value != c.network.CampaignOptions)
                throw new InvalidOperationException("Guest checkpoint route differs from host.");
            uint? route = c.client ? c.network.CampaignOptions : saved;
            if (!route.HasValue) return new FacilityRun(config);
            try
            {
                c.ApplyRoute(config,route.Value);
                var run = new FacilityRun(config);
                // The preview constructor bypasses Facility.StartRun and its
                // postfix. Replay the reference swap only on this private run.
                var order = ShuffleOrder(run);
                if (order != null)
                {
                    var slots = run.bakedCampaign[0].levels;
                    var maps = slots.Select(slot => slot.level).ToArray();
                    for (int i=0;i<order.Length;i++) slots[i].level = maps[order[i]];
                }
                if (RouteOptions(run) != route.Value) throw new InvalidOperationException("Checkpoint route changed.");
                return run;
            }
            finally { EndRunSelection(); }
        }

        private void ApplyRoute(FacilityRun.Config config,uint route)
        {
            var catalog = Campaigns();
            var campaign = config.GetCampaign();
            if (catalog[CampaignRoute.Index(route,catalog.Length)] != campaign)
                throw new InvalidOperationException("Campaign changed since departure.");
            var stages = Stages(campaign);
            if (((route & CampaignRoute.Shuffled) != 0) !=
                (ShuffleAssembly != null && campaign.biomes.Length == 1 && stages.Length == 6))
                throw new InvalidOperationException("Use the original Facility Shuffle setting for this campaign.");
            var choices = stages.Select(s => s.GetLevels().ToArray()).ToArray();
            var indices = CampaignRoute.Unpack(route,catalog.Length,choices.Select(row => row.Length).ToArray());
            var levels = choices.Select((row,i) => row[indices[i]].GetAsset()).ToArray();
            if (levels.Any(level => !level)) throw new InvalidOperationException("Missing campaign level.");
            routeCursor = 0;
            routeLevels = levels;
            routeStages = stages;
            Debug.Log("[Campaign] Applying host route " + route);
        }

        private static bool SelectVariant(FacilityBiome.Stage __instance,ref FacilityLevel __result)
        {
            var c = active;
            if (c?.routeStages == null) return true;
            int i = c.routeCursor++;
            if (i >= c.routeStages.Length || !ReferenceEquals(c.routeStages[i],__instance))
                throw new InvalidOperationException("Unexpected campaign stage order.");
            __result = c.routeLevels[i];
            return false;
        }

        private static void EndRunSelection()
        {
            if (active == null) return;
            active.routeLevels = null;
            active.routeStages = null;
        }
    }
}
