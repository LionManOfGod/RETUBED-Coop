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
        internal const string TrialStarterFlagId = "extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat";
        private string starterTrialRole;
        private int trialStarterFlag, starterTrialReads;
        private bool starterTrialChecked;

        private static FacilityFlagDef TrialStarterFlag() => ContentLoadManager.GetAssetsOfType<FacilityFlagDef>()
            .Single(f => f && f.RefId.RefId == TrialStarterFlagId);

        internal void PrepareStarterTrial()
        {
            var role = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_STARTER_ROOM");
            if (string.IsNullOrEmpty(role)) return;
            string local = client ? "Guest" : "Host";
            if (!smoke || !FieldVendos.TrialProfile(local) || role is not ("guest" or "host" or "release") ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_SLOT") != "1" ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RESCUE_ROOM")) ||
                network.Sandbox || ShuffleAssembly == null || Transit.Requested || starterTrialRole != null ||
                !UnityEngine.Object.FindFirstObjectByType<HubManager>())
                throw new InvalidOperationException("Expected a fresh disposable shuffled Hub for the Starter Meat trial.");

            var flag = TrialStarterFlag();
            if (FlagManager.GetFlagValue(flag) != 1)
                throw new InvalidOperationException("Starter Meat was already rescued in the trial profile.");
            starterTrialRole = role;
            if (role == "release" && (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SEED") != "-2000510018" ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN")) ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_CARD") == "1"))
                throw new InvalidOperationException("Starter release requires its own fresh seeded pair.");
            bool rescued = role != "release" && client == (role == "guest");
            if (rescued) FlagManager.SetFlagValue(flag,2);
            trialStarterFlag = FlagManager.GetFlagValue(flag);
            if (trialStarterFlag != (rescued ? 2 : 1))
                throw new InvalidOperationException("Wrong local Starter Meat state.");
            Debug.Log($"[Starter] Hub role={local} local={trialStarterFlag}");
        }

        // Called at the real trapped-NPC modifier read. Does not supply the decision.
        private void ObserveStarterRead(FacilityFlagDef flag,int effective)
        {
            if (starterTrialRole == null) return;
            int local = FlagManager.GetFlagValue(flag);
            bool eligible = network.StarterRoomEligible;
            if (flag.RefId.RefId != TrialStarterFlagId || ++starterTrialReads != 1 || currentStage != 0 ||
                local != trialStarterFlag || eligible != (starterTrialRole is "guest" or "release") || effective != (eligible ? 1 : 2))
                throw new InvalidOperationException("Incorrect host decision during Starter Meat generation.");
            Debug.Log($"[Starter] Layout role={(client ? "Guest" : "Host")} local={local} eligible={eligible} effective={effective}");
        }

        private void CheckStarterLayout()
        {
            if (starterTrialRole == null) return;
            const string reach = "extref://footlong.base/FLevel_Bunker1_UpperReach";
            const string profile = "extref://footlong.base/Room_Bunker_NPC_StarterMeat";
            const string security = "extref://footlong.base/SecLock_L0";
            var role = client ? "Guest" : "Host";
            var run = Facility.Run;
            var level = run.GetCurrentLevel();
            var facility = Singleton<Facility>.I;
            bool eligible = starterTrialRole is "guest" or "release";
            if (!smoke || !FieldVendos.TrialProfile(role) || starterTrialChecked ||
                starterTrialReads != 1 || FlagManager.GetFlagValue(TrialStarterFlag()) != trialStarterFlag ||
                network.Sandbox || network.StageNumber != 0 || currentStage != 0 || !facility ||
                run.seed != -2000510018 || network.CampaignSeed != run.seed || level == null ||
                level.seed != 1662047190 || level.level.RefId != reach || network.StarterRoomEligible != eligible ||
                trialStarterFlag != (starterTrialRole != "release" && client == eligible ? 2 : 1))
                throw new InvalidOperationException($"Unexpected Starter Meat trial context role={role} seed={run.seed} level={level?.seed}.");

            var rooms = facility.levelGen.level.layout.rooms
                .Where(r => r.profile && r.profile.RefId.RefId == profile).ToArray();
            if (rooms.Length != (eligible ? 1 : 0))
                throw new InvalidOperationException($"Unexpected Starter Meat room count={rooms.Length} eligible={eligible}.");

            int locks = 0;
            string position = "none";
            if (eligible)
            {
                var room = rooms[0];
                if (!room.instance || !room.instance.gameObject.activeInHierarchy ||
                    !ReferenceEquals(room.instance.plan,room) || room.entranceDoors == null)
                    throw new InvalidOperationException("Missing live Starter Meat room instance.");
                var trapped = room.instance.GetComponentsInChildren<TrappedNPC>(true);
                var flag = AccessTools.FieldRefAccess<TrappedNPC,ExternalReference<FacilityFlagDef>>("flag");
                if (trapped.Length != 1 || !trapped[0].isActiveAndEnabled || flag(trapped[0]).RefId != TrialStarterFlagId ||
                    !ReferenceEquals(AccessTools.Field(typeof(TrappedNPC),"room").GetValue(trapped[0]),room.instance))
                    throw new InvalidOperationException("Missing bound Starter Meat TrappedNPC.");
                var group = AccessTools.FieldRefAccess<Door,SecLockGroup>("secLocks");
                var definition = AccessTools.FieldRefAccess<SecLockGroup,ExternalReference<SecLockDef>>("secLockDef");
                foreach (var door in room.entranceDoors.Where(d => d).Distinct())
                {
                    var latch = group(door);
                    if (!door.IsLocked || !latch || definition(latch).RefId != security)
                        throw new InvalidOperationException("Starter Meat entrance is not secured by the L0 lock.");
                    locks++;
                }
                if (locks == 0) throw new InvalidOperationException("Starter Meat room has no entrance door.");
                if (starterTrialRole == "release")
                {
                    trappedForRelease = trapped[0];
                    releaseEntrances = room.entranceDoors;
                }
                position = FormattableString.Invariant($"{room.position.x},{room.position.y},{room.verticalPosition},{room.rotation}");
            }
            starterTrialChecked = true;
            Debug.Log($"[Starter] Generated role={role} local={trialStarterFlag} rooms={rooms.Length} locks={locks} position={position}");
        }
    }
}
