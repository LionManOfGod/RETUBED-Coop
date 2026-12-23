using System;
using Footlong;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RetubedCoop
{
    // StopSession disposes the socket and all account overlays immediately.
    // Unity can keep the old facility alive for the asynchronous loading screen.
    // Retain only native identities during this interval, never a PoseSession.
    internal static class LostHostGuard
    {
        private static Harmony hooks;
        private static int scene;
        private static Player owner;
        private static WorkOrderManager manager;

        internal static bool Begin()
        {
            var facility = Singleton<Facility>.I;
            if (!facility || hooks != null) return false;
            scene = facility.gameObject.scene.handle;
            owner = Singleton<Player>.I;
            manager = Singleton<WorkOrderManager>.I;
            hooks = new Harmony("lionmanofgod.coop.losthost");
            try
            {
                void Block(Type type, string method, string prefix, Type[] args = null) =>
                    hooks.Patch(AccessTools.Method(type,method,args),
                        prefix:new HarmonyMethod(typeof(LostHostGuard),prefix) { priority = Priority.First });
                Block(typeof(Player),"Died",nameof(AllowDeath));
                Block(typeof(WorkOrderManager),"CompleteWorkOrder",nameof(AllowPayout),
                    new[] { typeof(WorkOrderDefinition.WorkOrderData) });
                Block(typeof(SosigGrinder),"GrindPlayer",nameof(AllowMachine));
                Block(typeof(PneumaticStation),nameof(PneumaticStation.LeaveLeverPulled),nameof(AllowMachine));
                SceneManager.sceneUnloaded += Unloaded;
                return true;
            }
            catch
            {
                End();
                throw;
            }
        }

        private static bool AllowDeath(Player __instance)
        {
            if (!ReferenceEquals(owner,__instance)) return true;
            // Kill and lethal damage write zero before invoking Died. Do not
            // send a hazard, award a revive, or start the native death coroutine.
            if (__instance && __instance.CurrentHealth <= 0 && __instance.MaxHealth > 0)
                __instance.SetHealth(1);
            return false;
        }

        private static bool AllowPayout(WorkOrderManager __instance) =>
            !ReferenceEquals(manager,__instance) || SceneManager.GetActiveScene().handle != scene;

        private static bool AllowMachine(Component __instance) =>
            !__instance || __instance.gameObject.scene.handle != scene;

        private static void Unloaded(Scene oldScene)
        {
            if (oldScene.handle == scene) End();
        }

        internal static void End()
        {
            if (hooks == null) return;
            SceneManager.sceneUnloaded -= Unloaded;
            var installed = hooks;
            hooks = null;
            owner = null;
            manager = null;
            scene = 0;
            installed.UnpatchSelf();
        }
    }
}
