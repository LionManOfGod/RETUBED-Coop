using System;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        private bool RetryCartridgeTrial => ForeignTrial &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RETRY_CARTRIDGE") == "1";
        private PoseSession retryCartridgeSession;
        private bool completedCartridgeRetry;

        // The host initiates both real offers. The shim observes the exact
        // same anchor and token, without calling Pump or fabricating a packet.
        private void ArmCartridgeRetry()
        {
            var session = retryCartridgeSession;
            var apply = session?.RemoveWearable;
            var offered = HarmonyLib.AccessTools.Field(typeof(PoseSession),"offeredAnchor");
            if (!PrimerTrialEnabled("Guest") || session == null || apply == null || offered == null)
                throw new InvalidOperationException("No native cartridge retry observation point.");
            // Exercise a previously indexed private spare that the host
            // never accepted. Out-of-callback preflight must now defer.
            var spare = replacementTrialMagazine.GetComponent<Footlong.Interactable>();
            uint spareToken = ItemToken(spare);
            if (spareToken == 0 || spareToken == foreignToken || foreignProbe(foreignToken,foreignSequence) ||
                foreignWitness.Used)
                throw new InvalidOperationException("Indexed spare requires a current transfer batch.");
            CheckForeignContents();
            uint anchor = 0, sequence = 0;
            int attempts = 0, failures = 0;
            session.RemoveWearable = (token,seq) =>
            {
                if (token != foreignToken) { apply(token,seq); return; }
                if (session.TransferredTogether(token,seq,spareToken) != false ||
                    !weaponOriginals.TryGetValue(spareToken,out var mapped) || !ReferenceEquals(mapped,spare))
                    throw new InvalidOperationException("Replacement must stay private on both offers.");
                if (!(offered.GetValue(session) is uint current))
                    throw new InvalidOperationException("Missing transfer anchor.");
                if (++attempts == 1)
                {
                    if (session.WaitingForGear || !foreignWitness.Covers(seq))
                        throw new InvalidOperationException("Unexpected initial cartridge transfer.");
                    anchor = current;
                    sequence = seq;
                    var holder = replacementTrialMagazine.RoundHolder;
                    void Interrupt()
                    {
                        if (!foreignWitness.Used || holder.RoundCount() != 3) return;
                        failures++;
                        throw new InvalidOperationException("Disposable post-removal observer.");
                    }
                    holder.OnContentsChanged += Interrupt;
                    try { apply(token,seq); }
                    catch (NativeGearPendingException)
                    {
                        if (failures != 1 || !foreignWitness.Interrupted || !foreignWitness.Removed ||
                            foreignWitness.AppliedAt != seq || !trialWeapon || !originalTrialMagazine ||
                            replacementTrialMagazine.currentMagazineWell)
                            throw new InvalidOperationException("Wrong point of cartridge interruption.");
                        CheckLocalCartridges(replacementTrialMagazine,replacementCartridges);
                        Debug.Log($"[CartridgeRetry] pending anchor={anchor} seq={sequence} token={token}");
                        throw;
                    }
                    finally { holder.OnContentsChanged -= Interrupt; }
                    throw new InvalidOperationException("No interruption during native cartridge removal.");
                }
                if (attempts != 2 || failures != 1 || !session.WaitingForGear ||
                    current != anchor || seq != sequence || !trialWeapon || !originalTrialMagazine)
                    throw new InvalidOperationException("Expected retry of the same incomplete transfer.");
                CheckLocalCartridges(replacementTrialMagazine,replacementCartridges);
                session.RemoveWearable = apply;
                apply(token,seq);
                CheckLocalCartridges(replacementTrialMagazine,replacementCartridges);
                completedCartridgeRetry = true;
                Debug.Log($"[CartridgeRetry] cleared anchor={current} seq={seq} token={token}");
            };
        }

        private void VerifyCartridgeRetry()
        {
            if (!completedCartridgeRetry || retryCartridgeSession == null || retryCartridgeSession.WaitingForGear ||
                !foreignWitness.Interrupted || !foreignWitness.Removed || !foreignWitness.AppliedAt.HasValue)
                throw new InvalidOperationException("Transfer retry did not finish.");
            Debug.Log($"[CartridgeRetry] PASS resolved seq={foreignWitness.AppliedAt.Value} token={foreignToken}");
        }
    }
}
