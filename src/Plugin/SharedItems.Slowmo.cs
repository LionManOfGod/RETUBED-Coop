using System.Collections;
using System.Reflection;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        private const string MirrorKey = "retubed.coop.slowmo";
        private static readonly FieldInfo merged = AccessTools.Field(typeof(TimeManager),"mergedSlowdowns");
        private static readonly FieldInfo activeSlows = AccessTools.Field(typeof(TimeManager),"slowdowns");
        private static readonly FieldInfo mergeKey = AccessTools.Field(merged.FieldType.GetGenericArguments()[0],"id");
        private static readonly PropertyInfo average = AccessTools.Property(merged.FieldType.GetGenericArguments()[0],"AverageTimescale");
        private static readonly FieldInfo slowKey = AccessTools.Field(activeSlows.FieldType.GetGenericArguments()[0],"mergeID");
        private long nextSlow;
        private float lastScale = 1;

        private void SyncSlowdown(long now)
        {
            if (!session.Playing || session.Sandbox || now < nextSlow) return;
            var manager = Singleton<TimeManager>.I;
            if (!manager) return;
            // Read only the native capsule group. Pause, scripted scenes and
            // interaction slowdowns on the host must stay local.
            float scale = Mathf.Clamp(HostTimescale("powerup"),.1f,1);
            if (scale < 1 || lastScale < 1) session.PublishSlowdown(scale);
            nextSlow = now + (scale == lastScale ? 100 : 35);
            lastScale = scale;
        }

        internal static float HostTimescale(string key)
        {
            var manager = Singleton<TimeManager>.I;
            if (!manager) return 1;
            foreach (var group in (IList)merged.GetValue(manager))
                if ((int)mergeKey.GetValue(group) == key.GetHashCode()) return (float)average.GetValue(group);
            return 1;
        }

        private void MirrorSlowdown(float scale) => Mirror(Mathf.Min(scale,1),MirrorKey,true);

        internal static void Mirror(float scale, string key, bool walking)
        {
            var manager = Singleton<TimeManager>.I;
            if (!manager) return;
            // Replace only our own sample. If updates stop, ease back to
            // ordinary play without clearing any unrelated native effects.
            var list = (IList)activeSlows.GetValue(manager);
            for (int i = list.Count - 1; i >= 0; i--)
                if ((int)slowKey.GetValue(list[i]) == key.GetHashCode()) list.RemoveAt(i);
            if (scale != 1) manager.StartSlowdown(scale,.5f,0,.1f,walking,key);
        }
    }
}
