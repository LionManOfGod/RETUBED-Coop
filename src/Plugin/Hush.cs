using System.Collections.Generic;
using System.Linq;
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
            if (guest) return;
            patch.Patch(AccessTools.Method(typeof(DoorControlButton), nameof(DoorControlButton.Press)), prefix: Mine(nameof(Pressed)));
            patch.Patch(AccessTools.Method(typeof(DoorControlButton), "PlayPressSound"), prefix: Mine(nameof(Button)));
            patch.Patch(AccessTools.Method(typeof(SosigLocomotor), "UpdateNavMeshLinkTraversal"), prefix: Mine(nameof(Walks)), finalizer: Mine(nameof(Walked)));
        }

        internal static void Clear()
        {
            quiet.Clear();
            muted.Clear();
            sneaking = false;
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

        private static void Walks(SosigLocomotor __instance) => sneaking = RaidBots.Of(__instance.sosig)?.Sneaks == true;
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
