using System;
using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Some exit rooms have a gate before the way to the Hub that destroys everything a player carries. In a normal run
    // the things go up a tube before. In a raid everybody keeps what they carry, so the gate only stands open.
    internal sealed partial class RaidMode
    {
        private static readonly System.Reflection.FieldInfo exitGate = AccessTools.Field(typeof(FacilityLevelExit), "itemDestroyerGate"),
            gateFront = AccessTools.Field(typeof(ItemDestroyerGate), "frontDoor"), gateBack = AccessTools.Field(typeof(ItemDestroyerGate), "backDoor");
        private ItemDestroyerGate[] gates = Array.Empty<ItemDestroyerGate>();
        private long nextGate;
        internal int Gates => gates.Length;
        internal int GatesOpen => gates.Count(g => g && !g.enabled && ((Door)gateBack.GetValue(g)).IsOpen);

        private void PatchGates()
        {
            patch.Patch(AccessTools.Method(typeof(ItemDestroyerGate), "DestroyItems"), prefix: new HarmonyMethod(typeof(RaidMode), nameof(KeepItems)));
            // The button at the front shuts the back.
            patch.Patch(AccessTools.Method(typeof(ItemDestroyerGate), nameof(ItemDestroyerGate.OpenFrontDoor)), prefix: new HarmonyMethod(typeof(RaidMode), nameof(OnlyOpen)));
        }

        private static bool KeepItems() => Current?.map == null;
        private static bool OnlyOpen(ItemDestroyerGate __instance)
        {
            if (Current?.map == null) return true;
            Current.OpenGate(__instance);
            return false;
        }

        // Every gate in the level: a room can have one that its exit does not know.
        private void FindGates()
        {
            gates = UnityEngine.Object.FindObjectsByType<ItemDestroyerGate>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var gate in gates) { gate.enabled = false; OpenGate(gate); }
            Debug.Log($"[Raid] {gates.Length} item destroyers are off. At the hidden exit {(bool)(exitGate.GetValue(hidden) as ItemDestroyerGate)}, " +
                $"boss exit {(bool)(exitGate.GetValue(guarded) as ItemDestroyerGate)}, last exit {(bool)(exitGate.GetValue(alarmed) as ItemDestroyerGate)}.");
        }

        private void OpenGate(ItemDestroyerGate gate)
        {
            foreach (var door in new[] { (Door)gateFront.GetValue(gate), (Door)gateBack.GetValue(gate) })
                // The way in can be the door that a card or the alarm opens.
                if (door && !alarmDoors.Contains(door) && !bossDoors.Contains(door)) door.Open();
        }

        private void HoldGates(long now)
        {
            if (now < nextGate) return;
            nextGate = now + 500;
            foreach (var gate in gates) if (gate) { gate.enabled = false; OpenGate(gate); }
        }
    }
}
