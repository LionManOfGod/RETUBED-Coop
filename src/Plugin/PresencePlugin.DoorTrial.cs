using Footlong.PortCompat;
using Footlong.Ballistics.Content;
using Footlong.Ballistics;
using Footlong.Content;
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
        private bool surveyed;
        private float doorGuestAt;

        private int doorShots;
        private long nextDoorShot;
        // Real bullets into the first door until it breaks.
        private bool ShotDown(Door door, long now)
        {
            if (DoorSmash.Is(door)) return true;
            if (now < nextDoorShot) return false;
            nextDoorShot = now + 120;
            RaidNeed(doorShots < 40, $"{door.name} stands after {doorShots} shots, taken {DoorDamage.Taken(door):F0}");
            var shape = DoorSmash.Panels(door).SelectMany(p => p.GetComponentsInChildren<Collider>()).First(c => !c.isTrigger && c.enabled);
            var way = DoorSmash.Through(door);
            if (doorShots % 10 == 5) Debug.Log($"[Doors] {doorShots} shots, {DoorDamage.Hits} hits, taken {DoorDamage.Taken(door):F0}.");
            var round = items.TrialItem("extref://footlong.base/Round_9x19mm_FMJ_115gr").GetProperty<Footlong.Content.ItemRoundDef>();
            Footlong.Ballistics.Ballistics.Instance.Spawn(round.ProjectileDef.Baked(), way * 350).WithPosition(shape.bounds.center - way * .6f).WithSource(player.GetDamageSource());
            doorShots++;
            return false;
        }

        private void UpdateDoorTrial(long now)
        {
            var doors = campaign.Doors;
            if (raidStep == 1)
            {
                if (now < raidAt + 4000) return;
                // Two of each kind of door, one for each direction. The same choice in both games.
                doorPicks ??= Enumerable.Range(0, doors.Count).Where(i => doors.At(i) && doors.At(i).IsNotOpen && DoorSmash.Breakable(doors.At(i)))
                    .GroupBy(i => doors.At(i).GetType().Name + doors.At(i).name).OrderBy(g => g.Key).SelectMany(g => g.Take(2)).Take(BrokenDoors).ToArray();
                if (DoorSurvey.On && !guest && !surveyed) { surveyed = true; DoorSurvey.Run(); }
                if (!guest)
                {
                    RaidNeed(doorPicks.Length >= 2, "there are no doors to break");
                    if (!ShotDown(doors.At(doorPicks[0]), now)) return;
                    RaidNeed(doorShots >= 8, $"a door broke after {doorShots} shots");
                    RaidPass($"shot a door down with {doorShots} rounds of 9 mm, headset {player.Head.position.y - player.transform.position.y:F2} m up");
                    for (int n = 1; n < doorPicks.Length; n++)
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
