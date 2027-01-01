using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // A keycard also turns off an alarm grid. The game does that in the reader's event, which a guest's game leaves to
    // the host because it opens doors too. So the grid stayed on for guests, and walking through it set off the alarm.
    internal sealed partial class FacilityDoors
    {
        internal static int GridsOff;

        private void QuietGrids(int index)
        {
            var reader = readers[index];
            var alone = Object.FindObjectsByType<LaserGridStandalone>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(g => g.secLocks && g.secLocks.locks.Contains(reader)).ToArray();
            // A grid with its own reader: nothing but the grid hangs on this event.
            foreach (var grid in alone) { Told(grid.secLocks.onUnlock, grid.name); grid.secLocks.onUnlock?.Invoke(); GridsOff++; }
            if (alone.Length != 0) return;
            Quiet(reader.onAcceptCard, reader.name);
            foreach (var group in Object.FindObjectsByType<SecLockGroup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (group.locks.Contains(reader)) Quiet(group.onUnlock, group.name);
        }

        // A reader at a door: only the lasers, the door itself comes from the host.
        private static void Quiet(UnityEvent said, string name)
        {
            if (said == null) return;
            Told(said, name);
            for (int i = 0; i < said.GetPersistentEventCount(); i++)
                if (said.GetPersistentTarget(i) is DoorFrameLaserGridEmitter emitter && emitter) { emitter.TurnOffGrid(); GridsOff++; }
        }

        private static void Told(UnityEvent said, string name)
        {
            if (said == null) return;
            Debug.Log($"[Cards] {name} does: " + string.Join(", ", Enumerable.Range(0, said.GetPersistentEventCount())
                .Select(i => $"{said.GetPersistentTarget(i)?.GetType().Name}.{said.GetPersistentMethodName(i)}")));
        }

        // Both computers pick the same alarm grid that a card turns off. -1: this level has none.
        internal int TrialGrid(out LaserGridStandalone grid, out ItemDef card)
        {
            card = null;
            grid = null;
            var defs = ContentLoadManager.GetAssetsOfType<ItemDef>().Where(d => d && d.name.StartsWith("SecCard_", StringComparison.Ordinal))
                .OrderBy(d => d.name, StringComparer.Ordinal).ToArray();
            var all = Object.FindObjectsByType<LaserGridStandalone>(FindObjectsSortMode.None);
            for (int i = 0; i < readers.Length; i++)
            {
                if (!readers[i] || !readers[i].isActiveAndEnabled || readers[i].Unlocked) continue;
                grid = all.FirstOrDefault(g => g.secLocks && g.secLocks.locks.Contains(readers[i]));
                if (!grid) continue;
                foreach (var def in defs)
                {
                    var handle = def.Prefab.GetHandle();
                    try { if (handle.Object.TryGetComponent<SecCard>(out var found) && readers[i].CanUnlockWith(found)) { card = def; return i; } }
                    finally { handle.Release(); }
                }
            }
            return -1;
        }

        internal static int TrialLasers(LaserGridStandalone grid) => grid ? grid.GetComponentsInChildren<LaserGrid>().Length : 0;
    }
}
