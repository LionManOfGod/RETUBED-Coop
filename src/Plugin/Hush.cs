using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Doors that the Stalker opens make no sound: not the button, not the motor, and not when they close by themselves.
    // The host knows who opens a door. Its guests hear from it which doors are quiet.
    internal static class Hush
    {
        private const float Least = 3;
        private static readonly AccessTools.FieldRef<Door, DoorSoundPlayer> soundOf = AccessTools.FieldRefAccess<Door, DoorSoundPlayer>("sound");
        private static readonly Dictionary<Door, float> quiet = new Dictionary<Door, float>();
        private static readonly HashSet<DoorSoundPlayer> muted = new HashSet<DoorSoundPlayer>();
        private static bool sneaking, guest;
        // For trials: motors and buttons that stayed silent.
        internal static int Motors, Buttons, Steps;

        internal static void Start(Harmony patch, bool asGuest)
        {
            guest = asGuest;
            Clear();
            Motors = Buttons = Steps = 0;
            HarmonyMethod Mine(string name) => new HarmonyMethod(typeof(Hush), name);
            patch.Patch(AccessTools.Method(typeof(DoorSoundPlayer), nameof(DoorSoundPlayer.Play)), prefix: Mine(nameof(Motor)));
            patch.Patch(AccessTools.Method(typeof(DoorSlidingPhysical), nameof(DoorSlidingPhysical.OnUpdate)), postfix: Mine(nameof(Slid)));
            if (guest) return;
            DoorFire.Start(patch);
            patch.Patch(AccessTools.Method(typeof(Door), nameof(Door.AgentOpen)), prefix: Mine(nameof(MayPress)));
            patch.Patch(AccessTools.Method(typeof(DoorControlButton), nameof(DoorControlButton.Press)), prefix: Mine(nameof(Pressed)));
            patch.Patch(AccessTools.Method(typeof(DoorControlButton), "PlayPressSound"), prefix: Mine(nameof(Button)));
            patch.Patch(AccessTools.Method(typeof(SosigLocomotor), "UpdateNavMeshLinkTraversal"), prefix: Mine(nameof(Walks)), finalizer: Mine(nameof(Walked)));
        }

        internal static void Clear()
        {
            quiet.Clear();
            muted.Clear();
            pressed.Clear();
            sliding.Clear();
            sneaking = false;
        }

        // Everybody who waits at a door presses its button every two seconds, and the button also closes. Two of them kept
        // a door half open for good. Nobody presses for a door that is open or on its way, unless it hangs.
        private const float Settles = 1.5f, Hangs = 10;
        private static readonly Dictionary<Door, float> pressed = new Dictionary<Door, float>();
        // For trials: presses that would have closed a door on somebody.
        internal static int Spared;
        private static bool MayPress(Door __instance)
        {
            if (!__instance.CanAgentUseControlButton) return true;
            float now = Time.time;
            bool known = pressed.TryGetValue(__instance, out float last);
            if (__instance.IsFullyOpen || !__instance.IsNotOpen && (!known || now < last + Hangs) || known && now < last + Settles)
            {
                if (!known) pressed[__instance] = now;
                Spared++;
                return false;
            }
            pressed[__instance] = now;
            return true;
        }

        // These doors are pushed open by physics and only count as open when they have arrived. One that something holds
        // stays half open and nobody walks through it. After a while it opens the rest of the way anyway.
        private const float Slides = 6;
        private static readonly Dictionary<DoorSlidingPhysical, float> sliding = new Dictionary<DoorSlidingPhysical, float>();
        private static readonly FieldInfo panels = AccessTools.Field(typeof(DoorSlidingPhysical), "panels");
        internal static int Freed;
        private static void Slid(DoorSlidingPhysical __instance)
        {
            if (!__instance.Animating || __instance.IsNotOpen) { if (sliding.Count > 0) sliding.Remove(__instance); return; }
            if (!sliding.TryGetValue(__instance, out float since)) { sliding.Add(__instance, Time.time); return; }
            if (Time.time < since + Slides) return;
            sliding.Remove(__instance);
            Freed++;
            var holds = new List<string>();
            foreach (var panel in (System.Array)panels.GetValue(__instance))
            {
                var body = (Rigidbody)AccessTools.Field(panel.GetType(), "rigidbody").GetValue(panel);
                var goal = (Vector3)AccessTools.Field(panel.GetType(), "targetPos").GetValue(panel);
                holds.Add($"{(body.transform.localPosition - goal).magnitude:F2} m left");
                foreach (var part in body.GetComponentsInChildren<Collider>())
                    foreach (var other in Physics.OverlapBox(part.bounds.center, part.bounds.extents + Vector3.one * .03f, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
                        if (!other.transform.IsChildOf(__instance.transform) && !Physics.GetIgnoreCollision(part, other) && holds.Count < 8) holds.Add($"{other.transform.root.name}/{other.name}");
                // It stands where it was going, and the door notices that by itself.
                AccessTools.Method(panel.GetType(), "SetKinematic").Invoke(panel, new object[] { true });
            }
            Debug.Log($"[Doors] {__instance.name} at {__instance.transform.position:F0} hung and was opened: {string.Join(", ", holds.Distinct())}");
        }

        internal static void Open(Door door, bool quietly)
        {
            sneaking = quietly;
            try { door.AgentOpen(); }
            finally { sneaking = false; }
        }

        internal static bool Is(Door door) => quiet.ContainsKey(door);

        internal static void Set(Door door, bool value)
        {
            if (value == quiet.ContainsKey(door)) { if (value) quiet[door] = Time.time; return; }
            if (value) { quiet.Add(door, Time.time); muted.Add(soundOf(door)); }
            else { quiet.Remove(door); muted.Remove(soundOf(door)); }
        }

        // Host: a door that has closed again is a door like any other. It takes a moment to begin to open.
        internal static void Tick()
        {
            if (quiet.Count == 0) return;
            foreach (var door in quiet.Keys.Where(d => !d).ToArray()) quiet.Remove(door);
            foreach (var door in quiet.Where(q => q.Key.IsNotOpen && q.Key.IsFullyClosed && Time.time > q.Value + Least).Select(q => q.Key).ToArray()) Set(door, false);
        }

        private static void Walks(SosigLocomotor __instance)
        {
            var bot = RaidBots.Of(__instance.sosig);
            sneaking = bot?.Sneaks == true;
            RaidBots.Hurry(bot, __instance);
        }
        private static void Walked() => sneaking = false;

        private static void Pressed(DoorControlButton __instance)
        {
            // Anybody else who uses the door is heard.
            if (__instance.door) Set(__instance.door, sneaking);
        }

        private static bool Button()
        {
            if (sneaking) Buttons++;
            return !sneaking;
        }

        // A sound that already plays still gets its end.
        private static bool Motor(DoorSoundPlayer __instance, DoorSoundPlayer.State state)
        {
            if (state != DoorSoundPlayer.State.Move || !muted.Contains(__instance)) return true;
            Motors++;
            return false;
        }
    }
}
