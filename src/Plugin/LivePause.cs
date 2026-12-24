using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // The other players' game goes on, so nothing here may stop either. In a room the
    // pause menu opens over a running game, and losing focus pauses nothing. The game
    // also empties both hands when it pauses, which would give a guest's gun away.
    internal static class LivePause
    {
        private static Harmony patch;
        private static PauseMenu menu;
        private static bool background;
        internal static bool On { get; private set; }

        internal static void Set(bool on)
        {
            if (on && Pause.BlockPauseUnpause) Close(); // The level is changing.
            if (on == On) return;
            if (patch == null)
            {
                patch = new Harmony("lionmanofgod.coop.pause");
                patch.Patch(AccessTools.Method(typeof(PauseMenu), nameof(PauseMenu.TogglePause)), prefix: new HarmonyMethod(typeof(LivePause), nameof(Toggle)));
                patch.Patch(AccessTools.Method(typeof(Pause), nameof(Pause.PauseGame)), prefix: new HarmonyMethod(typeof(LivePause), nameof(Never)));
                patch.Patch(AccessTools.Method(typeof(Pause), nameof(Pause.UnpauseGame)), prefix: new HarmonyMethod(typeof(LivePause), nameof(Resume)));
                foreach (string name in new[] { "OnApplicationFocus", "OnApplicationPause" })
                    patch.Patch(AccessTools.Method(typeof(Pause), name), prefix: new HarmonyMethod(typeof(LivePause), nameof(Never)));
            }
            // Somebody joined while the game stood still, or the room closed under an open menu.
            if (on && Pause.IsPaused) Pause.ForceUnpauseGame();
            if (!on) Close();
            // The desktop window may lose focus without freezing this player for the others.
            if (on) { background = Application.runInBackground; Application.runInBackground = true; }
            else Application.runInBackground = background;
            On = on;
        }

        private static void Close()
        {
            if (menu && menu.gameObject.activeSelf) menu.CloseMenu();
            menu = null;
        }

        private static bool Never() => !On;

        private static bool Toggle(PauseMenu __instance)
        {
            if (!On) return true;
            if (Pause.BlockPauseUnpause) return false;
            menu = __instance;
            if (menu.gameObject.activeSelf) Close();
            else menu.OpenMenu();
            return false;
        }

        // Every button of the menu asks for this first.
        private static bool Resume()
        {
            if (!On) return true;
            Close();
            return false;
        }
    }
}
