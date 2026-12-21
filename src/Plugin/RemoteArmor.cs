using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using UnityEngine;
using Slot = Footlong.Content.ItemWearableDef.Slot;
using Region = Footlong.Content.ItemWearableDef.PlayerSubHitbox;

namespace RetubedCoop
{
    // Mirror Player.UpdateWearableArmor on the host without modifying the
    // native player's equipment or trusting damage values sent by guests.
    internal sealed class RemoteArmor
    {
        private readonly uint[] worn = new uint[Appearance.Slots];
        private readonly Dictionary<Region, PlayerArmorDef> protection = new();
        internal float Height { get; private set; } = 1.65f;
        internal int Count => protection.Count;
        internal bool Reduced;
        internal bool MatchesPlayer(Player player)
        {
            player.UpdateWearableArmor();
            var native = (Dictionary<Region,PlayerArmorDef>)HarmonyLib.AccessTools.Field(
                typeof(Player), "_subhitboxArmor").GetValue(player);
            if (native.Count != Count) return false;
            foreach (var pair in native)
                if (!protection.TryGetValue(pair.Key,out var armor) || armor != pair.Value) return false;
            return true;
        }

        internal void Update(CombatItems items, Appearance look)
        {
            Height = Mathf.Clamp(look.Height, .4f, 2.5f);
            bool changed = false;
            for (int i = 0; i < worn.Length; i++)
                if (worn[i] != look.Worn[i]) { changed = true; break; }
            if (!changed) return;
            protection.Clear();
            for (int i = 0; i < worn.Length; i++)
            {
                worn[i] = look.Worn[i];
                var slot = i < 6 ? (Slot)i : i == 6 ? Slot.Outfit : Slot.Gloves;
                if (worn[i] == 0 || !items.TryGetValue(worn[i], out var item) ||
                    !item.TryGetProperty<ItemWearableDef>(out var def) || def.slot != slot ||
                    def.PlayerArmorSlots == null) continue;
                foreach (var part in def.PlayerArmorSlots)
                    if (part.Hitbox != Region.None && part.ArmorDef.TryGetAsset(out var armor) && armor &&
                        (!protection.TryGetValue(part.Hitbox, out var prior) || armor.WornPriority > prior.WornPriority))
                        protection[part.Hitbox] = armor;
            }
        }

        internal PlayerArmorDef At(PlayerHitbox.SubHitbox[] regions, Vector3 localPoint)
        {
            if (regions == null || protection.Count == 0) return null;
            int priority = -1;
            var region = Region.None;
            foreach (var sub in regions)
            {
                int score = sub.CheckComparison(localPoint);
                if (score <= priority) continue;
                region = sub.Slot;
                priority = score;
            }
            return protection.TryGetValue(region, out var armor) ? armor : null;
        }
    }
}
