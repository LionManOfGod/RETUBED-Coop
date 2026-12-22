using System;
using System.IO;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private long nextGuestFailureCheck;

        internal void CheckTrialGuestFailure(long now)
        {
            if (!smoke || !pair || now < nextGuestFailureCheck) return;
            nextGuestFailureCheck = now + 500;
            if (!Guid.TryParseExact(Environment.GetEnvironmentVariable(
                "RETUBED_COOP_TRIAL_GUEST_NONCE"), "N", out var nonce) || nonce == Guid.Empty) return;
            if (guest)
            {
                if (shopTrial && shopReader && File.Exists(Path.Combine(profileFolder, "host-failed." + nonce.ToString("N"))))
                    throw new InvalidOperationException("Shop host failed. Check the host player log.");
                if (RejoinTrial == "read" && rejoinedAt != 0 && now - rejoinedAt > (TradeExtract ? 35000 : 8000))
                    throw new TimeoutException("TradePark reader could not finish after reconnect.");
                return;
            }
            if ((TradePark || shopTrial) && File.Exists(Path.Combine(profileFolder, "guest-failed." + nonce.ToString("N"))))
            {
                string trial = shopTrial ? "Shop" : "TradePark";
                throw new InvalidOperationException($"{trial} guest failed. Check the guest job and player log.");
            }
        }
    }
}
