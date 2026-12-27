using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.PCG;
using Footlong.ProcGen;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Trials only: writes down who and what a level has, for the balance.
    internal static class CensusTrial
    {
        private static readonly string how = System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_CENSUS");
        internal static bool On => !string.IsNullOrEmpty(how);
        // The game as it is, for comparison.
        internal static bool Vanilla => how == "vanilla";
        private static Facility counted;
        private static float at;
        internal static void Tick(RaidMode raid)
        {
            var level = Present.First<Facility>();
            if (!level || level.State != Facility.GameState.Playing) return;
            if (level != counted) { counted = level; at = Time.unscaledTime + (raid?.TrialMap == null ? 4 : 14); }
            if (at == 0 || Time.unscaledTime < at) return;
            at = 0;
            string name = Facility.Run.GetCurrentLevel().GetLevel().displayName;
            var map = raid?.TrialMap;
            string Where(Vector3 spot) => map == null ? name : map.At(LevelLayoutUtils.WorldPosToGridCoord(spot, map.CellSize)) is { } part ? $"raid {part.Tier} {part.Name}" : "raid -";
            bool Ours(Sosig s) => s.profile.name == "Co-op Timmy";
            var table = Facility.Run.GetCurrentLevel().GetLevel().lootTable.GetAsset();
            var own = Facility.Run.GetCurrentLevel().GetLevel();
            Debug.Log($"[Census] level {name} rooms={level.levelGen.level.layout.rooms.Count} budget={table.TotalBudget} base={table.BaseBudgetValue} density={table.LootDensity} alert={own.firstAlertResponderCount}-{own.maxAlertResponderCount} again={own.repopulate} after {own.repopulateStartTime} every {own.repopulateStartPeriod}");
            foreach (var place in Object.FindObjectsByType<Sosig>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(s => s && s.profile && !Ours(s)).GroupBy(s => Where(s.transform.position)).OrderBy(g => g.Key))
                Debug.Log($"[Census] enemies {place.Key}: {place.Count()} = " + string.Join(", ", place.GroupBy(s => $"{s.team} {s.profile.name} kill={s.profile.killPoints} aim={(s.stats ? s.stats.Coordination : 0)} gun={string.Join("+", s.GetComponentsInChildren<SosigHoldable>(true).Select(h => h.name.Replace("(Clone)", "")).Distinct())}").OrderByDescending(g => g.Count()).Select(g => $"{g.Count()}x {g.Key}")));
            foreach (var place in Object.FindObjectsByType<Weenie>(FindObjectsInactive.Include, FindObjectsSortMode.None).GroupBy(w => Where(w.transform.position)).OrderBy(g => g.Key))
                Debug.Log($"[Census] drones {place.Key}: {place.Count()} = " + string.Join(", ", place.GroupBy(w => w.name).Select(g => $"{g.Count()}x {g.Key}")));
            foreach (var squad in raid?.Bots ?? RunSquads.Bots) Debug.Log($"[Census] squad {squad.Squad} {squad.Members.Count} in {Where(squad.Start)}");
            // What the tiers do not know never lies in a raid or in tiered loot.
            string Kind(ItemDef i) => i.TryGetProperty<ItemFirearmDef>(out _) ? "gun" : i.TryGetProperty<ItemRoundContainerDef>(out _) ? "mag" : i.TryGetProperty<ItemRoundDef>(out _) ? "round" : null;
            foreach (var kind in ItemDb.GetAllItems().Where(i => i && Kind(i) != null && GearRanks.Tier(i.RefId.RefId) == 0).GroupBy(Kind))
                Debug.Log($"[Census] no tier, {kind.Key} {kind.Count()}: " + string.Join(", ", kind.OrderBy(i => i.name).Select(i => $"{i.name}|{(i.TryGetProperty<ItemLootDef>(out var l) ? l.Incidence : -1)}|{(i.TryGetProperty<ItemVendableDef>(out var v) ? v.TotalMaterials : -1)}|{(i.TryGetProperty<ItemSpawnerDef>(out var sp) ? (sp.IsHidden ? "hidden" : "shown") : "nospawner")}")));
            var layout = AccessTools.Field(typeof(LootPoint), "_currentLayout");
            var what = AccessTools.Property(AccessTools.Inner(typeof(LootPoint), "LayoutItem"), "ItemDef");
            var found = Object.FindObjectsByType<LootPoint>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .SelectMany(p => ((IEnumerable)layout.GetValue(p)).Cast<object>().Select(i => (Item: (ItemDef)what.GetValue(i, null), At: Where(p.transform.position)))).Where(i => i.Item).ToList();
            foreach (var place in found.GroupBy(i => i.At).OrderBy(g => g.Key))
            {
                var wells = place.Where(i => i.Item.TryGetProperty<ItemFirearmDef>(out _)).SelectMany(i => i.Item.GetProperty<ItemFirearmDef>().CompatibleContainers).ToHashSet();
                var loaders = place.Where(i => i.Item.TryGetProperty<ItemRoundContainerDef>(out _)).ToList();
                Debug.Log($"[Census] magazines {place.Key}: {loaders.Count}, {loaders.Count(i => wells.Contains(i.Item.GetProperty<ItemRoundContainerDef>().Type))} fit a gun there, {place.Count(i => i.Item.name == "AmmoBox")} boxes: {string.Join(", ", loaders.Select(i => i.Item.name))}");
                string Tiers<T>() where T : ItemDefProperty => string.Join("/", Enumerable.Range(0, 6).Select(t => place.Count(i => i.Item.TryGetProperty<T>(out _) && GearRanks.Tier(i.Item.RefId.RefId) == t)));
                Debug.Log($"[Census] loot {place.Key}: {place.Count()} things worth {place.Sum(i => i.Item.TryGetProperty<ItemVendableDef>(out var v) ? v.TotalMaterials : 0)}, by tier 0-5: guns {Tiers<ItemFirearmDef>()} mags {Tiers<ItemRoundContainerDef>()} rounds {Tiers<ItemRoundDef>()}; guns: {string.Join(", ", place.Where(i => i.Item.TryGetProperty<ItemFirearmDef>(out _)).Select(i => i.Item.name))}");
            }
        }
    }
}
