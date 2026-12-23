using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Footlong;
using Footlong.Content;
using Footlong.FirearmModules;
using HarmonyLib;
using Stopwatch = System.Diagnostics.Stopwatch;
using UnityEngine;

namespace RetubedCoop
{
    // Let the native selector, hammer, bolt, chamber and projectile code run as normal.
    internal sealed class SharedTriggers : IDisposable
    {
        internal sealed class Control
        {
            public FirearmBase Gun;
            public SelfLoadingFirearm Auto;
            public ManualGun Manual;
            public RemoteTarget Shooter;
            public Vector3 Eye;
            public readonly SharedSlide Slide = new SharedSlide();
            public readonly TriggerLatch Latch = new TriggerLatch();
            public float Pressure;
            public long Received;
            public uint Credited;
            public float Peak;
        }

        private readonly Harmony patch = new Harmony("lionmanofgod.coop.sharedtrigger");
        private static readonly Dictionary<FirearmBase, Control> active =
            new Dictionary<FirearmBase, Control>();
        // Native updates only know their own trigger parts.
        private static readonly Dictionary<object, Control> parts = new Dictionary<object, Control>();
        [ThreadStatic] private static Control firing;

        public SharedTriggers()
        {
            try
            {
                patch.Patch(AccessTools.Method(typeof(Recoil), "GetMuscleMeatStrength"),
                    postfix: new HarmonyMethod(typeof(SharedTriggers), nameof(Strength)));
                patch.Patch(AccessTools.Method(typeof(FireControlGroup), nameof(FireControlGroup.UpdateInput)),
                    postfix: new HarmonyMethod(typeof(SharedTriggers), nameof(Apply)));
                patch.Patch(AccessTools.Method(typeof(Trigger), nameof(Trigger.Update)),
                    prefix: new HarmonyMethod(typeof(SharedTriggers), nameof(Squeeze)));
                patch.Patch(AccessTools.Method(typeof(MagazineWell), "TryInsertMagazine"),
                    prefix: new HarmonyMethod(typeof(SharedTriggers), nameof(Insert)));
                patch.Patch(AccessTools.Method(typeof(FCGGripSafety), "Update"),
                    prefix: new HarmonyMethod(typeof(SharedTriggers), nameof(Grip)));
                patch.Patch(AccessTools.Method(typeof(FirearmBase), nameof(FirearmBase.Fire)),
                    prefix: new HarmonyMethod(typeof(SharedTriggers), nameof(Begin)),
                    transpiler: new HarmonyMethod(typeof(SharedTriggers), nameof(RouteShot)),
                    finalizer: new HarmonyMethod(typeof(SharedTriggers), nameof(End)));
                patch.Patch(AccessTools.Method(typeof(Player), nameof(Player.GetDamageSource)),
                    postfix: new HarmonyMethod(typeof(SharedTriggers), nameof(Credit)));
            }
            catch { Dispose(); throw; }
        }

        private static void Strength(Recoil __instance, ref float __result)
        {
            foreach (var control in active.Values)
                if (control.Gun && control.Gun.Recoil == __instance)
                {
                    __result = control.Shooter.Active ? Mathf.Clamp01(control.Shooter.Muscle / 6f) : 0;
                    return;
                }
        }

        internal static RemoteTarget Holder(FirearmBase gun) =>
            gun && active.TryGetValue(gun, out var c) ? c.Shooter : null;

        internal static bool Supports(FirearmBase gun) => gun is SelfLoadingFirearm self
            ? self.GetBarrels().Length == 1 && self.GetBarrel(0).MuzzleTransform &&
                self.GetBarrel(0).chamber != null && self.FireControlGroup != null
            : ManualGun.Supports(gun);

        public Control Start(FirearmBase gun, RemoteTarget shooter)
        {
            var control = new Control { Gun = gun, Shooter = shooter, Auto = gun as SelfLoadingFirearm };
            if (!control.Auto) control.Manual = ManualGun.For(gun);
            active.Add(gun, control);
            object part = control.Auto ? control.Auto.FireControlGroup : (object)control.Manual?.Trigger;
            if (part != null) parts.Add(part, control);
            control.Manual?.Begin();
            return control;
        }

