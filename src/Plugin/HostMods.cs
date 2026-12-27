using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using Mod = RetubedCoop.PoseSession.ModEntry;

namespace RetubedCoop
{
    // The other mods in this game: what a room says it plays with, and what a guest lacks.
    internal static class HostMods
    {
        // Parts of this mod. Everybody in the room has them, on or off.
        private static readonly HashSet<string> inside = new HashSet<string>
        {
            "local.retubed.dispenserammo", CampaignTravel.ShuffleId, "local.retubed.hitfeedback", "local.retubed.quietfacility", "local.retubed.sprintbob"
        };

        // For trials: a mod that is not really there.
        internal static Mod? Pretended;

        // From the launcher's list. They change only what their own player sees or does, so nobody else needs them.
        private static readonly HashSet<string> personal = new HashSet<string>
        {
            "retubed.tubekit", "retubed.mods.shouldertweaks", "retubed.mods.nointros", "retubed.mods.gimmeabreak", "gratta.wristmenus", "chipr.blueprint-indicators", "lionheartchip.doomtubed"
        };

        // The Bosses mod does nothing beside this one.
        internal static List<Mod> Own() => (Pretended is { } made ? new[] { made } : new Mod[0]).Concat(Chainloader.PluginInfos.Values
            .Where(m => m.Metadata.GUID != "lionmanofgod.coop" && m.Metadata.GUID != "lionmanofgod.bosses" && !Extras.Idle(m.Metadata.GUID))
            .Select(m => new Mod(m.Metadata.GUID, m.Metadata.Version.ToString(), m.Metadata.Name))).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();

        // Rooms only find each other when both have Facility Shuffle or neither has. The other parts are the host's own business.
        internal static List<Mod> Missing(IEnumerable<Mod> wanted) => wanted.Where(m => !inside.Contains(m.Id) && !personal.Contains(m.Id) && Pretended?.Id != m.Id &&
            (!Chainloader.PluginInfos.TryGetValue(m.Id, out var have) || have.Metadata.Version.ToString() != m.Version)).ToList();

        internal static string Names(IReadOnlyList<Mod> mods, int most) =>
            string.Join(", ", mods.Take(most).Select(m => m.Name + " " + m.Version)) + (mods.Count > most ? $" and {mods.Count - most} more" : "");
    }
}
