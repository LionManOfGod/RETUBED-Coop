using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Difficulty = Footlong.DifficultyManager.Difficulty;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        internal enum ServerLevel { Easy, Normal, Hard }
        private static BepInEx.Configuration.ConfigEntry<ServerLevel> serverLevel;
        private static BepInEx.Configuration.ConfigEntry<bool> serverMods;
        private static bool ownLevel;
        // What the last server asked for and this game does not have.
        private List<PoseSession.ModEntry> lacking = new List<PoseSession.ModEntry>();

        private void BindHostMods()
        {
            CampaignLevel = Config.Bind("Levels","Campaign difficulty",CampaignDifficulty.Game,"Host difficulty for regular co-op campaigns. Game follows the current game setting.");
            serverLevel = Config.Bind("Server", "Difficulty", ServerLevel.Normal, "Damage in levels on a server. Easy: players take less, enemies more. Hard: the other way round.");
            serverMods = Config.Bind("Server", "Players need the same mods", true, "Only players who have the server's other mods, in the same versions, can stay. The mods inside this one do not count.");
            serverMods.SettingChanged += (sender, change) => TellMods();
            new Harmony("lionmanofgod.coop.serverlevel").Patch(AccessTools.Method(typeof(DifficultyManager), nameof(DifficultyManager.GetCurrentDifficulty)),
                prefix: new HarmonyMethod(typeof(PresencePlugin), nameof(ServerDifficulty)));
        }

        // The PC's own settings stay as they are. A mode with a fixed difficulty keeps it.
        private static bool ServerDifficulty(ref Difficulty __result)
        {
            if (!ownLevel && (!CampaignTravel.CampaignHost || CampaignLevel.Value == CampaignDifficulty.Game)) return true;
            if (Singleton<Facility>.I && Facility.Run?.config?.GetMode()?.extension is { } mode && mode != null && mode.OverrideDifficulty(Facility.Run, out _)) return true;
            var level = ownLevel ? serverLevel.Value : (ServerLevel)((int)CampaignLevel.Value - 1);
            __result = level == ServerLevel.Easy ? Difficulty.Easy() : level == ServerLevel.Hard ? Difficulty.Hard() : Difficulty.Normal();
            return false;
        }

        private void TellMods()
        {
            if (session != null && !guest) session.SetMods(HostMods.Own(), serving && serverMods.Value);
        }

        // Guest: true when the room is left because of missing mods.
        private bool LacksMods()
        {
            if (!guest || session == null || !session.Server || !session.ModsNeeded) return false;
            var missing = HostMods.Missing(session.HostMods);
            if (missing.Count == 0) return false;
            if (session.CampaignSeed.HasValue && !session.Playing) return false; // On the way into a level. Leaves once there.
            lacking = missing;
            fetchHidden = false;
            if (fetch?.Now == ModFetch.Step.Asking || fetch?.Now == ModFetch.Step.Failed) fetch = null; // Perhaps another server.
            Logger.LogInfo("[Mods] This server needs " + HostMods.Names(missing, 20));
            bool level = session.CampaignSeed.HasValue;
            if (level)
            {
                LeaveFromWrist();
                if (session != null) return false;
                leftOnPurpose = message = LackingText;
                return true;
            }
            session.DisconnectHub();
            StopSession();
            message = LackingText;
            return true;
        }

        private string LackingText => "This server needs " + HostMods.Names(lacking, 2) + ". The Co-op tab on your wrist can get them.";

        private ModFetch fetch;
        private bool fetchHidden;

        // The Co-op tab after a server turned this player away: what is missing, and a button that gets it.
        private bool OfferMods()
        {
            if (lacking.Count == 0 || fetchHidden) { roomPage.Offer = null; return false; }
            var offer = roomPage.Offer ??= new RoomPage.Mods();
            var step = fetch?.Now;
            offer.Lines = (fetch != null && fetch.Items.Count > 0 ? fetch.Items.Select(i => (i.Name + " " + i.Version, $"by {i.Author}, {Mathf.Max(.1f, i.Size / 1048576f):0.#} MB")) :
                lacking.Select(m => (m.Name + " " + m.Version, "needed by the server"))).ToList();
            roomPage.Note = step == null ? "The server needs these mods. Look for them in RETUBED's public mod list on GitHub?" :
                step == ModFetch.Step.Looking ? "Looking in the mod list..." :
                step == ModFetch.Step.Asking ? $"Download {(fetch.Items.Count == 1 ? "this mod" : $"these {fetch.Items.Count} mods")} from GitHub, {Mathf.Max(.1f, fetch.Bytes / 1048576f):0.#} MB, and install?" :
                step == ModFetch.Step.Getting ? "Downloading... You can go on playing." :
                step == ModFetch.Step.Done ? "Installed. Close RETUBED, start it again and join the server." : "Not installed: " + fetch.Why + ".";
            offer.Yes = step == null ? "Look" : step == ModFetch.Step.Asking ? "Download" : step == ModFetch.Step.Failed ? "Try again" : "";
            offer.No = step == ModFetch.Step.Getting ? "Stop" : step == ModFetch.Step.Done ? "Rooms" : "Not now";
            offer.Accept = () =>
            {
                if (fetch?.Now == ModFetch.Step.Asking) { fetch.Yes(); return; }
                if (fetch != null && fetch.Now != ModFetch.Step.Failed) return;
                ModFetch.Log = text => Logger.LogWarning(text);
                fetch = new ModFetch(lacking, BepInEx.Bootstrap.Chainloader.PluginInfos.Keys, BepInEx.Paths.PluginPath, System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "disabled"));
            };
            offer.Refuse = () =>
            {
                fetchHidden = true;
                if (fetch?.Now == ModFetch.Step.Done) return;
                fetch?.Stop();
                fetch = null;
            };
            return true;
        }
    }
}
