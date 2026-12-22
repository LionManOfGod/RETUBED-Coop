using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignTravel
    {
        internal const string RescueFlagId = "extref://footlong.base/FacilityFlag/CannedMeat";

        private string rescuedRole;
        private int trialRescueFlag;
        private int rescueReads;

        internal void PrepareRescueTrial()
        {
            var role = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RESCUE_ROOM");
            if (string.IsNullOrEmpty(role)) return;
            string local = client ? "Guest" : "Host";
            var hub = UnityEngine.Object.FindFirstObjectByType<HubManager>();
            if (!smoke || !FieldVendos.TrialProfile(local) || role is not ("guest" or "host" or "release") ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_SLOT") != "1" ||
                network.Sandbox || ShuffleAssembly == null || Transit.Requested || !hub ||
                CampaignOrders.CannedMeatVisible(hub) || !CaptureRescueEligibility())
                throw new InvalidOperationException("Expected a fresh disposable shuffled Hub for the rescue trial.");
            rescuedRole = role;
            bool rescued = role != "release" && client == (role == "guest");
            if (rescued) CampaignOrders.SeedRescueTrial(hub,client);
            trialRescueFlag = FlagManager.GetFlagValue(RescueFlag());
            if (trialRescueFlag != (rescued ? 2 : 1)) throw new InvalidOperationException("Wrong local rescue state.");
            Debug.Log($"[Rescue] Hub role={local} local={trialRescueFlag}");
        }

        private void PatchRescueRoom()
        {
            // ModifyLayout returns an Awaitable. Only its generated MoveNext
            // reads the flag, before the native seeded roll and placement.
            var state = AccessTools.Inner(typeof(LevelLayoutModifierTrappedNPC),"CG_ModifyLayout_d__7")
                ?? throw new MissingMemberException("Missing trapped NPC layout state machine.");
            patch.Patch(AccessTools.Method(state,"MoveNext"),
                transpiler:new HarmonyMethod(typeof(CampaignTravel),nameof(RescueLayoutRead)));
            if (client)
            {
                var permit = new HarmonyMethod(typeof(FacilityDoors),nameof(FacilityDoors.PermitRelease));
                patch.Patch(AccessTools.Method(typeof(TrappedNPC),"SetFree"),prefix:permit,
                    transpiler:new HarmonyMethod(typeof(CampaignTravel),nameof(RescueGuestWrite)));
                patch.Patch(AccessTools.Method(typeof(TrappedNPC),"ConversationEnded"),prefix:permit);
            }
            else network.CaptureRescueRoom = () =>
                network.RecoveryStage > 0 && network.StageNumber == network.RecoveryStage &&
                Transit?.ResumeStage == network.StageNumber && Transit.SavedRescueRoomEligible is bool saved
                    ? saved : CaptureRescueEligibility();
        }

        private static FacilityFlagDef RescueFlag() => ContentLoadManager.GetAssetsOfType<FacilityFlagDef>()
            .Single(f => f && f.RefId.RefId == RescueFlagId);

        private static bool CaptureRescueEligibility() => FlagManager.GetFlagValue(RescueFlag()) == 1;

        private static bool InRescueStage(FacilityFlagDef flag) =>
            active != null && active.network.CampaignSeed.HasValue && !active.network.Sandbox &&
            flag && flag.RefId.RefId == RescueFlagId;

        internal static bool GuestRescueStage(FacilityFlagDef flag) =>
            InRescueStage(flag) && active.client && active.network.RescueRoomEligible &&
            Facility.Run?.GetCurrentLevel()?.level.RefId == "extref://footlong.base/FLevel_Bunker3_Warehouses";

        private static int ReadRescueFlag(FacilityFlagDef flag)
        {
            // An already-opened room must still regenerate for cold rejoin.
            // Only eligibility is frozen. Campaign progress, placement, late
            // locks and cleanup continue to use the game's normal branches.
            if (!InRescueStage(flag)) return FlagManager.GetFlagValue(flag);
            bool eligible = active.network.RescueRoomEligible;
            int effective = eligible ? 1 : 2;
            if (active.rescuedRole != null)
            {
                int local = FlagManager.GetFlagValue(flag);
                if (++active.rescueReads != 1 || active.currentStage != 0 || local != active.trialRescueFlag ||
                    eligible != (active.rescuedRole is "guest" or "release"))
                    throw new InvalidOperationException("Incorrect host decision during rescue room generation.");
                Debug.Log($"[Rescue] Layout role={(active.client ? "Guest" : "Host")} local={local} eligible={eligible} effective={effective}");
            }
            return effective;
        }

        private static void WriteRescueFlag(FacilityFlagDef flag,int value,bool option)
        {
            // Keep hasSetFree and the native departure coroutine on the guest.
            if (InRescueStage(flag) && active.client) return;
            FlagManager.SetFlagValue(flag,value,option);
        }

        private static IEnumerable<CodeInstruction> RescueLayoutRead(IEnumerable<CodeInstruction> code) =>
            RedirectRescueCall(code,nameof(FlagManager.GetFlagValue),nameof(ReadRescueFlag));

        private static IEnumerable<CodeInstruction> RescueGuestWrite(IEnumerable<CodeInstruction> code) =>
            RedirectRescueCall(code,nameof(FlagManager.SetFlagValue),nameof(WriteRescueFlag));

        private static IEnumerable<CodeInstruction> RedirectRescueCall(
            IEnumerable<CodeInstruction> code,string method,string replacement)
        {
            var target = AccessTools.Method(typeof(FlagManager),method);
            var redirect = AccessTools.Method(typeof(CampaignTravel),replacement);
            int count = 0;
            foreach (var instruction in code)
            {
                if (instruction.Calls(target))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = redirect;
                    count++;
                }
                yield return instruction;
            }
            if (count != 1) throw new InvalidOperationException("Unexpected trapped NPC call to " + method);
        }
    }
}
