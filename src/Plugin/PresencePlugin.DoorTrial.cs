using System;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // The host has doors run down in a raid. The guest's game must show the same ones broken, open to walk through and staying so.
    public sealed partial class PresencePlugin
    {
        private const int BrokenDoors = 6;
        private int[] doorPicks;
        private float doorGuestAt;

        private void UpdateDoorTrial(long now)
        {
            var doors = campaign.Doors;
            if (raidStep == 1)
            {
                if (now < raidAt + 4000) return;
                // Two of each kind of door, one for each direction. The same choice in both games.
                doorPicks ??= Enumerable.Range(0, doors.Count).Where(i => doors.At(i) && doors.At(i).IsNotOpen && DoorSmash.Breakable(doors.At(i)))
                    .GroupBy(i => doors.At(i).GetType().Name + doors.At(i).name).OrderBy(g => g.Key).SelectMany(g => g.Take(2)).Take(BrokenDoors).ToArray();
                if (!guest)
                {
                    RaidNeed(doorPicks.Length >= 2, "there are no doors to break");
                    for (int n = 0; n < doorPicks.Length; n++)
                    {
                        var door = doors.At(doorPicks[n]);
                        Debug.Log($"[Doors] The host breaks {doorPicks[n]} {door.name} at {door.transform.position}, blocked before: {Blocked(door)}");
                        DoorSmash.Break(door, DoorSmash.Through(door) * (n % 2 == 0 ? 1 : -1));
                    }
                    raidStep = 2; raidAt = now + 14000;
                    return;
                }
                var there = Enumerable.Range(0, doors.Count).Where(i => DoorSmash.Is(doors.At(i))).ToArray();
                if (there.Length == 0) return;
                if (doorGuestAt == 0) { doorGuestAt = Time.unscaledTime; return; }
                if (Time.unscaledTime < doorGuestAt + 2) return;
                Debug.Log($"[Doors] The guest sees broken: {string.Join(" ", there)}. Away: {string.Join(" ", there.Select(i => DoorSmash.Along(doors.At(i)) ? "along" : "against"))}");
                foreach (int i in there)
                {
                    var door = doors.At(i);
                    RaidNeed(!Blocked(door), $"door {i} {door.name} is still in the way");
                    RaidNeed(!Seen(door), $"door {i} {door.name} still shows its panels");
                    // Whatever this game does to it, it stays open.
                    door.Close(); door.ToggleOpen(); door.SetOpen(false);
                }
                RaidPass($"sees {there.Length} broken doors and can walk through");
                var first = doors.At(there[0]);
                StashPanel.Capture(first.transform.position - DoorSmash.Through(first) * 3 + Vector3.up * 1.5f, first.transform, "doors-guest.png", ~0, 1, 70);
                raidStep = 2; raidAt = now + 4000;
            }
            else if (raidStep == 2 && now >= raidAt)
            {
                var there = Enumerable.Range(0, doors.Count).Where(i => DoorSmash.Is(doors.At(i))).ToArray();
                if (!guest) { RaidPass($"broke {there.Length} doors: {string.Join(" ", there)}"); raidStep = 3; FinishAloneTrial(); return; }
                foreach (int i in there) RaidNeed(!Blocked(doors.At(i)) && !doors.At(i).IsNotOpen, $"door {i} closed again");
                RaidPass("still has them open after trying to close them");
                raidStep = 3;
                FinishAloneTrial();
            }

            // As wide and high as a player, from one side to the other.
            bool Blocked(Door door)
            {
                var way = DoorSmash.Through(door);
                var from = door.transform.position - way * 1f;
                if (Physics.Raycast(from + Vector3.up * 1.2f, Vector3.down, out var floor, 3, 1, QueryTriggerInteraction.Ignore)) from = floor.point;
                foreach (var hit in Physics.CapsuleCastAll(from + Vector3.up * .5f, from + Vector3.up * 1.5f, .2f, way, 2f, 1 | LayerMask.GetMask("Environment"), QueryTriggerInteraction.Ignore))
                    if (hit.collider.GetComponentInParent<Door>() == door) return true;
                return false;
            }
            bool Seen(Door door) => door.GetComponentsInChildren<MeshRenderer>().Any(r => r.enabled && !r.forceRenderingOff && r.GetComponentInParent<Rigidbody>() is { } body && body && body.GetComponentInParent<Door>() == door && r.name.IndexOf("panel", StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }
}
