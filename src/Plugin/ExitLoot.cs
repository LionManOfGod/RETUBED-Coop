using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.PCG;
using Footlong.ProcGen;
using HarmonyLib;
using UnityEngine;
using Math = System.Math;

namespace RetubedCoop
{
    // Every exit room has a gun, and its guns are one or two tiers better than what was rolled there. The rest comes from the next level's list.
    // Everybody in a room builds the level from the same seed, so everybody gets the same one.
    internal static class ExitLoot
    {
        // A bit the game does not use. It tells the exit room from the others that ask for loot.
        // Not 1 << 30: that is VendO, and taking it away gave the machines blueprints of anything, mustard included.
        private const LootClass Mark = (LootClass)(1 << 29);
        private const int Best = 5;
        private static readonly AccessTools.FieldRef<LootGenerationContext, List<LootItem>> made = AccessTools.FieldRefAccess<LootGenerationContext, List<LootItem>>("_generatedLoot");
        private static readonly AccessTools.FieldRef<LootPoint, LootPoint> holder = AccessTools.FieldRefAccess<LootPoint, LootPoint>("_parent");
        private static Harmony patch;
        private static RaidLoot gear;
        private static bool waiting;
        // From 0 to 4, by the level's own list.
        private static int level;
        // Exit rooms of this level that have a shelf for a gun and none on it yet.
        private static readonly HashSet<RoomInstance> owed = new HashSet<RoomInstance>();
        internal static int Exits, Guns;

        internal static void Start()
        {
            if (patch != null) return;
            patch = new Harmony("lionmanofgod.coop.exitloot");
            try
            {
                patch.Patch(AccessTools.Method(typeof(LevelLayoutUtils.GenericLootSpawner), "Spawn"), prefix: new HarmonyMethod(typeof(ExitLoot), nameof(MarkExits)));
                patch.Patch(AccessTools.Method(typeof(FacilityLootTableDef), nameof(FacilityLootTableDef.GetLootEntry)),
                    prefix: new HarmonyMethod(typeof(ExitLoot), nameof(Unmark)), postfix: new HarmonyMethod(typeof(ExitLoot), nameof(Wait)));
                patch.Patch(AccessTools.Method(typeof(LootPoint), nameof(LootPoint.TryAddLootItem)), postfix: new HarmonyMethod(typeof(ExitLoot), nameof(Placed)));
                patch.Patch(AccessTools.Method(typeof(LootPatternDef), nameof(LootPatternDef.GenerateLoot)), postfix: new HarmonyMethod(typeof(ExitLoot), nameof(Rolled)) { priority = Priority.Last });
            }
            // The exits keep the game's own guns.
            catch (Exception error) { Debug.LogWarning("[Exit] " + error.Message); patch.UnpatchSelf(); }
        }

        private static void MarkExits(GeneratedLevel level)
        {
            // The exits of a raid always have one.
            bool own = !RaidMode.Active && !LevelExtras.BetterGuns;
            owed.Clear();
            Exits = Guns = 0;
            foreach (var room in level.layout.rooms)
            {
                var profile = room.profile;
                if (!profile || !room.instance || !room.instance.GetComponentInChildren<FacilityExtractRoom>(true)) continue;
                if (own) { profile.lootClass &= ~Mark; continue; }
                profile.lootClass |= Mark;
                if (room.instance.GetComponentsInChildren<LootPoint>().Any(p => p.Type == LootPointType.Loot && (p.lootClass == LootClass.Any || (p.lootClass & (LootClass.Weapon | LootClass.Firearm)) != 0)) &&
                    owed.Add(room.instance)) Exits++;
            }
        }

        private static void Unmark(ref LootClass __0, ref bool __state)
        {
            __state = (__0 & Mark) != 0;
            __0 &= ~Mark;
            // The first thing on the shelves is a gun. If it does not fit, the next one is another.
            if (__state && owed.Count > 0) __0 = LootClass.Firearm;
        }

        private static void Placed(LootPoint __instance, LootItem __0, bool __result)
        {
            if (!__result || owed.Count == 0 || !__0.ItemDef.TryGetProperty<ItemFirearmDef>(out _)) return;
            // A gun case is not part of the room. It only knows the shelf it stands on.
            var shelf = __instance;
            while (holder(shelf)) shelf = holder(shelf);
            var room = shelf.GetComponentInParent<RoomInstance>();
            if (!room || !owed.Remove(room)) return;
            Guns++;
            if (HitGuess.Told) Debug.Log($"[Exit] {__0.ItemDef.name} lies in {room.name}, {Guns} of {Exits} exits have a gun.");
        }

