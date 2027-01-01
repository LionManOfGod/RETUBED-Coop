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
        private readonly Harmony hooks = new Harmony("lionmanofgod.coop.scenecleanup");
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
                hooks.Patch(AccessTools.Method(typeof(CompoundRigidbody), "UnregisterChild", new[] { typeof(VirtualRigidbody) }),
                    transpiler: new HarmonyMethod(typeof(SceneCleanup), nameof(GuardRemoval)));
                hooks.Patch(AccessTools.Method(typeof(VisualEffectDef), nameof(VisualEffectDef.ReleasePrefab)),
                    prefix: new HarmonyMethod(typeof(SceneCleanup), nameof(CanRelease)));
                hooks.Patch(AccessTools.Method(typeof(GrillWeather), "OnDestroy"),
                    prefix: new HarmonyMethod(typeof(SceneCleanup), nameof(RemoveWeather)));
                hooks.Patch(AccessTools.Method(typeof(MultiGrabInstance), "Dissolve"),
                    transpiler: new HarmonyMethod(typeof(SceneCleanup), nameof(GuardStackRelease)));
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
        private static readonly List<(CompoundRigidbody Group, VirtualRigidbody Root, int Frame)> delayed = new();

        private static bool CanRebuild(CompoundRigidbody __instance)
        {
            // A legitimate native refresh takes precedence over our pending one.
            for (int i = delayed.Count - 1; i >= 0; i--)
                if (ReferenceEquals(delayed[i].Group,__instance)) delayed.RemoveAt(i);
            return !Leaving(__instance);
        }

        // Preserve UnregisterChild, including property updates and both callbacks.
        // Pass the actual removed child to the sole inherited-component refresh.
        private static IEnumerable<CodeInstruction> GuardRemoval(IEnumerable<CodeInstruction> code)
        {
            var original = AccessTools.Method(typeof(CompoundRigidbody),nameof(CompoundRigidbody.UpdateInheritedComponents));
            var guarded = AccessTools.Method(typeof(SceneCleanup),nameof(RefreshAfterRemoval));
            int matches = 0;
            foreach (var instruction in code)
            {
                if (!instruction.Calls(original)) { yield return instruction; continue; }
                matches++;
                instruction.opcode = System.Reflection.Emit.OpCodes.Ldarg_1;
                instruction.operand = null;
                yield return instruction;
                yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Call,guarded);
            }
            if (matches != 1) throw new InvalidOperationException("Unexpected compound removal refresh count.");
        }

        private static void RefreshAfterRemoval(CompoundRigidbody group, VirtualRigidbody removed)
        {
            if (group && group.autoDestroy && !group.gameObject.activeSelf && !Leaving(group) &&
                group.ChildCount()>0 && DyingGroup(group,removed))
            {
                for (int i = 0; i < group.ChildCount(); i++)
                {
                    var other = group.GetChild(i);
                    if (other && other.gameObject.activeInHierarchy)
                    {
                        group.UpdateInheritedComponents();
                        return;
                    }
                }
                for (int i = 0; i < delayed.Count; i++)
                    if (ReferenceEquals(delayed[i].Group,group)) return;
                delayed.Add((group,group.root,Time.frameCount));
                return;
            }
            group.UpdateInheritedComponents();
        }

        private static bool DyingGroup(CompoundRigidbody group, VirtualRigidbody removed)
        {
            // A child alone being destroyed does not identify a dying assembly.
            // A positive root observation covers subsequent unregisters even
            // after Unity makes the same root compare null during destruction.
            var root = group.root;
            if (removed && removed.IsBeingDestroyed && root && root.IsBeingDestroyed) return true;
            for (int i = 0; i < delayed.Count; i++)
                if (ReferenceEquals(delayed[i].Group,group))
                    return !root || ReferenceEquals(delayed[i].Root,root);
            return false;
        }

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
            for (int i = delayed.Count-1; i >= 0; i--)
            {
                var (group,_,frame) = delayed[i];
                if (frame == Time.frameCount) continue;
                delayed.RemoveAt(i);
                if (group && !Leaving(group) && group.gameObject.scene.isLoaded && group.ChildCount()>0)
                    group.UpdateInheritedComponents();
            }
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

        // A stack can dissolve during the return to the Hub before BeforeSceneExit.
        // Keep native detachment and cleanup even when a sibling has already lost its rigidbody.
        private static IEnumerable<CodeInstruction> GuardStackRelease(IEnumerable<CodeInstruction> code)
        {
            var original = AccessTools.Method(typeof(Throwable), nameof(Throwable.Throw), new[] { typeof(Vector3), typeof(Vector3) });
            var guarded = AccessTools.Method(typeof(SceneCleanup), nameof(ReleaseStackChild));
            foreach (var instruction in code)
            {
                if (instruction.Calls(original))
                {
                    instruction.opcode = System.Reflection.Emit.OpCodes.Call;
                    instruction.operand = guarded;
                }
                yield return instruction;
            }
        }

        private static void ReleaseStackChild(Throwable child, Vector3 velocity, Vector3 spin)
        {
            if (child && child.interactable && child.Rigidbody) child.Throw(velocity, spin);
            else Debug.Log("[Cleanup] Detached a stack child whose rigidbody had already gone.");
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
            delayed.Clear();
            Application.quitting -= Quitting;
            SceneManager.sceneUnloaded -= Unloaded;
            FLSceneManager.BeforeSceneExit -= Leaving;
            departing = null;
            hooks.UnpatchSelf();
        }
    }
}
