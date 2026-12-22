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
        private const string TrialHoardingFlagId = "extref://footlong.base/FacilityFlag/FoundMerchant_3_HoardingMeat";
        private string hoardingTrialRole;
        private int trialHoardingFlag, hoardingTrialReads;
        private bool hoardingTrialChecked;

        private static FacilityFlagDef TrialHoardingFlag() => ContentLoadManager.GetAssetsOfType<FacilityFlagDef>()
            .Single(f => f && f.RefId.RefId == TrialHoardingFlagId);

        internal void PrepareHoardingTrial()
        {
            var role = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HOARDING_ROOM");
            if (string.IsNullOrEmpty(role)) return;
            string local = client ? "Guest" : "Host";
            if (!smoke || !FieldVendos.TrialProfile(local) || role is not ("guest" or "host" or "release") ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_SLOT") != "1" ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RESCUE_ROOM")) ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_STARTER_ROOM")) ||
                network.Sandbox || ShuffleAssembly == null || Transit.Requested || hoardingTrialRole != null ||
                !UnityEngine.Object.FindFirstObjectByType<HubManager>())
                throw new InvalidOperationException("Expected a fresh disposable shuffled Hub for the Hoarding Meat trial.");

            var flag = TrialHoardingFlag();
            if (FlagManager.GetFlagValue(flag) != 1)
                throw new InvalidOperationException("Hoarding Meat was already rescued in the trial profile.");
            hoardingTrialRole = role;
            if (role == "release" && (Rejoining != null ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SEED") is not ("313011249" or "313013883") ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OFFICE_ROOM")) ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN")) ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_CARD") == "1"))
                throw new InvalidOperationException("Hoarding release requires its own fresh seeded pair.");
            bool rescued = role != "release" && client == (role == "guest");
            if (rescued) FlagManager.SetFlagValue(flag,2);
            trialHoardingFlag = FlagManager.GetFlagValue(flag);
            if (trialHoardingFlag != (rescued ? 2 : 1))
                throw new InvalidOperationException("Wrong local Hoarding Meat state.");
            Debug.Log($"[Hoarding] Hub role={local} local={trialHoardingFlag}");
        }

        // Called at the real trapped-NPC modifier read. Does not supply the decision.
        private void ObserveHoardingRead(FacilityFlagDef flag,int effective)
        {
            if (hoardingTrialRole == null) return;
            int local = FlagManager.GetFlagValue(flag);
            bool eligible = (network.RoomEligibility & 16u) != 0;
            if (flag.RefId.RefId != TrialHoardingFlagId || ++hoardingTrialReads != 1 || currentStage != 0 ||
                local != trialHoardingFlag || eligible != (hoardingTrialRole is "guest" or "release") || effective != (eligible ? 1 : 2))
                throw new InvalidOperationException("Incorrect host decision during Hoarding Meat generation.");
            Debug.Log($"[Hoarding] Layout role={(client ? "Guest" : "Host")} local={local} eligible={eligible} effective={effective}");
        }

        private void CheckHoardingLayout()
        {
            if (hoardingTrialRole == null) return;
            const string stilts = "extref://footlong.base/FacilityLevel/FLevel_Bunker5_Stilts";
            const string profile = "extref://footlong.base/Room_Bunker_NPC_HoardingMeat";
            const string security = "extref://footlong.base/SecLock_L3";
            var role = client ? "Guest" : "Host";
            var run = Facility.Run;
            var level = run.GetCurrentLevel();
            var facility = Singleton<Facility>.I;
            bool eligible = hoardingTrialRole is "guest" or "release";
            if (!smoke || !FieldVendos.TrialProfile(role) || hoardingTrialChecked ||
                hoardingTrialReads != 1 || FlagManager.GetFlagValue(TrialHoardingFlag()) != trialHoardingFlag ||
                network.Sandbox || network.StageNumber != 0 || currentStage != 0 || !facility ||
                network.CampaignSeed != run.seed || level == null ||
                !((run.seed == 313011249 && level.seed == 1694457695) ||
                  (run.seed == 313013883 && level.seed == 1403771586)) ||
                level.level.RefId != stilts || ((network.RoomEligibility & 16u) != 0) != eligible ||
                trialHoardingFlag != (hoardingTrialRole != "release" && client == eligible ? 2 : 1))
                throw new InvalidOperationException($"Unexpected Hoarding Meat trial context role={role} seed={run.seed} level={level?.seed}.");

            var rooms = facility.levelGen.level.layout.rooms
                .Where(r => r.profile && r.profile.RefId.RefId == profile).ToArray();
            if (rooms.Length != (eligible ? 1 : 0))
                throw new InvalidOperationException($"Unexpected Hoarding Meat room count={rooms.Length} eligible={eligible}.");

            int locks = 0;
            string position = "none";
            if (eligible)
            {
                var room = rooms[0];
                if (!room.instance || !room.instance.gameObject.activeInHierarchy ||
                    !ReferenceEquals(room.instance.plan,room) || room.entranceDoors == null)
                    throw new InvalidOperationException("Missing live Hoarding Meat room instance.");
                var trapped = room.instance.GetComponentsInChildren<TrappedNPC>(true);
                var flag = AccessTools.FieldRefAccess<TrappedNPC,ExternalReference<FacilityFlagDef>>("flag");
                if (trapped.Length != 1 || !trapped[0].isActiveAndEnabled || flag(trapped[0]).RefId != TrialHoardingFlagId ||
                    !ReferenceEquals(AccessTools.Field(typeof(TrappedNPC),"room").GetValue(trapped[0]),room.instance))
                    throw new InvalidOperationException("Missing bound Hoarding Meat TrappedNPC.");
                var group = AccessTools.FieldRefAccess<Door,SecLockGroup>("secLocks");
                var definition = AccessTools.FieldRefAccess<SecLockGroup,ExternalReference<SecLockDef>>("secLockDef");
                foreach (var door in room.entranceDoors.Where(d => d).Distinct())
                {
                    var latch = group(door);
                    if (!door.IsLocked || !latch || definition(latch).RefId != security)
                        throw new InvalidOperationException("Hoarding Meat entrance is not secured by the L3 lock.");
                    locks++;
                }
                if (locks == 0) throw new InvalidOperationException("Hoarding Meat room has no entrance door.");
                if (hoardingTrialRole == "release")
                {
                    trappedForRelease = trapped[0];
                    releaseEntrances = room.entranceDoors;
                }
                position = FormattableString.Invariant($"{room.position.x},{room.position.y},{room.verticalPosition},{room.rotation}");
            }
            hoardingTrialChecked = true;
            Debug.Log($"[Hoarding] Generated role={role} local={trialHoardingFlag} rooms={rooms.Length} locks={locks} position={position}");
        }
    }
}
