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
            public bool Bound, Restore, Departed;
            public void RestoreInteraction()
            {
                if (Restore && Talk) Talk.canInteract = true;
                Restore = false;
            }
        }

        private readonly System.Collections.Generic.List<Captive> captives = new();
        private uint confirmed, leaving;
        private static readonly System.Reflection.MethodInfo LeaveCaptive = AccessTools.Method(typeof(TrappedNPC),"LeaveThroughGrinder");
        private static readonly Type GrinderBehavior = typeof(TrappedNPC).Assembly.GetType("Footlong.AI.SosigBehaviorEnterGrinder",true);

        private static bool LiveSeller(SosigNPCSpawner spawner) =>
            spawner && spawner.Sosig && spawner.Sosig.body && spawner.Alive;

        internal static bool PermitDeparture(TrappedNPC __instance)
        {
            if (!CampaignTravel.GuestRescueStage(CaptiveFlag(__instance).GetAsset())) return true;
            // Both the conversation callback and the native distance timer can
            // request departure. Guests replay only the host's observed intent.
            if (active == null || !active.guest || !Freed(__instance)) return false;
            foreach (var entry in active.captives)
                if (entry.Actor == __instance && entry.Bound && (active.leaving & entry.Bit) != 0)
                {
                    var spawner = CaptiveSpawner(__instance);
                    return LiveSeller(spawner) && spawner.Sosig.brain && !spawner.Sosig.inGrinder;
                }
            return false;
        }

        internal static void ObserveDeparture(TrappedNPC __instance)
        {
            var doors = active;
            if (doors == null || doors.guest || !__instance || !Freed(__instance)) return;
            foreach (var entry in doors.captives)
            {
                if (!entry.Bound || entry.Actor != __instance) continue;
                var spawner = CaptiveSpawner(__instance);
                if (LiveSeller(spawner) && spawner.Sosig.brain && spawner.Sosig.brain.HasBehavior(GrinderBehavior))
                {
                    doors.confirmed |= entry.Bit;
                    doors.leaving |= entry.Bit;
                }
                return;
            }
        }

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
                    return active.ConfirmedRelease(entry.Bit) && LiveSeller(spawner);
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

        internal static uint BitOf(TrappedNPC npc) => CampaignTravel.RoomBit(CaptiveFlag(npc).RefId);
        // Host: as if somebody opened the door.
        internal bool TrialFree(uint bit)
        {
            var actor = captives.FirstOrDefault(c => c.Bit == bit)?.Actor;
            if (!actor) return false;
            FreeCaptive.Invoke(actor,null);
            return true;
        }

        private void FindCaptive()
        {
            if (session.Sandbox || (session.RoomEligibility & PoseSession.RoomEligibilityMask) == 0) return;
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
                    if (Freed(actor))
                    {
                        confirmed |= c.Bit;
                        var source = CaptiveSpawner(actor);
                        if (LiveSeller(source) && source.Sosig.brain && source.Sosig.brain.HasBehavior(GrinderBehavior))
                            leaving |= c.Bit;
                    }
                    continue;
                }
                if (!ConfirmedRelease(c.Bit)) continue;
                if (!Freed(actor) && actor.isActiveAndEnabled)
                {
                    var spawner = CaptiveSpawner(actor);
                    if (!LiveSeller(spawner)) continue;
                    FreeCaptive.Invoke(actor,null);
                    if (coldReplay && c.Bit == 1u && Freed(actor)) coldTransitions++;
                }
                if (!Freed(actor)) continue;
                c.RestoreInteraction();
                if (c.Departed || (leaving & c.Bit) == 0) continue;
                var seller = CaptiveSpawner(actor);
                if (!LiveSeller(seller) || !seller.Sosig.brain || seller.Sosig.inGrinder) continue;
                if (!seller.Sosig.brain.HasBehavior(GrinderBehavior))
                {
                    var prior = seller.Sosig;
                    LeaveCaptive.Invoke(actor,null);
                    if (coldReplay && c.Bit == 1u && ColdDeparture)
                    {
                        if (!LiveSeller(seller) || seller.Sosig != prior || !prior.brain ||
                            !prior.brain.HasBehavior(GrinderBehavior))
                            throw new InvalidOperationException("Cold rescue failed to start native departure.");
                        coldDepartures++;
                    }
                }
                c.Departed = seller.Sosig.brain.HasBehavior(GrinderBehavior);
            }
            return new CaptiveSnapshot(known,confirmed,leaving);
        }
    }
}
