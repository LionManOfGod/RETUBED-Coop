using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.ProcGen;
using HarmonyLib;
using UnityEngine;
using Math = System.Math;

namespace RetubedCoop
{
    // What lies around in a raid. Every section has the list of its own facility, and its guns roll a bit better,
    // by the same rules as a normal level with Facility Shuffle.
    internal sealed class RaidLoot
    {
        // Chances of gear tiers 1 to 5, by the facility's usual level. The same as in Facility Shuffle's TierLoot.
        private static readonly int[][] Odds = { new[] { 40, 45, 15, 0, 0 }, new[] { 5, 45, 40, 10, 0 }, new[] { 0, 10, 50, 35, 5 }, new[] { 0, 0, 20, 55, 25 }, new[] { 0, 0, 0, 40, 60 } };
        // The guns that lie in each facility so far.
        private readonly List<ItemDef>[] placed = Enumerable.Range(0, 5).Select(_ => new List<ItemDef>()).ToArray();
        private static readonly AccessTools.FieldRef<LootPatternDef, int> numMags = AccessTools.FieldRefAccess<LootPatternDef, int>("_numMags");
        private static readonly AccessTools.FieldRef<LootPatternDef, float> fillMin = AccessTools.FieldRefAccess<LootPatternDef, float>("_magFillMin");
        private static readonly AccessTools.FieldRef<LootPatternDef, float> fillMax = AccessTools.FieldRefAccess<LootPatternDef, float>("_magFillMax");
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

        // Level is from 0 to 4.
        internal int Roll(int section, int level, System.Random random, bool hot)
        {
            int left = random.Next(100), tier = 0;
            var odds = Odds[Mathf.Clamp(level, 0, 4)];
            while (tier < 4 && (left -= odds[tier]) >= 0) tier++;
            if (hot) tier = Mathf.Min(tier + 1, 4);
            Rolled[Mathf.Clamp(section, 0, 2), tier]++;
            return tier + 1;
        }

        // False when the game rolls this one itself.
        internal bool Fill(LootPatternDef pattern, LootGenerationContext context, int section, int level)
        {
            if (!rolls.TryGetValue((pattern, context.OverrideItemsSource), out bool ammo)) return false;
            var here = placed[Mathf.Clamp(level, 0, 4)];
            if (ammo)
            {
                // Loose magazines and rounds are the game's own. One in three fits a gun of this facility instead.
                if (context.Random.Next(3) != 0 || here.Count == 0) return false;
                var one = here[context.Random.Next(here.Count)];
                return Supply(context, one.GetProperty<ItemFirearmDef>(), Rank(one), 1, .6, 1, 8);
            }
            // A table cannot always pay for what was rolled. Then the next lower tier has to do.
            for (int tier = Roll(section, level, context.Random, false); tier > 0; tier--)
                if (Generate(context, tier, Math.Max(1, numMags(pattern)), Math.Min(1, Math.Max(.2f, fillMin(pattern)) + .2f), Math.Min(1, Math.Max(.5f, fillMax(pattern)) + .2f)))
                {
                    here.Add(context.GeneratedLoot.First(l => l.ItemDef.TryGetProperty<ItemFirearmDef>(out _)).ItemDef);
                    break;
                }
            return true;
        }

        // A gun of this tier, with as many magazines and as full as asked.
        internal bool Generate(LootGenerationContext context, int tier, int most = 1, double least = .45, double full = .8)
        {
            int budget = Math.Min(context.MaterialBudgetTarget, context.MaterialBudgetRemaining);
            var item = LootUtils.SelectRandomWeighted(guns.Where(i => Rank(i) == tier && Cost(i) <= budget), context.Random);
            if (item == null) return false;
            context.AddLootItem(new LootItem(item));
            Supply(context, item.GetProperty<ItemFirearmDef>(), tier, most, least, full, 6);
            return true;
        }

        private bool Supply(LootGenerationContext context, ItemFirearmDef gun, int tier, int most, double least, double full, int loose)
        {
            int Left() => Math.Min(context.MaterialBudgetTarget, context.MaterialBudgetRemaining);
            ItemDef Pick(IEnumerable<ItemDef> items)
            {
                var list = items.Where(i => Cost(i) <= Left()).ToList();
                return LootUtils.SelectRandomWeighted(list.Where(i => Rank(i) == tier), context.Random) ?? LootUtils.SelectRandomWeighted(list.Where(i => Rank(i) < tier), context.Random);
            }
            // Something to shoot, never blanks.
            var fitting = rounds.Where(i => !i.RefId.RefId.EndsWith("_Blank", StringComparison.Ordinal) && gun.RoundTypes.Contains(i.GetProperty<ItemRoundDef>().ParentType)).ToList();
            var mag = Pick(mags.Where(i => gun.CompatibleContainers.Contains(i.GetProperty<ItemRoundContainerDef>().Type) &&
                fitting.Any(r => i.GetProperty<ItemRoundContainerDef>().CompatibleRoundTypes.Contains(r.GetProperty<ItemRoundDef>().ParentType))));
            var container = mag ? mag.GetProperty<ItemRoundContainerDef>() : null;
            if (container) fitting.RemoveAll(r => !container.CompatibleRoundTypes.Contains(r.GetProperty<ItemRoundDef>().ParentType));
            var round = Pick(fitting);
            bool any = false;
            for (int i = 0; container && i < most && Cost(mag) <= Left(); i++)
            {
                var one = new LootItem(mag);
                int count = round ? Math.Max(1, (int)(container.Capacity * (least + (full - least) * context.Random.NextDouble()))) : 0;
                if (round && Cost(round) > 0) count = Math.Min(count, (Left() - one.MaterialCost) / Cost(round));
                if (count > 0)
                {
                    one.FillRound = round.GetProperty<ItemRoundDef>();
                    one.FillRoundCount = count;
                    one.MaterialCost += count * Cost(round);
                }
                context.AddLootItem(one);
                any = true;
            }
            if (any || !round) return any;
            if (Cost(round) > 0) loose = Math.Min(loose, Left() / Cost(round));
            if (loose <= 0) return false;
            context.AddLootItem(new LootItem(box) { FillRound = round.GetProperty<ItemRoundDef>(), FillRoundCount = Math.Min(8, loose), MaterialCost = Math.Min(8, loose) * Cost(round) });
            return true;
        }

        internal static bool IsVest(ItemDef item) => item && item.TryGetProperty<ItemWearableDef>(out var worn) &&
            worn.slot == ItemWearableDef.Slot.Chest && worn.PlayerArmorSlots?.Length > 0;

        // About one vest in a raid, in the last section.
        private static readonly AccessTools.FieldRef<LootGenerationContext, List<LootItem>> generated =
            AccessTools.FieldRefAccess<LootGenerationContext, List<LootItem>>("_generatedLoot");
        internal void Sift(LootGenerationContext context, int section) => generated(context).RemoveAll(loot =>
        {
            // The game's own rolls can load frangible rounds. Here those come from the dispensers only.
            if (loot.FillRound && ((byte)loot.FillRound.Properties & Frangible) != 0)
            {
                var caliber = loot.FillRound.ParentType;
                var plain = rounds.Where(r => r.GetProperty<ItemRoundDef>().ParentType == caliber && !r.RefId.RefId.EndsWith("_Blank", StringComparison.Ordinal)).OrderBy(Rank).ThenBy(r => r.name, StringComparer.Ordinal).FirstOrDefault();
                if (!plain) return true;
                loot.FillRound = plain.GetProperty<ItemRoundDef>();
            }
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
