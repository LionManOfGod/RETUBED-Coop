using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.ProcGen;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // What lies around in a raid. Guns and ammunition get better with every section.
    // The tiers and the way a gun gets its magazine come from Facility Shuffle.
    internal sealed class RaidLoot
    {
        // Chances of gear tiers 1 to 5 in the first, second and third section.
        private static readonly int[][] Odds = { new[] { 55, 35, 9, 1, 0 }, new[] { 15, 30, 35, 17, 3 }, new[] { 0, 10, 30, 40, 20 } };
        private const string Root = "extref://footlong.base/";
        internal const byte Frangible = 0x80;

        private readonly Dictionary<(LootPatternDef, ILootItemSource), bool> rolls = new Dictionary<(LootPatternDef, ILootItemSource), bool>();
        private readonly HashSet<FacilityLootTableDef> known = new HashSet<FacilityLootTableDef>();
        private readonly List<ItemDef> guns = new List<ItemDef>(), mags = new List<ItemDef>(), rounds = new List<ItemDef>();
        private readonly ItemDef box = ExternalReference<ItemDef>.Create(Root + "Item/AmmoBox").GetAsset();
        internal readonly int[,] Rolled = new int[3, 5];
        internal int Vests, VestsTaken;

        private static int Rank(ItemDef item) => GearRanks.Tier(item.RefId.RefId);
        private static int Cost(ItemDef item) => item.GetProperty<ItemVendableDef>().TotalMaterials;

        internal RaidLoot()
        {
            var calibers = new HashSet<RoundTypeDef>();
            var wells = new HashSet<RoundContainerTypeDef>();
            foreach (var item in ItemDb.GetAllItems())
            {
                if (Rank(item) == 0 || !item.TryGetProperty<ItemLootDef>(out var loot) || loot.Incidence <= 0 || !item.TryGetProperty<ItemVendableDef>(out _) ||
                    !item.TryGetProperty<ItemSpawnerDef>(out var spawner) || spawner.IsHidden) continue;
                if (item.TryGetProperty<ItemFirearmDef>(out var gun))
                {
                    calibers.UnionWith(gun.RoundTypes);
                    wells.UnionWith(gun.CompatibleContainers);
                    guns.Add(item);
                }
                else if (item.TryGetProperty<ItemRoundContainerDef>(out _)) mags.Add(item);
                // Frangible rounds come from the dispensers only.
                else if (item.TryGetProperty<ItemRoundDef>(out var round) && ((byte)round.Properties & Frangible) == 0) rounds.Add(item);
            }
            rounds.RemoveAll(i => !calibers.Contains(i.GetProperty<ItemRoundDef>().ParentType));
            mags.RemoveAll(i => !wells.Contains(i.GetProperty<ItemRoundContainerDef>().Type));
        }

        internal void Add(FacilityLootTableDef table)
        {
            if (!known.Add(table)) return;
            foreach (var entry in table.Entries)
            {
                if (entry.Incidence <= 0 || !(entry.Loot is LootPatternDef pattern) || entry.ItemSource == null) continue;
                bool ammo = (entry.LootClass & LootClass.Ammunition) != 0;
                if (!ammo && (entry.LootClass & LootClass.Firearm) == 0 && !(entry.LootClass == LootClass.VendO &&
                    pattern.RefId.ObjectPath.StartsWith("LootPattern/LP_FirearmBase_", StringComparison.OrdinalIgnoreCase))) continue;
                rolls[(pattern, entry.ItemSource)] = ammo;
            }
        }

        internal int Roll(int section, System.Random random, bool hot)
        {
            int left = random.Next(100), tier = 0;
            var odds = Odds[Mathf.Clamp(section, 0, 2)];
            while (tier < 4 && (left -= odds[tier]) >= 0) tier++;
            if (hot) tier = Mathf.Min(tier + 1, 4);
            Rolled[Mathf.Clamp(section, 0, 2), tier]++;
            return tier + 1;
        }

        // False when this is not a gun or ammunition, which the game rolls itself.
        internal bool Fill(LootPatternDef pattern, LootGenerationContext context, int section)
        {
            if (!rolls.TryGetValue((pattern, context.OverrideItemsSource), out bool ammo)) return false;
            // A table cannot always pay for what was rolled. Then the next lower tier has to do.
            for (int tier = Roll(section, context.Random, false); tier > 0 && !Generate(context, ammo, tier); tier--) { }
            return true;
        }

        internal bool Generate(LootGenerationContext context, bool ammoOnly, int tier)
        {
            int budget = System.Math.Min(context.MaterialBudgetTarget, context.MaterialBudgetRemaining);
            ItemDef Pick(IEnumerable<ItemDef> items) => LootUtils.SelectRandomWeighted(items.Where(i => Cost(i) <= budget), context.Random);
            ItemDef Supply(IEnumerable<ItemDef> items) => Pick(items.Where(i => Rank(i) == tier)) ?? (ammoOnly ? null : Pick(items.Where(i => Rank(i) < tier)));

            ItemFirearmDef gun = null;
            if (!ammoOnly)
            {
                var item = Pick(guns.Where(i => Rank(i) == tier));
                if (item == null) return false;
                context.AddLootItem(new LootItem(item));
                budget -= Cost(item);
                gun = item.GetProperty<ItemFirearmDef>();
            }
            // Blanks lie around loose only. A gun comes with something to shoot.
            var fitting = rounds.Where(i => ammoOnly || !i.RefId.RefId.EndsWith("_Blank", StringComparison.Ordinal) &&
                gun.RoundTypes.Contains(i.GetProperty<ItemRoundDef>().ParentType));
            LootItem supply = null;
            int count = ammoOnly ? 8 : 5;
            if (!ammoOnly || context.Random.Next(2) == 0)
            {
                var mag = Supply(mags.Where(i => ammoOnly || gun.CompatibleContainers.Contains(i.GetProperty<ItemRoundContainerDef>().Type) &&
                    fitting.Any(r => i.GetProperty<ItemRoundContainerDef>().CompatibleRoundTypes.Contains(r.GetProperty<ItemRoundDef>().ParentType))));
                if (mag != null)
                {
                    supply = new LootItem(mag);
                    budget -= supply.MaterialCost;
                    var container = mag.GetProperty<ItemRoundContainerDef>();
                    fitting = fitting.Where(r => container.CompatibleRoundTypes.Contains(r.GetProperty<ItemRoundDef>().ParentType));
                    count = System.Math.Max(1, (int)(container.Capacity * ((ammoOnly ? .4 : .2) + context.Random.NextDouble() * .3)));
                }
            }
            var round = Supply(fitting);
            if (round != null)
            {
                int cost = Cost(round);
                if (cost > 0) count = System.Math.Min(count, budget / cost);
                if (count > 0)
                {
                    supply ??= new LootItem(box) { MaterialCost = 0 };
                    supply.FillRound = round.GetProperty<ItemRoundDef>();
                    supply.FillRoundCount = count;
                    supply.MaterialCost += count * cost;
                }
            }
            if (supply == null) return !ammoOnly;
            context.AddLootItem(supply);
            return true;
        }

        internal static bool IsVest(ItemDef item) => item && item.TryGetProperty<ItemWearableDef>(out var worn) &&
            worn.slot == ItemWearableDef.Slot.Chest && worn.PlayerArmorSlots?.Length > 0;

        // About one vest in a raid, in the last section.
        private static readonly AccessTools.FieldRef<LootGenerationContext, List<LootItem>> generated =
            AccessTools.FieldRefAccess<LootGenerationContext, List<LootItem>>("_generatedLoot");
        internal void Sift(LootGenerationContext context, int section) => generated(context).RemoveAll(loot =>
        {
            if (loot.ItemDef && loot.ItemDef.TryGetProperty<ItemRoundDef>(out var round) && ((byte)round.Properties & Frangible) != 0) return true;
            if (!IsVest(loot.ItemDef)) return false;
            if (section == 2 && Vests == 0) { Vests++; return false; }
            VestsTaken++;
            return true;
        });

        // The standard round of a caliber that a small derringer takes.
        private static readonly Dictionary<string, string> Derringers = new Dictionary<string, string> {
            { Root + "SharpsPepperbox", Root + "Round_22Short_LRN" }, { Root + "HS22Derringer", Root + "Round_22WMR_FMJ_40gr" },
            { Root + "S9RDerringer", Root + "Round_32ACP_FMJ_71gr" }, { Root + "Model95Derringer", Root + "Round_41Short_Lead" }
        };
        internal static bool IsDerringer(string id) => id != null && Derringers.ContainsKey(id);

        // What a dispenser gives for one caliber. Only small derringers get a standard round,
        // so anything else in the tray that takes the caliber turns it into a frangible one.
        internal static ItemRoundDef Dispense(RoundTypeDef caliber, IEnumerable<string> tray)
        {
            ItemRoundDef weak = null, standard = null;
            var wanted = tray.ToArray();
            bool small = wanted.Length > 0 && wanted.All(IsDerringer);
            foreach (var round in ItemDb.GetRoundTypeRounds(caliber))
            {
                if (!round || !round.Item) continue;
                if (((byte)round.Properties & Frangible) != 0) weak ??= round;
                else if (small && wanted.Any(id => Derringers[id] == round.Item.RefId.RefId)) standard = round;
            }
            return standard ? standard : weak;
        }
    }
}
