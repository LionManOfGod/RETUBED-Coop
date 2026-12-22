using System;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private readonly bool outfitLossTrial =
            Environment.GetEnvironmentVariable("RETUBED_COOP_SMOKE") == "1" &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_PAIR") == "1" &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_DISCONNECT") == "1" &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OUTFIT_LOSS") == "1";

        // Observe complete outfits at acceptance, before another packet in
        // the same frame can supersede the one displayed by the avatar.
        partial void TrialOutfitReceived(ulong id, Appearance look)
        {
            if (outfitLossTrial && Playing && (ThirdActor == 0 || ThirdActor == id))
                Debug.Log($"[OutfitLoss] received seq={look.Sequence[0]} stamp={look.EquipmentStamp} rightStack={look.RightStack} player={id}");
        }
    }
}
