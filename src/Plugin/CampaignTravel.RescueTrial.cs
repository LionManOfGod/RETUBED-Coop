using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignTravel
    {
        private TrappedNPC trappedForRelease;
        private Door[] releaseEntrances;

        // Inspect the generated plan before any door trial or guest cleanup.
        // The native layout modifier has already discarded its injectedRoom.
        private void CheckRescueLayout()
        {
            if (string.IsNullOrEmpty(rescuedRole)) return;
            const string warehouse = "extref://footlong.base/FLevel_Bunker3_Warehouses";
            const string profile = "extref://footlong.base/Room_Bunker_CannedMeat";
            const string security = "extref://footlong.base/SecLock_L1";
            var role = client ? "Guest" : "Host";
            var run = Facility.Run;
            var level = run.GetCurrentLevel();
            var facility = Singleton<Facility>.I;
            bool eligible = rescuedRole is "guest" or "release" or "mixed";
            int expectedSeed = run.seed switch
            {
                313005738 => 1630029881,
                313005872 => 165649523,
                _ => throw new InvalidOperationException("Unexpected rescue campaign seed.")
            };
            if (!smoke || !FieldVendos.TrialProfile(role) || (!eligible && rescuedRole != "host") ||
                rescueReads != 1 || FlagManager.GetFlagValue(RescueFlag()) != trialRescueFlag ||
                network.Sandbox || network.StageNumber != 0 || currentStage != 0 || !facility ||
                network.CampaignSeed != run.seed || level == null || level.seed != expectedSeed ||
                level.level.RefId != warehouse || network.RescueRoomEligible != eligible ||
                trialRescueFlag != (rescuedRole != "release" && client == eligible ? 2 : 1))
                throw new InvalidOperationException($"Unexpected rescue trial context role={role} seed={run.seed} level={level?.seed}.");

            var rooms = facility.levelGen.level.layout.rooms
                .Where(r => r.profile && r.profile.RefId.RefId == profile).ToArray();
            if (rooms.Length != (eligible ? 1 : 0))
                throw new InvalidOperationException($"Unexpected Canned Meat room count={rooms.Length} eligible={eligible}.");

            int locks = 0;
            string position = "none";
            if (eligible)
            {
                var room = rooms[0];
                if (!room.instance || !room.instance.gameObject.activeInHierarchy ||
                    !ReferenceEquals(room.instance.plan,room) || room.entranceDoors == null)
                    throw new InvalidOperationException("Missing live Canned Meat room instance.");
                var trapped = room.instance.GetComponentsInChildren<TrappedNPC>(true);
                if (trapped.Length != 1 || !trapped[0].isActiveAndEnabled ||
                    !ReferenceEquals(AccessTools.Field(typeof(TrappedNPC),"room").GetValue(trapped[0]),room.instance))
                    throw new InvalidOperationException("Missing live TrappedNPC in the Canned Meat room.");
                var group = AccessTools.FieldRefAccess<Door,SecLockGroup>("secLocks");
                var definition = AccessTools.FieldRefAccess<SecLockGroup,ExternalReference<SecLockDef>>("secLockDef");
                foreach (var door in room.entranceDoors.Where(d => d).Distinct())
                {
                    var latch = group(door);
                    if (!door.IsLocked || !latch || definition(latch).RefId != security)
                        throw new InvalidOperationException("Canned Meat room entrance is not secured by the L1 lock.");
                    locks++;
                }
                if (locks == 0) throw new InvalidOperationException("Canned Meat room has no entrance door.");
                if (rescuedRole is "release" or "mixed")
                {
                    trappedForRelease = trapped[0];
                    releaseEntrances = room.entranceDoors;
                }
                position = FormattableString.Invariant($"{room.position.x},{room.position.y},{room.verticalPosition},{room.rotation}");
            }
            Debug.Log($"[Rescue] Generated role={role} local={trialRescueFlag} rooms={rooms.Length} locks={locks} position={position}");
        }
    }
}
