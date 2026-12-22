using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Save;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignOrders
    {
        // This flag belongs to the disposable avatar profile, even when hosting.
        private const string Cosmetics = "extref://footlong.base/FacilityFlag/DefaultCosmeticsGranted";

        internal static FlagManager.FlagsSaveData LiveFlags()
        {
            var manager = Singleton<FlagManager>.I;
            if (!manager) throw new InvalidOperationException("Missing native campaign flag manager.");
            var location = manager.SaveDataLocation;
            return SaveManager.CurrentProfile.GetOrCreateComponent<FlagManager.FlagsSaveData>(
                location.Namespace,location.Name);
        }

        private static Dictionary<ExternalReference,int> CaptureFlags() =>
            HostMerchantFlags.Capture(LiveFlags().Flags.Where(p => p.Key.RefId != Cosmetics)
                .ToDictionary(p => p.Key,p => p.Value));

        private static void RestoreFlags(Dictionary<ExternalReference,int> saved)
        {
            if (saved == null) return; // Pre-flag checkpoint.
            var data = LiveFlags();
            // Applying a snapshot must not fire quest rewards or flag change events.
            foreach (var key in data.Flags.Keys.Where(k => k.RefId != Cosmetics && !HostMerchantFlags.Preserve(k)).ToArray())
                data.Flags.Remove(key);
            foreach (var pair in saved)
                if (pair.Key.RefId != Cosmetics && !HostMerchantFlags.Preserve(pair.Key)) data.Flags[pair.Key] = pair.Value;
            data.SetDirty();
        }

        // Run only on the first Hub of a disposable trial. Both processes
        // independently select the same locked asset before loading the slot.
        private static Action FlagTrial(string mode)
        {
            if (mode != "write" && mode != "read") return null;
            var level = ContentLoadManager.GetAssetsOfType<FacilityLevel>()
                .Where(x => x && !x.IsUnlocked()).OrderBy(x => x.RefId.RefId,StringComparer.Ordinal).FirstOrDefault();
            var loadout = level ? null : ContentLoadManager.GetAssetsOfType<FacilityLoadout>()
                .Where(x => x && !x.IsUnlocked()).OrderBy(x => x.RefId.RefId,StringComparer.Ordinal).First();
            var flag = level ? level.unlockFlag.GetAsset() : loadout.unlockFlag.GetAsset();
            bool Unlocked() => level ? level.IsUnlocked() : loadout.IsUnlocked();
            return () =>
            {
                if (mode == "write")
                {
                    if (Unlocked()) throw new InvalidDataException("Unexpected prior co-op unlock.");
                    FlagManager.SetFlagValue(flag,1);
                }
                if (!Unlocked()) throw new InvalidDataException("Missing host campaign unlock.");
                Debug.Log($"[Progress] PASS {mode} {flag.RefId} native unlock.");
            };
        }
    }
}
