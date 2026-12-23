using System;
using System.Collections.Generic;
using Footlong;
using Footlong.VendOS.UI;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using Difficulty = Footlong.DifficultyManager.Difficulty;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Keep Settings untouched. Native save calls for unrelated options must
    // always serialize this player's own preferences.
    internal sealed partial class RoomDifficulty : IDisposable
    {
        private static RoomDifficulty guest;
        private readonly PoseSession session;
        private readonly Harmony hooks;
        private static readonly string[] Keys = { "playerDamage", "npcDamage", "powerupDuration" };
        private static readonly AccessTools.FieldRef<VendOSSlider,TMP_Text> Label =
            AccessTools.FieldRefAccess<VendOSSlider,TMP_Text>("Label");
        private static readonly AccessTools.FieldRef<VendOSSlider,Slider> Control =
            AccessTools.FieldRefAccess<VendOSSlider,Slider>("Slider");

        private sealed class Row
        {
            internal int Index;
            internal string Title;
            internal bool Enabled;
            internal float Original;
        }

        private readonly Dictionary<FixedVendOSSlider,Row> rows = new();
        private int scene;
        private byte? shown;

        internal RoomDifficulty(PoseSession session,bool trial)
        {
            this.session = session;
            testing = trial;
            if (session.HostEndpoint == null) return;
            hooks = new Harmony("lionmanofgod.coop.difficulty");
            try
            {
                hooks.Patch(AccessTools.Method(typeof(DifficultyManager),nameof(DifficultyManager.GetCurrentDifficulty)),
                    prefix:new HarmonyMethod(typeof(RoomDifficulty),nameof(ReadHost)));
                hooks.Patch(AccessTools.Method(typeof(FixedVendOSSlider),"HandleValueChange"),
                    prefix:new HarmonyMethod(typeof(RoomDifficulty),nameof(AllowChange)));
                hooks.Patch(AccessTools.Method(typeof(FixedVendOSSlider),nameof(FixedVendOSSlider.SetOptions)),
                    postfix:new HarmonyMethod(typeof(RoomDifficulty),nameof(Built)));
                guest = this;
                Scan();
            }
            catch { Dispose(); throw; }
        }

        private static byte Pack(Difficulty d) => (byte)((int)d.playerDamageReceived |
            ((int)d.enemyDamageReceived << 2) | ((int)d.powerupDuration << 4));

        private static Difficulty Decode(byte value) => new Difficulty {
            playerDamageReceived = (DifficultyManager.Damage)(value & 3),
            enemyDamageReceived = (DifficultyManager.Damage)((value >> 2) & 3),
            powerupDuration = (DifficultyManager.PowerupDuration)((value >> 4) & 3)
        };

        private static bool ReadHost(ref Difficulty __result)
        {
            if (guest == null) return true;
            __result = guest.session.Difficulty is byte b ? Decode(b) : Difficulty.Normal();
            return false;
        }

        private static void Built(FixedVendOSSlider __instance) => guest?.Lock(__instance);

        private static bool AllowChange(FixedVendOSSlider __instance)
        {
            if (guest == null) return true;
            guest.Lock(__instance);
            return !guest.rows.ContainsKey(__instance);
        }

        private void Scan()
        {
            scene = SceneManager.GetActiveScene().handle;
            var expired = new List<FixedVendOSSlider>();
            foreach (var slider in rows.Keys) if (!slider) expired.Add(slider);
            foreach (var slider in expired) rows.Remove(slider);
            foreach (var slider in Object.FindObjectsByType<FixedVendOSSlider>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                Lock(slider);
        }

        private void Lock(FixedVendOSSlider slider)
        {
            if (!slider || !Control(slider) || !Label(slider)) return;
            if (!rows.TryGetValue(slider,out var row))
            {
                var settings = Singleton<Settings>.I;
                if (!settings || settings.settings == null) return;
                string title = Label(slider).text;
                int i = Array.FindIndex(Keys,k => settings.settings.TryGetValue(k,out var s) && s.name == title);
                if (i < 0) return;
                rows.Add(slider,row = new Row { Index=i, Title=title, Enabled=Control(slider).interactable,
                    Original=Control(slider).value });
            }
            var ui = Control(slider);
            ui.interactable = false;
            Label(slider).text = row.Title + " (Host)";
            ui.SetValueWithoutNotify(((session.Difficulty ?? Pack(Difficulty.Normal())) >> (2*row.Index)) & 3);
        }

        internal void Tick(long now)
        {
            if (hooks != null)
            {
                if (scene != SceneManager.GetActiveScene().handle) Scan();
                if (shown != session.Difficulty)
                {
                    shown = session.Difficulty;
                    foreach (var slider in rows.Keys) Lock(slider);
                }
            }
            var settings = Singleton<Settings>.I;
            var manager = Singleton<DifficultyManager>.I;
            if (!settings || settings.settings == null || !manager ||
                !settings.settings.ContainsKey("playerDamage") || !settings.settings.ContainsKey("npcDamage") ||
                !settings.settings.ContainsKey("powerupDuration")) return;
            if (Singleton<Facility>.I && Facility.Run?.config == null) return;
            if (hooks == null)
            {
                if (testing) TrialHost(now);
                session.SetDifficulty(Pack(manager.GetCurrentDifficulty()));
                return;
            }
            if (testing) TrialGuest(manager);
        }

        public void Dispose()
        {
            if (guest == this) guest = null;
            hooks?.UnpatchSelf();
            foreach (var pair in rows)
            {
                var slider = pair.Key;
                if (!slider || !Control(slider) || !Label(slider)) continue;
                var row = pair.Value;
                Label(slider).text = row.Title;
                Control(slider).SetValueWithoutNotify(row.Original);
                Control(slider).interactable = row.Enabled;
            }
            rows.Clear();
            if (testing) EndTrial();
        }
    }
}
