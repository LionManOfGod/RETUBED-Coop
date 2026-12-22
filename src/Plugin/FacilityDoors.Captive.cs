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

        // Each captive has an independent slot. Offices may place two of them.
        private sealed class Captive
        {
            public uint Bit;
            public TrappedNPC Actor;
            public Door[] Entrances;
            public SosigNPCConversationRuntime Talk;
            public bool Bound, Restore;
            public void RestoreInteraction()
            {
                if (Restore && Talk) Talk.canInteract = true;
                Restore = false;
            }
        }

        private readonly System.Collections.Generic.List<Captive> captives = new();
        private uint confirmed;
        private TrappedNPC captive => captives.FirstOrDefault(c => c.Bit == 1u)?.Actor;
        private bool releaseConfirmed => ConfirmedRelease(1u);
        private bool ConfirmedRelease(uint bit) => (confirmed & bit) != 0;

        internal static bool PermitRelease(TrappedNPC __instance)
        {
            if (!CampaignTravel.GuestRescueStage(CaptiveFlag(__instance).GetAsset())) return true;
            if (active == null || !active.guest) return false;
            foreach (var entry in active.captives)
                if (entry.Actor == __instance && entry.Bound)
                {
                    var spawner = CaptiveSpawner(__instance);
                    return active.ConfirmedRelease(entry.Bit) && spawner && spawner.Alive;
                }
            return false;
        }

        private static uint ProfileBit(string id) => id switch
        {
            "extref://footlong.base/Room_Bunker_CannedMeat" => 1u,
            "extref://footlong.base/Room_Bunker_NPC_StarterMeat" => 2u,
            "extref://footlong.base/Room_Bunker_NPC_PocketMeat" => 4u,
            "extref://footlong.base/Room_Bunker_NPC_FashionMeat" => 8u,
            "extref://footlong.base/Room_Bunker_NPC_HoardingMeat" => 16u,
            _ => 0u
        };

        private void FindCaptive()
        {
            if (session.Sandbox || session.RoomEligibility == 0) return;
            var rooms = Singleton<Facility>.I.levelGen.level.layout.rooms;
            var talk = AccessTools.FieldRefAccess<TrappedNPC,SosigNPCConversationRuntime>("conversation");
            foreach (var room in rooms)
            {
                uint bit = room.profile ? ProfileBit(room.profile.RefId.RefId) : 0u;
                if ((bit & session.RoomEligibility) == 0 || !room.instance || room.entranceDoors == null) continue;
                var matches = room.instance.GetComponentsInChildren<TrappedNPC>(true)
                    .Where(n => CampaignTravel.RoomBit(CaptiveFlag(n).RefId) == bit).ToArray();
                if (matches.Length != 1 || captives.Any(c => c.Bit == bit))
                    throw new InvalidOperationException("Ambiguous captive in " + room.profile.RefId.RefId);
                var actor = matches[0];
                captives.Add(new Captive { Bit=bit, Actor=actor, Entrances=room.entranceDoors, Talk=talk(actor) });
            }
            if (!guest) return;
            foreach (var c in captives)
                if (c.Talk && c.Talk.canInteract)
                {
                    c.Restore = true;
                    c.Talk.canInteract = false;
                }
        }

        private void RestoreCaptiveTalk()
        {
            foreach (var c in captives) c.RestoreInteraction();
        }

        private CaptiveSnapshot CaptiveState()
        {
            // Retain the host decision even after the native actor leaves.
            uint known = confirmed;
            foreach (var c in captives)
            {
                var actor = c.Actor;
                if (!actor) continue;
                if (!c.Bound)
                {
                    var door = CaptiveDoor(actor);
                    if (!door || !c.Entrances.Contains(door) || !entries.Any(e => e.Door == door)) continue;
                    c.Bound = true;
                }
                known |= c.Bit;
                if (!guest)
                {
                    if (Freed(actor)) confirmed |= c.Bit;
                    continue;
                }
                if (!ConfirmedRelease(c.Bit)) continue;
                if (!Freed(actor) && actor.isActiveAndEnabled)
                {
                    var spawner = CaptiveSpawner(actor);
                    if (!spawner || !spawner.Alive) continue;
                    FreeCaptive.Invoke(actor,null);
                    if (coldReplay && c.Bit == 1u && Freed(actor)) coldTransitions++;
                }
                if (Freed(actor)) c.RestoreInteraction();
            }
            return new CaptiveSnapshot(known,confirmed);
        }
    }
}