        // The game fills what it chose right after this.
        private static void Wait(FacilityLootTableDef __instance, System.Random __1, bool __state, ref FacilityLootTableDef.LootTableEntry __result)
        {
            if (__state) level = Array.IndexOf(levels, __instance.name);
            waiting = __state && __result != null && (__result.LootClass & LootClass.Firearm) != 0;
            // Guns and what they shoot have their own way to get better.
            if (!__state || waiting || __result == null || (__result.LootClass & LootClass.Ammunition) != 0 || Better(__instance) is not { } table) return;
            if (table.GetLootEntry(__result.LootClass, __1) is { Loot: not null } other) __result = other;
        }

        private static readonly string[] levels = { "FLT_Level1", "FLT_Level2", "FLT_Level3_v2", "FLT_Level4_v2", "FLT_Level5_v2" };
        private static FacilityLootTableDef Better(FacilityLootTableDef table)
        {
            int at = Array.IndexOf(levels, table.name);
            return at >= 0 && at + 1 < levels.Length && ExternalReference<FacilityLootTableDef>.TryCreate("extref://footlong.base/FacilityLootTable/" + levels[at + 1], out var next) &&
                next.TryGetAsset(out var found) ? found : null;
        }

        private static void Rolled(LootPatternDef __instance, LootGenerationContext __0)
        {
            if (!waiting) return;
            waiting = false;
            try
            {
                if (owed.Count > 0) Afford(__instance, __0);
                Raise(__0);
            }
            catch (Exception error) { Debug.LogWarning("[Exit] " + error.Message); }
        }

        // The room's money did not reach for a gun. The one it owes comes anyway, for what the room has.
        internal static void Afford(LootPatternDef pattern, LootGenerationContext context)
        {
            var loot = made(context);
            if (loot.Any(l => l.ItemDef.TryGetProperty<ItemFirearmDef>(out _))) return;
            var rich = new LootGenerationContext(context.Random.Next()) { MaterialBudgetTotal = 1000000, MaterialBudgetTarget = Math.Max(4000, context.MaterialBudgetTarget), OverrideItemsSource = context.OverrideItemsSource };
            pattern.GenerateLoot(rich);
            if (rich.GeneratedLoot.Count == 0) return;
            loot.Clear();
            loot.AddRange(rich.GeneratedLoot);
            foreach (var item in loot) item.MaterialCost = 0;
            loot[0].MaterialCost = Math.Max(0, Math.Min(context.MaterialBudgetTotal, context.MaterialBudgetTarget));
        }

        // Swaps the gun and its ammunition. The room pays what the first gun cost, so the rest of it stays as full.
        internal static bool Raise(LootGenerationContext context)
        {
            var loot = made(context);
            var gun = loot.FirstOrDefault(l => l.ItemDef.TryGetProperty<ItemFirearmDef>(out _))?.ItemDef;
            int tier = gun ? GearRanks.Tier(gun.RefId.RefId) : 0;
            // Guns without a tier are rare ones already.
            if (tier == 0 || tier >= Best) return false;
            gear ??= new RaidLoot();
            var better = new LootGenerationContext(context.Random.Next()) { MaterialBudgetTotal = 1000000, MaterialBudgetTarget = 1000000 };
            // One time in three it is two tiers, but not on the first two levels.
            int up = Math.Min(Best, tier + (better.Random.Next(3) == 0 && level > 1 ? 2 : 1));
            if (!gear.Generate(better, up, 1, .6, .9)) return false;
            var found = better.GeneratedLoot.ToList();
            int cost = loot.Sum(l => l.MaterialCost);
            foreach (var item in found) item.MaterialCost = 0;
            found[0].MaterialCost = cost;
            loot.Clear();
            loot.AddRange(found);
            if (HitGuess.Told) Debug.Log($"[Exit] {gun.name} of tier {tier} became {found[0].ItemDef.name} of tier {up}, with {string.Join(", ", found.Skip(1).Select(l => l.ItemDef.name + " " + l.FillRound?.Item.name + " " + l.FillRoundCount))}.");
            return true;
        }
    }
}
