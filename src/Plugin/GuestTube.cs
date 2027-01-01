using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Footlong;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // A guest's extraction tube is the game's own. Shared items in it are previews
    // that the host credits. Everything else is the guest's and goes to their save.
    internal sealed class GuestTube : IDisposable
    {
        private static GuestTube active;
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.guesttube");
        // Loot is deposited on the scoreboard, after the level and this object are gone.
        private static readonly ConditionalWeakTable<CompoundObjectState, object> own = new ConditionalWeakTable<CompoundObjectState, object>();
        private readonly Queue<CompoundObjectState> sent = new Queue<CompoundObjectState>();

        internal GuestTube()
        {
            active = this;
            patch.Patch(AccessTools.Method(typeof(Facility), nameof(Facility.ExtractLoot)),
                prefix: new HarmonyMethod(typeof(GuestTube), nameof(Before)),
                postfix: new HarmonyMethod(typeof(GuestTube), nameof(After)));
        }

        private static void Before(List<Storable> __0, List<CompoundObjectState> ___extractedLoot, out (int Count, HashSet<int> Previews) __state)
        {
            __state = (___extractedLoot.Count, new HashSet<int>());
            if (__0 == null) return;
            foreach (var item in __0)
                if (item && !LevelRecycler.PreviewSeeds(item,__state.Previews) && (LevelRecycler.IsActivePreview(item.GetComponent<Interactable>()) || Handovers.Echo(item.GetComponent<Interactable>())) &&
                    item.TryGetComponent<SerializableObjectRoot>(out var root)) __state.Previews.Add(root.InstanceSeed);
        }

        private static void After(List<CompoundObjectState> ___extractedLoot, (int Count, HashSet<int> Previews) __state)
        {
            for (int i = __state.Count; active != null && i < ___extractedLoot.Count; i++)
            {
                var record = ___extractedLoot[i];
                // Serialization may list a mounted part before its root. A shared
                // preview belongs to the host's deposit even in that ordering.
                if (record.Objects.Count == 0 || record.Objects.Any(part => __state.Previews.Contains(part.InstanceSeed))) continue;
                own.Add(record, record);
                active.sent.Enqueue(record);
                Debug.Log($"[Tube] Kept {record.Objects[0].ItemDef.GetAsset()?.name} for this player's own save.");
            }
        }

        // The part of a finished level's loot that this player's save still has to receive.
        internal static List<CompoundObjectState> Own(IEnumerable<CompoundObjectState> records) =>
            records.Where(r => r != null && own.TryGetValue(r, out _)).ToList();

        // Work orders are counted by the host.
        internal bool Next(out CompoundObjectState record) => sent.TryDequeue(out record);

        // Scene cleanup removes shared previews before the game drains the remaining
        // containers in Facility.onExtract. Keep just the guest receipt hook until then.
        private bool exiting;
        internal static void Exit(Action leave, Action nativeExit)
        {
            var tube = active;
            if (tube != null) tube.exiting = true;
            try
            {
                leave();
                nativeExit();
            }
            finally
            {
                if (tube != null)
                {
                    tube.exiting = false;
                    tube.Dispose();
                }
            }
        }

        public void Dispose()
        {
            if (exiting) return;
            patch.UnpatchSelf();
            if (active == this) active = null;
        }
    }
}
