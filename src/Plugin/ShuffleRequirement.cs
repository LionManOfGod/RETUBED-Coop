using System;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using Footlong;
using HarmonyLib;

namespace RetubedCoop
{
    internal static class ShuffleRequirement
    {
        private const string SupportedVersion = "1.12.0";

        internal static void Verify()
        {
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_REQUIRE_SHUFFLE") != "1") return;

            if (!Chainloader.PluginInfos.TryGetValue(CampaignTravel.ShuffleId, out var info) || !info.Instance)
                throw new InvalidOperationException($"Facility Shuffle {SupportedVersion} was requested but did not load.");
            if (info.Metadata.Version?.ToString() != SupportedVersion)
                throw new InvalidOperationException($"Facility Shuffle {info.Metadata.Version} is unsupported. Install {SupportedVersion} on both PCs.");

            var assembly = info.Instance.GetType().Assembly;
            var order = assembly.GetType("Route")?.GetMethod("Order", BindingFlags.Static | BindingFlags.NonPublic,
                null, new[] { typeof(int) }, null);
            if (order == null || order.ContainsGenericParameters || order.ReturnType != typeof(int[]) ||
                order.GetParameters()[0].ParameterType != typeof(int))
                throw new InvalidOperationException("Facility Shuffle is missing the required Route.Order(int) method.");

            // A plugin instance can survive an exception during Harmony setup.
            var start = AccessTools.Method(typeof(Facility), nameof(Facility.StartRun));
            if (Harmony.GetPatchInfo(start)?.Postfixes.Any(p => p.owner == CampaignTravel.ShuffleId &&
                p.PatchMethod.DeclaringType?.Assembly == assembly) != true)
                throw new InvalidOperationException("Facility Shuffle failed to install its campaign route hook.");
        }
    }
}
