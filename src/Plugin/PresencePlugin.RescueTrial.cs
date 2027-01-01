using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // The host has rescued everybody and the guest nobody. All have to be there for the guest,
        // in every level (runs) or in a raid (rescue), and end up in the guest's own save.
        private int rescueStage = -1, rescueStep;
        private long rescueAt;
        private static int StillLocked() => Rescues.Flags.Count(f => FlagManager.GetFlagValue(f) == 1);

        private void PrepareRescues()
        {
            if (rescueStep != 0) return;
            rescueStep = 1;
            RunSquads.On.Value = true;
            // Not left to chance, whatever the settings of this test are.
            LevelExtras.Keepers.Value = true;
            if (CensusTrial.On) LevelExtras.Guns.Value = !CensusTrial.Vanilla;
            RunSquads.TrialOdds(100, raidTrial == "goals" ? 100 : 0);
            foreach (var flag in Rescues.Flags) FlagManager.SetFlagValue(flag, guest ? 1 : 2, true);
            RaidNeed(StillLocked() == (guest ? 5 : 0), $"{StillLocked()} are locked up in the own save");
        }

        private static uint Kept() => Rescues.Flags.Where(f => FlagManager.GetFlagValue(f) == 2).Aggregate(0u, (all, f) => all | CampaignTravel.RoomBit(f.RefId.RefId));

        private const int ReserveSeed = 173498523;
        private void CheckTubeOverflow(long now)
        {
            var inventory = OwnSaves.Inventory;
            if (session.StageNumber > 0)
            {
                if (rescueStep == 6) { FinishAloneTrial(); return; }
                var copies = inventory.InventoryPages.Select(p => ItemParts.Seeds(ItemParts.Json(p)).Count(i => i == ReserveSeed)).ToList();
                RaidNeed(inventory.DumpQueue.Count == 0 && copies.Sum() == (guest ? 1 : 0) &&
                    (!guest || copies.Skip(1).Sum() == 1), $"unexpected reserve pages {string.Join(",", copies)}, queue {inventory.DumpQueue.Count}");
                RaidPass(guest ? "one automatic tube item in reserve" : "no guest tube item");
                rescueStep = 6;
                rescueAt = now + (guest ? 500 : 5000);
                return;
            }
            if (rescueStep == 2)
            {
                rescueStep = 3;
                if (guest)
                {
                    var flag = HarmonyLib.AccessTools.Field(typeof(PneumaticStation), "canExtractLoot");
                    var container = FindObjectsByType<PneumaticStation>(FindObjectsSortMode.None)
                        .First(s => (bool)flag.GetValue(s) && s.Container).Container;
                    var item = Items.SpawnItem(GunTrial.Named("HPoint380_Magazine_8rd"), container.transform.position, Quaternion.identity);
                    var root = item.GetComponent<SerializableObjectRoot>();
                    root.InstanceSeed = ReserveSeed;
                    var page = inventory.InventoryPages.First();
                    if (page.gridSize == Vector2Int.zero) page.gridSize = InventoryManager.InventoryGridSize;
                    for (int n = 1; n <= 1000; n++)
                    {
                        root.InstanceSeed = ReserveSeed + n;
                        if (!page.TryAddItem(ObjectSerialization.SaveObjectState(item))) break;
                        RaidNeed(n < 1000, "unbounded page");
                    }
                    root.InstanceSeed = ReserveSeed;
                    inventory.SetDirty();
                    var stored = item.GetComponent<Storable>();
                    RaidNeed(container.GetComponentsInChildren<GridStorage>().Any(g => g.DumpStore(stored, false))
                        && container.GetStored().Contains(stored), "guest tube rejected the item");
                    RaidPass($"left a magazine in the tube with {page.items.Count} items on the first page");
                    return;
                }
                RunSquads.TrialClear();
                var door = FindObjectsByType<Door>(FindObjectsSortMode.None).First(d => d.IsLocked);
                int before = BreakIn.Reinforced;
                DoorForced(door);
                DoorForced(door);
                RaidNeed(BreakIn.Reinforced == before + 1, "expected one reinforcement");
                rescueAt = now + 10000;
                return;
            }
            if (guest) return;
            if (rescueStep == 3)
            {
                if (RunSquads.Bots.Count == 1 && RunSquads.Bots.Single().Members.Any(m => m.Alive) && RunSquads.Bots.Single().Called)
                    RaidPass("one fresh squad answered");
                StandAt(campaign.TrialNext);
                rescueStep = 7;
                rescueAt = now + 2500;
                return;
            }
            campaign.TrialNext.GrindPlayer();
            rescueAt = now + 8000;
        }

        private void UpdateRunTrial(long now)
        {
            if (!session.CampaignSeed.HasValue)
            {
                if (!session.PartyReady || !session.HasPage || session.Tracks.Count != 1) { rescueAt = 0; return; }
                PrepareRescues();
                if (guest) return;
                if (rescueAt == 0) rescueAt = now + 14000;
                if (now < rescueAt) return;
                rescueAt = now + 60000;
                campaign.StartOwnTrial();
                return;
            }
            if (!session.Playing) return;
            if (local.Phase == Life.Standing && local.Health < local.Maximum * .9f) local.Heal(local.Maximum);
            RaidNeed(local.Phase == Life.Standing, "the player went down");
            if (rescueStage != session.StageNumber) { rescueStage = session.StageNumber; rescueStep = 2; rescueAt = now + 6000; }
            if (now < rescueAt) return;
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OVERFLOW") == "1")
            {
                CheckTubeOverflow(now);
                return;
            }
            var kind = RunSquads.Here(out string level);
            uint here = Facility.Run.GetCurrentLevel().GetLevel().layoutMods.OfType<LevelLayoutModifierTrappedNPC>().Aggregate(0u, (all, m) => all | CampaignTravel.RoomBit(RaidMode.FlagOf(m)));
            if (rescueStep == 2)
            {
                uint found = Present.All<TrappedNPC>().Aggregate(0u, (all, n) => all | FacilityDoors.BitOf(n));
                RaidNeed(CensusTrial.On || found == here, $"{level} has shopkeepers {found} and should have {here}");
                RaidPass($"found shopkeepers {found} in {level}");
                rescueStep = 3;
                rescueAt = now + 500;
                if (guest) return;
                RaidNeed(RunSquads.Bots.Count == (kind == null ? 0 : 1) && (kind == null || RunSquads.Bots[0].Squad == kind), "the squad is wrong");
                if (kind == null) return;
                var bots = RunSquads.Bots[0];
                RaidPass($"has {bots.Members.Count} {bots.Squad} in {level}: {bots.State}");
                var spot = bots.Members[0].Body.transform.position;
                for (int i = 0; i < 24; i++)
                    if (NavMesh.SamplePosition(spot + Quaternion.Euler(0, i * 15, 0) * Vector3.forward * (24 - i / 2), out var floor, 1.5f, NavMesh.AllAreas))
                    { player.Teleport(floor.position + Vector3.up * .05f, Vector3.ProjectOnPlane(spot - floor.position, Vector3.up)); break; }
                return;
            }
            if (rescueStep == 3)
            {
                if (guest)
                {
                    if (kind != null && !enemies.Bots.Any(b => b.BotKind == (int)kind)) { RaidNeed(now < rescueAt + 30000, "the guest sees no squad in " + level); return; }
                    RaidPass($"sees the squad in {level}");
                }
                else foreach (uint bit in new[] { 1u, 2u, 4u, 8u, 16u }) if ((here & bit) != 0) RaidNeed(campaign.Doors.TrialFree(bit), "nobody to free: " + bit);
                rescueStep = 4;
                rescueAt = now + 500;
            }
            else if (rescueStep == 4)
            {
                if (guest && !CensusTrial.On && (Kept() & here) != here) { RaidNeed(now < rescueAt + 20000, $"the own save has {Kept()} and misses {here}"); return; }
                if (guest) RaidPass($"has shopkeepers {Kept()} in the own save after {level}");
                rescueStep = 5;
                rescueAt = now + 6000;
            }
            else if (rescueStep == 5)
            {
                if (session.StageNumber < 4)
                {
                    if (guest) return;
                    foreach (var squad in RunSquads.Bots) Debug.Log("[Bots] " + squad.State);
                    StandAt(campaign.TrialNext);
                    rescueStep = 7;
                    rescueAt = now + 2000;
                    return;
                }
                RaidNeed(StillLocked() == 0, $"{StillLocked()} were never rescued");
                RaidPass("went through all levels with everybody rescued");
                rescueStep = 6;
                rescueAt = now + (guest ? 0 : 6000);
            }
            else if (rescueStep == 7) { campaign.TrialNext.GrindPlayer(); rescueAt = now + 8000; }
            else FinishAloneTrial();
        }

        // The guest leaves, the host closes the room and plays a level without one.
        private void UpdateSoloTrial(long now)
        {
            if (rescueStep == 9 || rescueStep == 0 && (session == null || session.CampaignSeed.HasValue || !session.HasPage || session.Tracks.Count != 1 && rescueAt == 0)) return;
            if (rescueStep == 0)
            {
                if (rescueAt == 0) rescueAt = now + (guest ? 6000 : 20000);
                if (now < rescueAt) return;
                if (guest) { rescueStep = 9; RaidPass("left"); FinishAloneTrial(); return; }
                PrepareRescues();
                foreach (var flag in Rescues.Flags) FlagManager.SetFlagValue(flag, 1, true);
                ownStep = 5;
                StopSession();
                rescueStep = 2;
                rescueAt = now + 5000;
                return;
            }
            if (now < rescueAt) return;
            var one = Singleton<Player>.I;
            if (rescueStep == 2) { CampaignTravel.StartSoloTrial(); rescueStep = 3; rescueAt = now + 15000; }
            else if (rescueStep == 3)
            {
                RaidNeed(now < rescueAt + 120000, "no squad without a room");
                if (!squadLevel || squadLevel.State != Facility.GameState.Playing || RunSquads.Bots.Count == 0) return;
                RaidNeed(session == null, "a room is open");
                RunSquads.Here(out string level);
                uint found = Present.All<TrappedNPC>().Aggregate(0u, (all, n) => all | FacilityDoors.BitOf(n));
                RaidPass($"alone in {level} with shopkeepers {found} and {RunSquads.Bots[0].Members.Count} {RunSquads.Bots[0].Squad}");
                RaidNeed(found == 2, "the wrong shopkeepers");
                var spot = RunSquads.Bots[0].Members[0].Body.transform.position;
                for (int i = 0; i < 24; i++)
                    if (NavMesh.SamplePosition(spot + Quaternion.Euler(0, i * 15, 0) * Vector3.forward * (14 - i / 3), out var floor, 1.5f, NavMesh.AllAreas))
                    { one.Teleport(floor.position + Vector3.up * .05f, Vector3.ProjectOnPlane(spot - floor.position, Vector3.up)); break; }
                rescueStep = 4;
                rescueAt = now + 1000;
                soloHealth = one.CurrentHealth;
            }
            else if (rescueStep == 4)
            {
                RaidNeed(now < rescueAt + 60000, "they never hurt the player: " + RunSquads.Bots[0].State);
                if (one.CurrentHealth >= soloHealth) return;
                RaidPass($"was hurt by them, health {soloHealth} to {one.CurrentHealth}: {RunSquads.Bots[0].State}");
                rescueStep = 5;
                rescueAt = now + 5000;
            }
            else { rescueStep = 9; RaidPass("played a level without a room"); FinishAloneTrial(); }
        }
        private float soloHealth;

        private void RescueInRaid(long now, RaidMode raid)
        {
            uint asked = session.RoomEligibility & PoseSession.RoomEligibilityMask;
            uint here = raid.Captives.Aggregate(0u, (all, c) => all | CampaignTravel.RoomBit(RaidMode.FlagOf(c.From)));
            if (rescueStep == 1)
            {
                uint wanted = raid.Map.Mods.SelectMany(m => m.Mods).OfType<LevelLayoutModifierTrappedNPC>().Aggregate(0u, (all, m) => all | CampaignTravel.RoomBit(RaidMode.FlagOf(m)));
                RaidNeed(asked == 31 && here == wanted && here != 0, $"asked for {asked}, wanted {wanted}, has {here}");
                foreach (var (room, from) in raid.Captives)
                {
                    var npc = room.instance.GetComponentInChildren<TrappedNPC>();
                    RaidNeed(npc && room.entranceDoors.Any(d => d) && room.entranceDoors.Where(d => d).All(d => d.IsLocked), room.profile.name + " is not locked");
                    var way = new NavMeshPath();
                    var hall = room.entranceDoors.First(d => d).transform.position;
                    bool near = NavMesh.SamplePosition(hall, out var floor, 3, NavMesh.AllAreas) && NavMesh.SamplePosition(player.Head.position, out var mine, 3, NavMesh.AllAreas) &&
                        NavMesh.CalculatePath(mine.position, floor.position, NavMesh.AllAreas, way);
                    Debug.Log($"[Rescue] {room.profile.name} in {raid.Map.At(room.position)?.Name} way={(near ? way.status.ToString() : "none")}");
                }
                var cards = UnityEngine.Object.FindObjectsByType<SecCard>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                Debug.Log("[Rescue] Cards: " + string.Join(" ", cards.GroupBy(c => c.name.Replace("(Clone)", "") + "/" + string.Join(",", c.id.GetType().GetFields(HarmonyLib.AccessTools.all).Where(f => !f.IsStatic).Select(f => f.GetValue(c.id)))).Select(g => $"{g.Key}={g.Count()}")));
                RaidPass($"found shopkeepers {here} locked up in the raid");
                rescueStep = 2;
                rescueAt = now + 4000;
            }
            else if (now < rescueAt) return;
            else if (rescueStep == 2)
            {
                if (!guest) foreach (uint bit in new[] { 1u, 2u, 4u, 8u, 16u }) if ((here & bit) != 0) RaidNeed(campaign.Doors.TrialFree(bit), "nobody to free: " + bit);
                rescueStep = 3;
            }
            else if (rescueStep == 3)
            {
                if ((Kept() & here) != here) { RaidNeed(now < rescueAt + 20000, $"the own save has {Kept()} and misses {here}"); return; }
                RaidPass($"has shopkeepers {Kept()} in the own save after the raid");
                rescueStep = 4;
                rescueAt = now + (guest ? 0 : 15000);
            }
            else FinishAloneTrial();
        }
    }
}
