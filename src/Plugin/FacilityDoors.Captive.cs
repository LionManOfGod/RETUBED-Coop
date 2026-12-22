using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class FacilityDoors
    {
        private static readonly AccessTools.FieldRef<TrappedNPC,ExternalReference<FacilityFlagDef>> CaptiveFlag =
            AccessTools.FieldRefAccess<TrappedNPC,ExternalReference<FacilityFlagDef>>("flag");
        private static readonly AccessTools.FieldRef<TrappedNPC,bool> Freed =
            AccessTools.FieldRefAccess<TrappedNPC,bool>("hasSetFree");
        private static readonly AccessTools.FieldRef<TrappedNPC,Door> CaptiveDoor =
            AccessTools.FieldRefAccess<TrappedNPC,Door>("door");
        private static readonly AccessTools.FieldRef<TrappedNPC,SosigNPCSpawner> CaptiveSpawner =
            AccessTools.FieldRefAccess<TrappedNPC,SosigNPCSpawner>("npcSpawner");
        private static readonly System.Reflection.MethodInfo FreeCaptive = AccessTools.Method(typeof(TrappedNPC),"SetFree");

        // Per facility, independent of any particular guest connection.
        private TrappedNPC captive;
        private SosigNPCConversationRuntime captiveTalk;
        private bool captiveBound, releaseConfirmed, restoreTalk;

        internal static bool PermitRelease(TrappedNPC __instance)
        {
            if (!CampaignTravel.GuestRescueStage(CaptiveFlag(__instance).GetAsset())) return true;
            return active != null && active.guest && active.captive == __instance &&
                active.captiveBound && active.releaseConfirmed;
        }

        private void FindCaptive()
        {
            if (session.Sandbox || !session.RescueRoomEligible ||
                Facility.Run.GetCurrentLevel().level.RefId != "extref://footlong.base/FLevel_Bunker3_Warehouses") return;
            var rooms = Singleton<Facility>.I.levelGen.level.layout.rooms
                .Where(r => r.profile && r.profile.RefId.RefId == "extref://footlong.base/Room_Bunker_CannedMeat").ToArray();
            if (rooms.Length != 1 || !rooms[0].instance) return;
            var matches = rooms[0].instance.GetComponentsInChildren<TrappedNPC>(true)
                .Where(n => CaptiveFlag(n).RefId == CampaignTravel.RescueFlagId).ToArray();
            if (matches.Length != 1) return;
            captive = matches[0];
            if (!guest) return;
            captiveTalk = AccessTools.FieldRefAccess<TrappedNPC,SosigNPCConversationRuntime>("conversation")(captive);
            if (captiveTalk && captiveTalk.canInteract)
            {
                restoreTalk = true;
                captiveTalk.canInteract = false;
            }
        }

        private void RestoreCaptiveTalk()
        {
            if (restoreTalk && captiveTalk) captiveTalk.canInteract = true;
            restoreTalk = false;
        }

        private bool? CaptiveState()
        {
            if (!guest && releaseConfirmed) return true;
            if (!captive) return null;
            if (!captiveBound)
            {
                var door = CaptiveDoor(captive);
                if (!door || !entries.Any(e => e.Door == door)) return null;
                captiveBound = true;
            }
            if (!guest)
            {
                releaseConfirmed = Freed(captive);
                return releaseConfirmed;
            }
            if (!releaseConfirmed) return null;
            var spawner = CaptiveSpawner(captive);
            if (!Freed(captive) && captive.isActiveAndEnabled && spawner && spawner.Alive)
            {
                FreeCaptive.Invoke(captive,null);
                if (coldReplay && Freed(captive)) coldTransitions++;
            }
            if (Freed(captive)) RestoreCaptiveTalk();
            return true;
        }
    }
}
