using System;
using System.Collections.Generic;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        internal static bool BlockedGearTrial =>
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_BLOCK_GEAR") == "1";

        private readonly HashSet<uint> blockedOriginals = new();
        private readonly HashSet<uint> clearedOriginals = new();
        private int refusedBatches;
        private GameObject trialPrompt;
        private bool checkedBlockedGear;

        // The right-hand gun is the final slot in the preflight walk. Veto
        // it only after all earlier slots passed their real native checks.
        internal bool TrialPermitClear(uint token)
        {
            if (!BlockedGearTrial) return true;
            blockedOriginals.Add(token);
            if (!weaponOriginals.TryGetValue(token,out var item) || item != trialWeapon) return true;
            if (!swappedTrialMagazine || !trialWeapon || !originalTrialMagazine || !replacementTrialMagazine ||
                !rightHolster.IsHarnessing || !offlineLoot || !offlineLoot.IsInStorage ||
                originalTrialMagazine.RoundCount() != 3 || replacementTrialMagazine.RoundCount() != 1 ||
                clearedOriginals.Count != 0 || blockedOriginals.Count != 8)
                throw new InvalidOperationException("Incomplete magazine swap batch before gear retry.");
            MagazineSwapTrial(false);
            foreach (uint id in blockedOriginals)
            {
                if (id == token) continue;
                if (originals.TryGetValue(id,out var wear) && wear && wear.IsHarnessed &&
                    slots[(int)wear.wearable.Def.slot].GetMainStored() == wear) continue;
                if (weaponOriginals.TryGetValue(id,out var loot) && loot &&
                    loot.TryGetComponent<Storable>(out var stored) && stored.IsInStorage) continue;
                throw new InvalidOperationException($"Original {id} left storage before preflight passed.");
            }
            if (refusedBatches == 2) return true;
            refusedBatches++;
            Debug.Log($"[Disconnect] Refused intact gear batch {refusedBatches}.");
            return false;
        }

        internal void TrialCountClear(uint token)
        {
            if (BlockedGearTrial && (refusedBatches != 2 || !blockedOriginals.Contains(token) ||
                !clearedOriginals.Add(token)))
                throw new InvalidOperationException($"Early, unexpected or duplicate gear removal {token}.");
        }

        internal void ObserveBlockedTrial(bool waiting)
        {
            if (!BlockedGearTrial || !waiting || trialPrompt) return;
            trialPrompt = GameObject.Find("Co-op gear recovery");
            if (!trialPrompt || !trialPrompt.activeInHierarchy || !trialPrompt.GetComponent<Canvas>())
                throw new InvalidOperationException("Missing wrist prompt during blocked gear recovery.");
        }

        internal void VerifyBlockedTrial(bool waiting)
        {
            if (!BlockedGearTrial || checkedBlockedGear) return;
            if (waiting || !trialPrompt || trialPrompt.activeSelf || refusedBatches != 2 ||
                !clearedOriginals.SetEquals(blockedOriginals))
                throw new InvalidOperationException("Incomplete gear retry or wrist prompt still visible.");
            foreach (uint id in clearedOriginals)
                if (originals.ContainsKey(id) || weaponOriginals.ContainsKey(id))
                    throw new InvalidOperationException($"Transferred original {id} remains after retry.");
            checkedBlockedGear = true;
            Debug.Log("[Disconnect] PASS blocked gear twice, cleared each original once and hid wrist prompt.");
        }
    }
}
