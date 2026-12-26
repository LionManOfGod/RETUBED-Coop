using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // RETUBED 0.3.1 looks after its tab on the wrist menu, open or not: twice a second it searched the
    // level for the menu's tabs, and every five seconds and after each loaded scene for the menu itself.
    // That is 30 ms and more in a raid. The only wrist menu is on the player, so that is where to look.
    internal static class PresentMenu
    {
        private static readonly FieldInfo owner = AccessTools.Field(typeof(WristMenuStateButton), "_wristMenuStateHandler");

        internal static void Open(Harmony patch)
        {
            try
            {
                var type = AccessTools.TypeByName("PortTest.RecompWrist");
                if (type == null) return; // Before 0.3.1.
                var tabs = AccessTools.Method(type, "TabsOf", new[] { typeof(WristMenuStateHandler) });
                var scan = AccessTools.Method(type, "Scan");
                if (owner == null || tabs == null || tabs.ReturnType != typeof(List<WristMenuStateButton>) || scan == null ||
                    PatchProcessor.GetOriginalInstructions(scan).Count(Searches) != 1) throw new MissingMemberException("RecompWrist has changed");
                patch.Patch(tabs, prefix: new HarmonyMethod(typeof(PresentMenu), nameof(Tabs)));
                patch.Patch(scan, transpiler: new HarmonyMethod(typeof(PresentMenu), nameof(Redirect)));
                Debug.Log("[Present] Wrist menu searches replaced.");
            }
            catch (Exception error) { Debug.LogWarning("[Present] Wrist menu searches as before: " + error.Message); }
        }

        private static bool Tabs(WristMenuStateHandler __0, ref List<WristMenuStateButton> __result)
        {
            var menu = __0 ? __0.GetComponentInParent<WristMenuManager>(true) : null;
            if (!menu) return true;
            var found = menu.GetComponentsInChildren<WristMenuStateButton>(true).Where(b => ReferenceEquals(owner.GetValue(b), __0))
                .OrderBy(b => b.GetInstanceID()).ToList();
            if (found.Count == 0) return true;
            __result = found;
            return false;
        }

        private static bool Searches(CodeInstruction code) => code.operand is MethodInfo { IsGenericMethod: true, Name: "FindObjectsByType" } method &&
            method.GetGenericArguments()[0] == typeof(WristMenuStateHandler) && method.GetParameters().Length == 2;

        private static IEnumerable<CodeInstruction> Redirect(IEnumerable<CodeInstruction> codes)
        {
            foreach (var code in codes)
            {
                if (Searches(code)) code.operand = AccessTools.Method(typeof(PresentMenu), nameof(Menus));
                yield return code;
            }
        }

        private static WristMenuStateHandler[] Menus(FindObjectsInactive inactive, FindObjectsSortMode sort)
        {
            var player = Singleton<Player>.I;
            return player ? player.GetComponentsInChildren<WristMenuStateHandler>(true) : Object.FindObjectsByType<WristMenuStateHandler>(inactive, sort);
        }
    }
}
