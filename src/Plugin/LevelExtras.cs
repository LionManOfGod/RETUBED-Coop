using BepInEx.Configuration;

namespace RetubedCoop
{
    // What this mod can add to the facility's levels. Off, they are as the game makes them.
    internal static class LevelExtras
    {
        internal static ConfigEntry<bool> Guns, Keepers, Doors;
        internal static int Own => (Guns?.Value == true ? 1 : 0) | (Keepers?.Value == true ? 2 : 0);
        internal static bool BetterGuns => (CampaignTravel.HostLevelExtras & 1) != 0;
        internal static bool AlwaysKeepers => (CampaignTravel.HostLevelExtras & 2) != 0;

        internal static void Bind(ConfigFile file)
        {
            Doors = file.Bind("Levels", "Doors can be shot down", false, "Doors break after enough bullets or a grenade, whoever fires. Not the ones that need a card or coins. In a room the host's setting counts. Raids have it either way.");
            Guns = file.Bind("Levels", "Better guns at the exits", false, "Every exit room has a gun, at least one tier better than usual, and better things beside it. In a room the host's setting counts.");
            Keepers = file.Bind("Levels", "Shopkeepers always there", false, "A locked-up shopkeeper that somebody still needs is in their own level every time, not by chance. In a room the host's setting counts. Raids have them either way.");
        }
    }
}
