using Footlong;
using Footlong.Save;
using Footlong.Serialization;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class RangeScores
    {
        private uint kitSerial, courseKit;

        // Setup schedules GiveKit several frames later. Advertise only a completed
        // fixed-kit call on the current course, never a skipped Harmony prefix.
        private static void KitIssued(PracticalShootingChallenge __instance, bool __runOriginal, int ____ipsecMode)
        {
            var r = active;
            if (!__runOriginal || r == null || r.guest || r.course != __instance || ____ipsecMode != 1) return;
            var kits = __instance.challengeDefinition.kitDef;
            if (kits == null || kits.Length == 0 || !kits[0]) return;
            if (++r.kitSerial == 0) r.kitSerial++;
            r.courseKit = r.kitSerial;
            r.nextTargets = 0;
        }

        // The native restore functions clear even slots absent from the kit.
        // Never call them over existing equipment or a tethered item.
        private static bool EmptyLoadout(Player player)
        {
            if (player.LeftInteractionHand.IsHoldingSomething || player.RightInteractionHand.IsHoldingSomething)
                return false;
            foreach (var slot in player.wearableSlots.NonCosmeticSlots())
                if (slot.Occupied || slot.Harnessed) return false;
            foreach (var pocket in player.pockets.AllPockets())
                if (pocket.Occupied || pocket.Harnessed) return false;
            return true;
        }

        private void ReceiveKit(uint grant)
        {
            if (kitSerial != 0 && unchecked((int)(grant - kitSerial)) <= 0) return;
            if (moving || arrived != session.BayRevision || Arriving()) return;
            var player = Singleton<Player>.I;
            if (!player || !player.LeftInteractionHand || !player.RightInteractionHand) return;
            // Consume before restoration. A partial restore or declined grant must
            // never reissue when the player empties a slot during the round.
            kitSerial = grant;
            try
            {
                var kits = course.challengeDefinition.kitDef;
                if (kits == null || kits.Length == 0 || !kits[0] || !EmptyLoadout(player))
                {
                    Debug.LogWarning($"[Sandbox] Skipped fixed kit {grant}: missing local kit or occupied loadout.");
                    return;
                }
                // Use only this install's course asset. Skip the health and status
                // changes made by Player.GiveKit when restoring a whole save.
                var state = JsonConvert.DeserializeObject<SavedPlayerState>(
                    CompressionUtils.ReadCompressedBytes(kits[0].compressedPlayerState));
                if (state?.Wearables == null || state.Pockets == null) return;
                player.RestoreWearables(state.Wearables);
                player.RestorePockets(state.Pockets);
                player.RestoreHolding(Footlong.Input.XRHand.Left, state.HoldingInHandLeft);
                player.RestoreHolding(Footlong.Input.XRHand.Right, state.HoldingInHandRight);
                Debug.Log($"[Sandbox] Applied guest fixed kit {grant} for course {courseId}.");
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[Sandbox] Guest fixed kit {grant} failed: {e.Message}");
            }
        }
    }
}
