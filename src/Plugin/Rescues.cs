using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;

namespace RetubedCoop
{
    // The locked-up shopkeepers. With the setting on they are in their own levels every
    // time, also without a room. The game rolls a chance as low as one in a hundred.
    internal static class Rescues
    {
        private static readonly AccessTools.FieldRef<LevelLayoutModifierTrappedNPC, float> chance =
            AccessTools.FieldRefAccess<LevelLayoutModifierTrappedNPC, float>("probability");
        private static FacilityFlagDef[] flags;
        internal static FacilityFlagDef[] Flags => flags ??= ContentLoadManager.GetAssetsOfType<FacilityFlagDef>()
            .Where(f => f && CampaignTravel.RoomBit(f.RefId.RefId) != 0).ToArray();

        internal static void Open() => new Harmony("lionmanofgod.coop.rescues").Patch(
            AccessTools.Method(typeof(LevelLayoutModifierTrappedNPC), nameof(LevelLayoutModifierTrappedNPC.ModifyLayout)),
            prefix: new HarmonyMethod(typeof(Rescues), nameof(Always)));

        // The game still rolls, so everything after it stays as the seed says.
        private static void Always(LevelLayoutModifierTrappedNPC __instance)
        {
            // The level's own settings stay loaded, so the game's chance has to come back.
            if (!usual.TryGetValue(__instance, out float own)) usual[__instance] = own = chance(__instance);
            chance(__instance) = RaidMode.Active || LevelExtras.AlwaysKeepers ? 1 : own;
        }
        private static readonly System.Collections.Generic.Dictionary<LevelLayoutModifierTrappedNPC, float> usual = new System.Collections.Generic.Dictionary<LevelLayoutModifierTrappedNPC, float>();

        // A guest was there. It counts in their own save too.
        internal static void Keep(FacilityFlagDef flag)
        {
            if (!OwnSaves.Active || FlagManager.GetFlagValue(flag) != 1) return;
            FlagManager.SetFlagValue(flag, 2);
            UnityEngine.Debug.Log("[Rescue] Kept in the own save: " + flag.name);
        }
    }
}
