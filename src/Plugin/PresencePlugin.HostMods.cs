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
            serverLevel = Config.Bind("Server", "Difficulty", ServerLevel.Normal, "Damage in levels on a server. Easy: players take less, enemies more. Hard: the other way round.");
            serverMods = Config.Bind("Server", "Players need the same mods", true, "Only players who have the server's other mods, in the same versions, can stay. The mods inside this one do not count.");
            serverMods.SettingChanged += (sender, change) => TellMods();
            new Harmony("lionmanofgod.coop.serverlevel").Patch(AccessTools.Method(typeof(DifficultyManager), nameof(DifficultyManager.GetCurrentDifficulty)),
                prefix: new HarmonyMethod(typeof(PresencePlugin), nameof(ServerDifficulty)));
        }

        // The PC's own settings stay as they are. A mode with a fixed difficulty keeps it.
        private static bool ServerDifficulty(ref Difficulty __result)
        {
            if (!ownLevel) return true;
            if (Singleton<Facility>.I && Facility.Run?.config?.GetMode()?.extension is { } mode && mode != null && mode.OverrideDifficulty(Facility.Run, out _)) return true;
            __result = serverLevel.Value == ServerLevel.Easy ? Difficulty.Easy() : serverLevel.Value == ServerLevel.Hard ? Difficulty.Hard() : Difficulty.Normal();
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

        private string LackingText => "This server needs " + HostMods.Names(lacking, 2) + ". Get them with the Mod browser in the RETUBED launcher.";
    }
}
