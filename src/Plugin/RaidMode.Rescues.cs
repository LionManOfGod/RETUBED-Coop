using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.PCG;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Shopkeepers that somebody in the raid has not rescued yet. Each one is locked up in the
    // part of the map that comes from the facility where the campaign keeps them.
    internal sealed partial class RaidMode
    {
        private static readonly AccessTools.FieldRef<LevelLayoutModifierTrappedNPC, ExternalReference<FacilityFlagDef>> captiveFlag =
            AccessTools.FieldRefAccess<LevelLayoutModifierTrappedNPC, ExternalReference<FacilityFlagDef>>("flag");
        private static readonly AccessTools.FieldRef<LevelLayoutModifierTrappedNPC, ExternalReference<RoomProfile>> captiveRoom =
            AccessTools.FieldRefAccess<LevelLayoutModifierTrappedNPC, ExternalReference<RoomProfile>>("room");
        private static readonly AccessTools.FieldRef<LevelLayoutModifierTrappedNPC, ExternalReference<SecLockDef>> captiveLock =
            AccessTools.FieldRefAccess<LevelLayoutModifierTrappedNPC, ExternalReference<SecLockDef>>("roomDoorLock");
        internal static string FlagOf(LevelLayoutModifierTrappedNPC mod) => captiveFlag(mod).RefId;
        internal readonly List<(RoomPlan Room, LevelLayoutModifierTrappedNPC From)> Captives = new List<(RoomPlan, LevelLayoutModifierTrappedNPC)>();
        private bool IsCaptive(RoomPlan room) => Captives.Any(c => c.Room == room);

        // Everybody has the same list of who is missing, so the map is the same for all.
        private void PlaceCaptives(LevelLayout whole, int seed)
        {
            Captives.Clear();
            var random = new System.Random(unchecked(seed ^ 0x4e504353));
            foreach (var (level, mods) in map.Mods)
                foreach (var mod in mods.OfType<LevelLayoutModifierTrappedNPC>())
                {
                    if ((session.RoomEligibility & CampaignTravel.RoomBit(captiveFlag(mod).RefId)) == 0) continue;
                    var profile = captiveRoom(mod).GetAsset();
                    var room = PlaceCaptive(whole, level, profile, random);
                    if (room == null) { Debug.LogWarning($"[Raid] No space for {profile.name} in {level.displayName}."); continue; }
                    whole.rooms.Add(room);
                    Captives.Add((room, mod));
                    Debug.Log($"[Raid] {profile.name} is in {map.At(room.position)?.Name ?? level.displayName} at {room.position}.");
                }
        }

        private RoomPlan PlaceCaptive(LevelLayout whole, FacilityLevel level, RoomProfile profile, System.Random random)
        {
            foreach (var part in map.Parts.Where(p => p.Level == level).OrderBy(_ => random.Next()).ToArray())
                foreach (var layer in whole.layers.Where(l => part.Plan.layers.Any(p => p.verticalPosition == l.verticalPosition)).OrderBy(_ => random.Next()).ToArray())
                {
                    var halls = layer.grid.AllCoords().Where(c => layer.grid.ReadCell(c).value == GridValue.Hallway && map.At(c) == part).ToList();
                    // One way in, so there is one door to lock.
                    if (halls.Count > 0 && LevelLayoutUtils.TryPlaceSideRoom(halls, whole, layer, profile, false, random.Next(), out var room)) return room;
                }
            return null;
        }

        // The rooms stand, and nobody has looked for the doors yet.
        private void LockCaptives()
        {
            if (Captives.Count == 0) return;
            var every = UnityEngine.Object.FindObjectsByType<Door>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var (room, from) in Captives)
            {
                room.entranceDoors ??= new Door[room.profile.entrances.Length];
                foreach (var entrance in room.profile.entrances)
                    if (Shared(every, room, entrance) is { } door) room.entranceDoors[entrance.index] = door;
                var doors = room.entranceDoors.Where(d => d).ToArray();
                foreach (var door in doors) { door.SetSecLockDef(captiveLock(from)); door.SetCoinLockCost(null); door.SetLocked(true); }
                Debug.Log($"[Raid] {room.profile.name} has {doors.Length} doors, {doors.Count(d => d.IsLocked)} locked with {captiveLock(from).RefId}.");
            }
        }
    }
}
