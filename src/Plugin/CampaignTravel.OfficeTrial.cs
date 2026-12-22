using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignTravel
    {
        private sealed class OfficeMerchant
        {
            internal readonly string Name, FlagId, Profile;
            internal readonly uint Bit;
            internal readonly FacilityFlagDef Flag;
            internal readonly bool Eligible;
            internal readonly int Local;

            internal OfficeMerchant(string name, int number, bool eligible, bool guest, bool release)
            {
                Name = name;
                FlagId = $"extref://footlong.base/FacilityFlag/FoundMerchant_{number}_{name}Meat";
                Profile = $"extref://footlong.base/Room_Bunker_NPC_{name}Meat";
                Bit = 1u << (number+1);
                Flag = ContentLoadManager.GetAssetsOfType<FacilityFlagDef>()
                    .Single(f => f && f.RefId.RefId == FlagId);
                Eligible = eligible;
                Local = !release && guest == eligible ? 2 : 1;
            }
        }

        private OfficeMerchant[] officeMerchants;
        private int officeReads, officeSeed;
        private bool officeChecked;
        private uint officeReleaseBit;
        private FacilityFlagDef officeReleaseFlag;
        private string OfficeRole => client ? "Guest" : "Host";

        internal void PrepareOfficeTrial()
        {
            string mode = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OFFICE_ROOM");
            string target = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OFFICE_RELEASE");
            bool release = !string.IsNullOrEmpty(target);
            if (string.IsNullOrEmpty(mode) && !release) return;
            if (release && (mode != "both" || target is not ("fashion" or "pocket") ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN")) ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HOARDING_ROOM")) ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_CARD") == "1"))
                throw new InvalidOperationException("Expected a dedicated dual Offices release trial.");
            officeReleaseBit = release ? (target == "fashion" ? 8u : 4u) : 0u;
            if (!smoke || !FieldVendos.TrialProfile(OfficeRole) || officeMerchants != null ||
                mode is not ("both" or "fashion" or "pocket" or "none") ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_SLOT") != "1" ||
                !int.TryParse(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SEED"),out officeSeed) ||
                officeSeed is not (313006320 or 313008731) || network.Sandbox || ShuffleAssembly == null ||
                Transit.Requested || Rejoining != null || !UnityEngine.Object.FindFirstObjectByType<HubManager>() ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RESCUE_ROOM")) ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_STARTER_ROOM")))
                throw new InvalidOperationException("Expected a fresh disposable shuffled Hub for the Offices trial.");

            // Offices modifier order is Fashion then Pocket. Merchant numbers are reversed.
            officeMerchants = new[] {
                new OfficeMerchant("Fashion",2,mode is "both" or "fashion",client,release),
                new OfficeMerchant("Pocket",1,mode is "both" or "pocket",client,release)
            };
            if (officeMerchants.Any(m => FlagManager.GetFlagValue(m.Flag) != 1))
                throw new InvalidOperationException("A trial merchant was already rescued.");
            foreach (var m in officeMerchants)
                if (m.Local == 2) FlagManager.SetFlagValue(m.Flag,2);
            if (officeMerchants.Any(m => FlagManager.GetFlagValue(m.Flag) != m.Local))
                throw new InvalidOperationException("Unexpected local Offices trial flags.");
            Debug.Log($"[Office] Hub role={OfficeRole} fashion={officeMerchants[0].Local} pocket={officeMerchants[1].Local}");
        }

        // Observe the actual redirected modifier read without supplying its result.
        private void ObserveOfficeRead(FacilityFlagDef flag,int effective)
        {
            if (officeMerchants == null) return;
            var m = officeMerchants.SingleOrDefault(x => x.FlagId == flag.RefId.RefId);
            if (m == null) return;
            int local = FlagManager.GetFlagValue(flag);
            bool eligible = (network.RoomEligibility & m.Bit) != 0;
            if (officeReads >= officeMerchants.Length || officeMerchants[officeReads] != m ||
                currentStage != 0 || network.StageNumber != 0 || local != m.Local ||
                eligible != m.Eligible || effective != (eligible ? 1 : 2))
                throw new InvalidOperationException($"Incorrect {m.Name} modifier read at ordinal {officeReads}.");
            officeReads++;
            Debug.Log($"[Office] Layout role={OfficeRole} merchant={m.Name} local={local} eligible={eligible} effective={effective}");
        }

        private void CheckOfficeLayout()
        {
            if (officeMerchants == null) return;
            var run = Facility.Run;
            var level = run.GetCurrentLevel();
            var facility = Singleton<Facility>.I;
            var order = ShuffleOrder(run);
            if (!smoke || !FieldVendos.TrialProfile(OfficeRole) || officeChecked ||
                officeReads != officeMerchants.Length || !facility || currentStage != 0 ||
                network.StageNumber != 0 || network.Sandbox || run.seed != officeSeed ||
                network.CampaignSeed != officeSeed || level == null ||
                level.level.RefId != "extref://footlong.base/FLevel_Bunker2_Offices" ||
                level.seed != (officeSeed == 313006320 ? 1135325750 : 2063655034) ||
                order == null || !order.SequenceEqual(new[] {1,0,4,2,3,5}))
                throw new InvalidOperationException($"Unexpected Offices trial context role={OfficeRole} seed={run.seed} level={level?.seed}.");

            var plans = facility.levelGen.level.layout.rooms;
            var used = new HashSet<Door>();
            var flag = AccessTools.FieldRefAccess<TrappedNPC,ExternalReference<FacilityFlagDef>>("flag");
            var group = AccessTools.FieldRefAccess<Door,SecLockGroup>("secLocks");
            var definition = AccessTools.FieldRefAccess<SecLockGroup,ExternalReference<SecLockDef>>("secLockDef");
            var actors = plans.Where(r => r.instance).SelectMany(r =>
                r.instance.GetComponentsInChildren<TrappedNPC>(true)).Distinct().ToArray();
            foreach (var m in officeMerchants)
            {
                var rooms = plans.Where(r => r.profile && r.profile.RefId.RefId == m.Profile).ToArray();
                var matches = actors.Where(n => n && flag(n).RefId == m.FlagId).ToArray();
                int local = FlagManager.GetFlagValue(m.Flag);
                if (local != m.Local || ((network.RoomEligibility & m.Bit) != 0) != m.Eligible ||
                    rooms.Length != (m.Eligible ? 1 : 0) || matches.Length != rooms.Length)
                    throw new InvalidOperationException($"Unexpected {m.Name} rooms={rooms.Length} actors={matches.Length} local={local}.");

                int locks = 0;
                string position = "none";
                if (m.Eligible)
                {
                    var room = rooms[0];
                    if (!room.instance || !room.instance.gameObject.activeInHierarchy ||
                        !ReferenceEquals(room.instance.plan,room) || room.entranceDoors == null ||
                        !matches[0].isActiveAndEnabled ||
                        !ReferenceEquals(AccessTools.Field(typeof(TrappedNPC),"room").GetValue(matches[0]),room.instance))
                        throw new InvalidOperationException($"Missing live bound {m.Name} captive.");
                    foreach (var door in room.entranceDoors.Where(d => d).Distinct())
                    {
                        var latch = group(door);
                        if (!used.Add(door) || !door.IsLocked || !latch ||
                            definition(latch).RefId != "extref://footlong.base/SecLock_L0")
                            throw new InvalidOperationException($"Missing independent L0 lock for {m.Name}.");
                        locks++;
                    }
                    if (locks == 0) throw new InvalidOperationException($"No live {m.Name} entrance.");
                    if (officeReleaseBit == m.Bit)
                    {
                        officeReleaseFlag = m.Flag;
                        trappedForRelease = matches[0];
                        releaseEntrances = room.entranceDoors;
                    }
                    position = FormattableString.Invariant($"{room.position.x},{room.position.y},{room.verticalPosition},{room.rotation}");
                }
                Debug.Log($"[Office] Generated role={OfficeRole} merchant={m.Name} local={local} rooms={rooms.Length} locks={locks} position={position}");
            }
            officeChecked = true;
        }
    }
}
