using System;
using System.Reflection;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RetubedCoop
{
    // During unload the engine destroys components in arbitrary order. Live
    // item releases, stash operations and in-scene joint changes stay native.
    internal sealed class SceneCleanup : IDisposable
    {
        private readonly Harmony hooks = new Harmony("org.retubed.coop.scenecleanup");
        private static readonly MethodInfo Unlink = AccessTools.Method(typeof(Throwable), "RemovedFromMultiGrab");
        private static int? departing;
        private static bool quitting;
        private static readonly List<(VisualEffectDef Effect, IContentLoadRequest<GameObject> Request)> pending =
            new List<(VisualEffectDef, IContentLoadRequest<GameObject>)>();

        public SceneCleanup()
        {
            if (Unlink == null) throw new MissingMethodException("Throwable.RemovedFromMultiGrab");
            try
            {
                hooks.Patch(AccessTools.Method(typeof(CompoundRigidbody), nameof(CompoundRigidbody.UpdateInheritedComponents)),
                    prefix: new HarmonyMethod(typeof(SceneCleanup), nameof(CanRebuild)));
                hooks.Patch(AccessTools.Method(typeof(VisualEffectDef), nameof(VisualEffectDef.ReleasePrefab)),
                    prefix: new HarmonyMethod(typeof(SceneCleanup), nameof(CanRelease)));
                hooks.Patch(AccessTools.Method(typeof(GrillWeather), "OnDestroy"),
                    prefix: new HarmonyMethod(typeof(SceneCleanup), nameof(RemoveWeather)));
                hooks.Patch(AccessTools.Method(typeof(Throwable), "OnDestroy"),
                    prefix: new HarmonyMethod(typeof(SceneCleanup), nameof(BeforeDestroy)));
                hooks.Patch(AccessTools.Method(typeof(VirtualRigidbody), "OnDestroy"),
                    prefix: new HarmonyMethod(typeof(SceneCleanup), nameof(DetachParts)));
            }
            catch { hooks.UnpatchSelf(); throw; }
            FLSceneManager.BeforeSceneExit += Leaving;
            SceneManager.sceneUnloaded += Unloaded;
            Application.quitting += Quitting;
        }

        private static void Leaving() => departing = SceneManager.GetActiveScene().handle;
        private static void Quitting() => quitting = true;
        private static void Unloaded(Scene scene)
        {
            if (scene.handle == departing) departing = null;
        }

        private static bool Leaving(Component part) => quitting || part.gameObject.scene.handle == departing;

        // UnregisterChild still removes the child, but must not add fresh
        // components to a group that's already leaving the scene.
        private static bool CanRebuild(CompoundRigidbody __instance) => !Leaving(__instance);

        private static bool CanRelease(VisualEffectDef __instance, int ____referenceCount,
            IContentLoadRequest<GameObject> ____effectLoadRequest)
        {
            // Keep the last reference until the asynchronous request has a handle.
            // Blocking on a load during scene activation can disrupt Hub assets.
            if ((!quitting && !departing.HasValue) || ____referenceCount != 1 ||
                ____effectLoadRequest == null || ____effectLoadRequest.Completed) return true;
            if (!pending.Exists(entry => ReferenceEquals(entry.Request, ____effectLoadRequest)))
                pending.Add((__instance, ____effectLoadRequest));
            return false;
        }

        internal static void Drain()
        {
            for (int i = pending.Count-1; i >= 0; i--)
            {
                var entry = pending[i];
                if (!entry.Request.Completed) continue;
                pending.RemoveAt(i);
                entry.Effect.ReleasePrefab();
                Debug.Log("[Cleanup] Released pending effect after load.");
            }
        }

        // The AI manager can disappear before its weather object. In that
        // order native cleanup stops before detaching the two static handlers.
        private static bool RemoveWeather(GrillWeather __instance)
        {
            if (Singleton<AIManager>.I) return true;
            Sosig.ModifySpeedGlobal -= (Sosig.SpeedModifier)Delegate.CreateDelegate(
                typeof(Sosig.SpeedModifier),__instance,AccessTools.Method(typeof(GrillWeather),"ModifySosigSpeed"));
            Sosig.ModifyDamageResistGlobal -= (Sosig.DamageResistModifier)Delegate.CreateDelegate(
                typeof(Sosig.DamageResistModifier),__instance,AccessTools.Method(typeof(GrillWeather),"ModifySosigDamage"));
            Debug.Log("[Cleanup] Detached grill weather after AI manager teardown.");
            return false;
        }

        private static void BeforeDestroy(Throwable __instance)
        {
            if (!__instance.IsMultiGrabChild || !Leaving(__instance)) return;
            // Both sides are going away. Unlink this child before native OnDestroy
            // tries to dissolve the group and apply velocity to its dying siblings.
            Unlink.Invoke(__instance, new object[] { __instance.parentMultiGrab });
        }

        private static void DetachParts(VirtualRigidbody __instance)
        {
            if (__instance.affixedBodies.Count == 0 || !Leaving(__instance)) return;
            // Unaffix normally recreates rigidbodies and re-enables joints on the
            // remaining parts. Both ends in this scene are being destroyed.
            foreach (var other in __instance.affixedBodies.ToArray())
                if (other && Leaving(other)) __instance.Unaffix(other, updateImmediately: false);
        }

        public void Dispose()
        {
            // Plugin destruction may precede scene objects during application quit.
            if (quitting) return;
            Drain();
            Application.quitting -= Quitting;
            SceneManager.sceneUnloaded -= Unloaded;
            FLSceneManager.BeforeSceneExit -= Leaving;
            departing = null;
            hooks.UnpatchSelf();
        }
    }
}
