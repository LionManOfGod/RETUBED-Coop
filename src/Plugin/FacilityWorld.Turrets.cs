using System;
using System.Collections.Generic;
using FMODUnity;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Turrets aim and fire on the host, whose shots already hurt guests. A guest's
    // turret keeps its own raising, power and damage effects and copies the rest.
    internal sealed partial class FacilityWorld
    {
        private sealed class Turret
        {
            public TurretFloorCeiling Unit;
            public WorldSnapshot.Turret State;
            public byte Shots, Shown;
            public bool Seen;
        }

        private static AccessTools.FieldRef<TurretFloorCeiling,T> Own<T>(string name) => AccessTools.FieldRefAccess<TurretFloorCeiling,T>(name);
        private static AccessTools.FieldRef<TurretBase,T> Base<T>(string name) => AccessTools.FieldRefAccess<TurretBase,T>(name);
        private static readonly AccessTools.FieldRef<TurretFloorCeiling,float> heading = Own<float>("rotation"), turnSpeed = Own<float>("maxTurnSpeed");
        private static readonly AccessTools.FieldRef<TurretFloorCeiling,bool> hunting = Own<bool>("searching"), locked = Own<bool>("hasTarget"),
            raised = Own<bool>("raised"), raising = Own<bool>("raiseAnimating");
        private static readonly AccessTools.FieldRef<TurretFloorCeiling,Transform> barrel = Own<Transform>("turretTransform");
        private static readonly AccessTools.FieldRef<TurretFloorCeiling,IPlayingSound> turning = Own<IPlayingSound>("rotateSoundPlaying");
        private static readonly AccessTools.FieldRef<TurretFloorCeiling,EventReference> turnSound = Own<EventReference>("rotateSound");
        private static readonly AccessTools.FieldRef<TurretFloorCeiling,Renderer> eye = Own<Renderer>("eyeRenderer");
        private static readonly AccessTools.FieldRef<TurretFloorCeiling,Material> eyeLocked = Own<Material>("eyeMatLocked");
        private static readonly AccessTools.FieldRef<TurretFloorCeiling,GameObject> glow = Own<GameObject>("eyeLockedGlow"),
            infectedGlow = Own<GameObject>("eyeLockedGlowInfected");
        private static readonly AccessTools.FieldRef<TurretFloorCeiling,SecurityHardware> hardware = Own<SecurityHardware>("secHardware");
        private static readonly AccessTools.FieldRef<TurretBase,InfectedHardware> infection = Base<InfectedHardware>("infectedHardware");
        private static readonly AccessTools.FieldRef<TurretBase,float> shock = Base<float>("_EMPedTimer"), blind = Base<float>("_chaffBlindTimer");
        private static readonly AccessTools.FieldRef<TurretBase,Transform[]> muzzles = Base<Transform[]>("muzzleTransforms");
        private static readonly AccessTools.FieldRef<TurretBase,EventReference> shotSound = Base<EventReference>("shotSound");
        private static readonly AccessTools.FieldRef<TurretBase,ExternalReference<MuzzleVFXProfile>> flash = Base<ExternalReference<MuzzleVFXProfile>>("muzzleFlash");

        private readonly Turret[] turrets;
        private readonly Dictionary<TurretBase,Turret> turretIndex = new Dictionary<TurretBase,Turret>();

        private void PatchTurrets(Func<string,HarmonyMethod> hook)
        {
            if (turrets.Length == 0) return;
            if (!guest)
            {
                patch.Patch(AccessTools.Method(typeof(TurretBase),"Fire"),postfix:hook(nameof(CountShot)));
                return;
            }
            patch.Patch(AccessTools.Method(typeof(TurretBase),"OnThink"),prefix:hook(nameof(LeaveToHost)));
            patch.Patch(AccessTools.Method(typeof(TurretFloorCeiling),"ShouldSearchForTarget"),prefix:hook(nameof(HostSearching)));
            patch.Patch(AccessTools.Method(typeof(TurretFloorCeiling),"SightSounds"),prefix:hook(nameof(HostLocked)));
            patch.Patch(AccessTools.Method(typeof(TurretFloorCeiling),"UpdateRotation"),prefix:hook(nameof(HostHeading)));
            patch.Patch(AccessTools.Method(typeof(TurretFloorCeiling),"Update"),postfix:hook(nameof(ShowEye)));
        }

        private static Turret Find(TurretBase unit) => active != null && active.turretIndex.TryGetValue(unit,out var turret) ? turret : null;
        private static Turret Mirrored(TurretBase unit) => active != null && !active.mismatched ? Find(unit) : null;

        private static void CountShot(TurretBase __instance)
        {
            var turret = Find(__instance);
            if (turret != null) turret.Shots++;
        }

        private static bool LeaveToHost(TurretBase __instance) => Mirrored(__instance) == null;

        private static bool HostSearching(TurretFloorCeiling __instance, ref bool __result)
        {
            var turret = Mirrored(__instance);
            if (turret == null) return true;
            __result = (turret.State.Flags & WorldSnapshot.Turret.Searching) != 0;
            return false;
        }

        private static void HostLocked(TurretFloorCeiling __instance, ref bool ___hasTarget)
        {
            var turret = Mirrored(__instance);
            if (turret != null) ___hasTarget = (turret.State.Flags & WorldSnapshot.Turret.Locked) != 0;
        }

        private static bool HostHeading(TurretFloorCeiling __instance)
        {
            var turret = Mirrored(__instance);
            if (turret == null) return true;
            ref var sound = ref turning(__instance);
            float before = heading(__instance), target = turret.State.Angle * 360f / 65536f;
            float after = Mathf.LerpAngle(before,target,1 - Mathf.Exp(-Time.deltaTime*18));
            heading(__instance) = after;
            barrel(__instance).localRotation = Quaternion.Euler(0,after,0);
            bool moving = raised(__instance) && !raising(__instance) && Time.deltaTime > 0 &&
                Mathf.Abs(Mathf.DeltaAngle(before,after))/Time.deltaTime > turnSpeed(__instance)*.1f;
            if (moving && sound == null) sound = Singleton<global::Audio>.I.PlaySound(turnSound(__instance),__instance.transform);
            else if (!moving && sound != null)
            {
                sound.Stop();
                sound = null;
            }
            return false;
        }

        private static void ShowEye(TurretFloorCeiling __instance)
        {
            var turret = Mirrored(__instance);
            if (turret == null || (turret.State.Flags & WorldSnapshot.Turret.Locked) == 0) return;
            var power = hardware(__instance);
            if (!power || !power.Powered || __instance.IsDisrupted) return;
            var growth = infection(__instance);
            bool infected = growth && !growth.Cleansed;
            if (!infected) eye(__instance).sharedMaterial = eyeLocked(__instance);
            var light = infected ? infectedGlow(__instance) : glow(__instance);
            if (light) light.SetActive(true);
        }

        private bool CaptureTurrets()
        {
            bool busy = false;
            state.TurretCount = turrets.Length;
            for (int i = 0; i < turrets.Length; i++)
            {
                var turret = turrets[i];
                byte flags = 0;
                ushort angle = 0;
                if (turret.Unit)
                {
                    if (hunting(turret.Unit)) flags |= WorldSnapshot.Turret.Searching;
                    if (locked(turret.Unit)) flags |= WorldSnapshot.Turret.Locked;
                    if (turret.Unit.IsDisrupted) flags |= WorldSnapshot.Turret.Disrupted;
                    if (turret.Unit.IsBlind) flags |= WorldSnapshot.Turret.Blind;
                    angle = (ushort)(Mathf.RoundToInt(Mathf.Repeat(heading(turret.Unit),360)*65536/360) & 0xffff);
                }
                busy |= (flags & WorldSnapshot.Turret.Locked) != 0;
                state.Turrets[i] = turret.State = new WorldSnapshot.Turret { Angle = angle, Flags = flags, Shots = turret.Shots };
            }
            return busy;
        }

        private void ReceiveTurrets(WorldSnapshot latest)
        {
            for (int i = 0; i < turrets.Length; i++)
            {
                var turret = turrets[i];
                turret.State = latest.Turrets[i];
                if (!turret.Unit) continue;
                var machine = (IDamagableMachine)turret.Unit;
                if ((turret.State.Flags & WorldSnapshot.Turret.Disrupted) != 0)
                {
                    if (shock(turret.Unit) > 0) shock(turret.Unit) = .6f;
                    else machine.EMPHit(.6f);
                }
                if ((turret.State.Flags & WorldSnapshot.Turret.Blind) != 0)
                {
                    if (blind(turret.Unit) > 0) blind(turret.Unit) = .6f;
                    else machine.ChaffHit(.6f);
                }
                // One flash per snapshot. A joining guest starts from the current count.
                if (turret.Seen && turret.State.Shots != turret.Shown) ShowShot(turret.Unit,turret.State.Shots);
                turret.Seen = true;
                turret.Shown = turret.State.Shots;
            }
        }

        private int turretFlashes;

        private void ShowShot(TurretFloorCeiling unit, byte shots)
        {
            var points = muzzles(unit);
            if (points == null || points.Length == 0) return;
            var point = points[shots % points.Length];
            if (!point) return;
            turretFlashes++;
            Singleton<global::Audio>.I.PlaySound(shotSound(unit),point);
            if (Singleton<MuzzleFlashManager>.I && flash(unit).TryGetAsset(out var profile) && profile)
                Singleton<MuzzleFlashManager>.I.CreateMuzzleFlash(profile,point,.5f,.5f);
        }
    }
}
