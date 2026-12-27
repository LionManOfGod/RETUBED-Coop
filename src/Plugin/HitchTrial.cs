using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using Unity.Profiling.LowLevel.Unsafe;

namespace RetubedCoop
{
    // Trials only: what the engine itself was busy with in a picture that took too long.
    internal static class HitchTrial
    {
        private static readonly List<(string Name, ProfilerRecorder Watch)> all = new List<(string, ProfilerRecorder)>();

        internal static void Start()
        {
            LagLog.Trial = true;
            var known = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(known);
            foreach (var one in known)
            {
                var about = ProfilerRecorderHandle.GetDescription(one);
                if (about.UnitType != ProfilerMarkerDataUnit.TimeNanoseconds || all.Count >= 600) continue;
                all.Add((about.Name, ProfilerRecorder.StartNew(about.Category, about.Name)));
            }
            UnityEngine.Debug.Log($"[Hitch] Watching {all.Count} of {known.Count} parts of the engine.");
        }

        internal static string Tell() => " " + string.Join(", ", all.Where(a => a.Watch.Valid).Select(a => (a.Name, Ms: a.Watch.LastValue / 1e6)).Where(a => a.Ms > 10)
            .OrderByDescending(a => a.Ms).Take(12).Select(a => $"{a.Name} {a.Ms:F0}"));
    }
}
