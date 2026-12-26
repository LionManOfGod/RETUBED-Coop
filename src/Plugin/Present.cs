using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Which things of a kind there are, without searching the level. Unity's own search looks at every
    // object: 10 ms and more in a raid, and several of those a second made every raid stutter.
    // The first question searches once. After that each new one is noted as it wakes up.
    internal static class Present
    {
        private static readonly Dictionary<Type, HashSet<Component>> kinds = new Dictionary<Type, HashSet<Component>>();
        private static readonly HashSet<Type> searched = new HashSet<Type>();
        private static readonly Harmony patch = new Harmony("lionmanofgod.coop.present");

        internal static T[] All<T>() where T : Component
        {
            if (searched.Contains(typeof(T))) return Search<T>();
            if (!kinds.TryGetValue(typeof(T), out var known))
            {
                kinds[typeof(T)] = known = new HashSet<Component>();
                var start = new[] { "Awake", "OnEnable", "Start" }.Select(name => typeof(T).GetMethod(name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null)).FirstOrDefault(m => m != null);
                try
                {
                    if (start == null) throw new MissingMethodException("nothing to follow");
                    patch.Patch(start, postfix: new HarmonyMethod(typeof(Present), nameof(Note)));
                }
                catch (Exception error)
                {
                    searched.Add(typeof(T));
                    kinds.Remove(typeof(T));
                    Debug.LogWarning($"[Present] {typeof(T).Name} is searched for: {error.Message}");
                    return Search<T>();
                }
                foreach (var one in Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None)) known.Add(one);
            }
            known.RemoveWhere(c => !c);
            return known.Where(c => c.gameObject.activeInHierarchy).Cast<T>().ToArray();
        }

        internal static T First<T>() where T : Component => All<T>().FirstOrDefault();

        private static T[] Search<T>() where T : Component => Object.FindObjectsByType<T>(FindObjectsSortMode.None);

        private static void Note(Component __instance)
        {
            for (var type = __instance.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                if (kinds.TryGetValue(type, out var known)) known.Add(__instance);
        }

        // RETUBED's own menu input searches for the event system twice a second.
        internal static void Open()
        {
            PresentMenu.Open(patch);
            try
            {
                var type = AccessTools.TypeByName("RecompUiInput");
                if (type == null) return;
                int found = 0;
                foreach (var method in type.GetMethods(AccessTools.all).Where(m => m.DeclaringType == type && m.GetMethodBody() != null && !m.ContainsGenericParameters))
                {
                    if (!PatchProcessor.GetOriginalInstructions(method).Any(Searches)) continue;
                    patch.Patch(method, transpiler: new HarmonyMethod(typeof(Present), nameof(Redirect)));
                    found++;
                }
                Debug.Log($"[Present] Menu input: {found} searches replaced.");
            }
            catch (Exception error) { Debug.LogWarning("[Present] Menu input searches as before: " + error.Message); }
        }

        private static bool Searches(CodeInstruction code) => code.operand is MethodInfo { IsGenericMethod: true, Name: "FindObjectsByType" } method &&
            method.GetGenericArguments()[0] == typeof(UnityEngine.EventSystems.EventSystem) && method.GetParameters().Length == 2;

        private static IEnumerable<CodeInstruction> Redirect(IEnumerable<CodeInstruction> codes)
        {
            foreach (var code in codes)
            {
                if (Searches(code)) code.operand = AccessTools.Method(typeof(Present), nameof(EventSystems));
                yield return code;
            }
        }
        private static UnityEngine.EventSystems.EventSystem[] EventSystems(FindObjectsInactive inactive, FindObjectsSortMode sort) =>
            inactive == FindObjectsInactive.Exclude ? All<UnityEngine.EventSystems.EventSystem>() : Object.FindObjectsByType<UnityEngine.EventSystems.EventSystem>(inactive, sort);
    }
}