        public static void Stop(Control control)
        {
            if (control == null) return;
            control.Slide.Release();
            control.Manual?.End();
            active.Remove(control.Gun);
            object part = control.Auto ? control.Auto.FireControlGroup : (object)control.Manual?.Trigger;
            if (part != null) parts.Remove(part);
        }

        // Native proximity triggers must not attach a magazine before the
        // guest's offhand press. Explicit insertions still run through the well.
        private static bool Insert(MagazineWell __instance, float forceInsertPos) =>
            forceInsertPos >= 0 || !__instance.Firearm || !active.ContainsKey(__instance.Firearm);

        private static void Squeeze(Trigger __instance, ref float triggerInput)
        {
            if (!parts.TryGetValue(__instance, out var c)) return;
            triggerInput = c.Shooter.Active && c.Gun && c.Gun.CanPullTrigger() &&
                Stopwatch.GetTimestamp() - c.Received <= Stopwatch.Frequency * .15 ? c.Manual.Pressure : 0;
            c.Peak = Mathf.Max(c.Peak, triggerInput);
        }

        private static bool Grip(SelfLoadingFirearm ___firearm, FireControlGroup.FCGSelector ___selector,
            float ___selectTime, ref float ___posNrm)
        {
            if (!active.TryGetValue(___firearm, out var c) || !c.Shooter.Active ||
                Stopwatch.GetTimestamp() - c.Received > Stopwatch.Frequency * .15) return true;
            // The grip is held for the duration of the host-approved lease.
            ___posNrm = Mathf.MoveTowards(___posNrm, 1,
                TimeManager.InteractionDeltaTime / Mathf.Max(.001f, ___selectTime));
            ___selector.SetPositionDirect(___posNrm);
            return false;
        }

        private static void Apply(FireControlGroup __instance, ref float ___targetTriggerPos)
        {
            if (!parts.TryGetValue(__instance, out var c)) return;
            ___targetTriggerPos = c.Shooter.Active && c.Gun && c.Gun.CanPullTrigger() &&
                Stopwatch.GetTimestamp() - c.Received <= Stopwatch.Frequency * .15
                ? __instance.Trigger.RemapTriggerInput(c.Pressure) : 0;
            c.Peak = Mathf.Max(c.Peak, ___targetTriggerPos);
        }

        private static void Begin(FirearmBase __instance, out Control __state)
        {
            __state = firing;
            firing = active.TryGetValue(__instance, out var c) ? c : null;
        }

        // Replace only the native dispatch in Fire. Other events, including
        // nested callbacks from listeners, must not inherit the trigger owner.
        private static IEnumerable<CodeInstruction> RouteShot(IEnumerable<CodeInstruction> code)
        {
            var track = AccessTools.Method(typeof(EventTracker), nameof(EventTracker.Track));
            var relay = AccessTools.Method(typeof(SharedTriggers), nameof(TrackShot));
            int replaced = 0;
            foreach (var instruction in code)
            {
                if (instruction.Calls(track))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = relay;
                    replaced++;
                }
                yield return instruction;
            }
            if (replaced != 1) throw new InvalidOperationException("Unrecognized firearm event dispatch.");
        }

        private static void TrackShot(EventTracker tracker, EventTracker.EventType kind, object source, object[] data)
        {
            if (kind == EventTracker.EventType.Shoot && firing != null && ReferenceEquals(source,firing.Gun))
            {
                // A shared weapon already produced its projectile on the host.
                // The native practical listener uses the host's boundary flag,
                // so account for the remote discharge here exactly once.
                if (RangeScores.InRange)
                {
                    if (firing.Shooter.Active) RangeScores.GuestShot(firing.Eye);
                }
                else OrderCredit.TrackActor(tracker,firing.Shooter,kind,source,data);
            }
            else tracker.Track(kind,source,data);
        }

        private static void End(Control __state) => firing = __state;

        private static void Credit(ref DamageSource __result)
        {
            if (firing == null || !firing.Shooter.Active) return;
            __result.entity = firing.Shooter.Id;
            firing.Credited++;
        }

        public void Dispose()
        {
            foreach (var control in active.Values) control.Slide.Release();
            active.Clear();
            parts.Clear();
            firing = null;
            patch.UnpatchSelf();
        }
    }
}
