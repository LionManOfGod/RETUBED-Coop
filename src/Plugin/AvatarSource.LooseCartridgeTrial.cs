using System;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        private bool LooseReconnectTrial => primerTrial &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_LOOSE_RECONNECT") == "1";
        private SharedItems looseTrialShared;
        private Round looseTrialTop, looseTrialTwin;
        private RoundData looseTwinData;
        private CartridgeWitness looseTrialWitness;
        private uint looseTrialToken;

        private void BeginLooseReceipt()
        {
            uint seq = look.Sequence[0];
            if (!PrimerTrialEnabled("Guest") || ForeignTrial || foreignProbe == null || looseTrialShared == null ||
                !weaponTokens.TryGetValue(trialWeapon,out looseTrialToken) ||
                !cartridges.TryGetValue(looseTrialToken,out var history))
                throw new InvalidOperationException("Expected an isolated loose cartridge receipt.");
            looseTrialWitness = history.Single(w => w.Covers(seq));
            if (looseTrialWitness.Original != originalTrialMagazine ||
                !SameCartridges(originalTrialMagazine,looseTrialWitness.Saved,0))
                throw new InvalidOperationException("Wrong original before physical extraction.");

            // A magazine's load trigger takes any live round that touches it.
            // Keep both wrappers out of physics contacts for the rest of the
            // offline interval. Neither is held or parented.
            void Place(Round round,float x)
            {
                if (!round || !round.interactable || !round.interactable.Rigidbody)
                    throw new InvalidOperationException("Missing independent cartridge body.");
                var rb = round.interactable.Rigidbody;
                rb.position = player.Head.position + new Vector3(x,.25f,0);
                rb.detectCollisions = false;
                rb.constraints = RigidbodyConstraints.FreezeAll;
            }
            looseTrialTop = originalTrialMagazine.ExtractRoundPhysically();
            CheckLiveTransfer(looseTrialTop);
            Place(looseTrialTop,-.55f);
            looseTwinData = new RoundData(originalCartridges[0].def);
            looseTrialTwin = RoundHolder.InstantiateRound(looseTwinData,player.Head.position+Vector3.right,Quaternion.identity);
            Place(looseTrialTwin,.55f);
            var top = looseTrialWitness.Saved[0];
            if (!looseTrialWitness.MissingTop(originalTrialMagazine) || !foreignProbe(looseTrialToken,seq) ||
                looseTrialWitness.Used || !StandaloneRound(looseTrialTop,top,looseTrialShared) ||
                StandaloneRound(looseTrialTwin,top,looseTrialShared) ||
                !StandaloneRound(looseTrialTwin,new Cartridge(looseTwinData),looseTrialShared))
                throw new InvalidOperationException("Loose cartridge preflight changed or misidentified a wrapper.");
            CheckLocalCartridges(originalTrialMagazine,new[] {originalCartridges[1],originalCartridges[2]});
            CheckLocalCartridges(replacementTrialMagazine,replacementCartridges);
            Debug.Log($"[LooseReconnect] PASS preflight gun={primerGunSeed} mag={primerMagazineSeed} original=LS wrappers=2 replacement=SLL");
        }

        private void VerifyLooseReceipt()
        {
            var saved = looseTrialWitness;
            if (saved == null || !saved.Used || !saved.Removed || !saved.AppliedAt.HasValue ||
                unchecked(saved.AppliedAt.Value-saved.First) > unchecked(saved.Last-saved.First) ||
                looseTrialTop || !looseTrialTwin || trialWeapon || originalTrialMagazine ||
                cartridges.ContainsKey(looseTrialToken) || !saved.Saved[0].MatchesLive(originalCartridges[0]) ||
                looseTwinData.def != originalCartridges[0].def || looseTwinData.fired ||
                !StandaloneRound(looseTrialTwin,new Cartridge(looseTwinData),looseTrialShared) ||
                UnityEngine.Object.FindObjectsByType<Round>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                    .Any(r => r && ReferenceEquals(r.roundData,originalCartridges[0])))
                throw new InvalidOperationException("Expected only the same-definition control to survive the receipt.");
            CheckLocalCartridges(replacementTrialMagazine,replacementCartridges);
            CheckPrimerOrder(replacementTrialMagazine,catalog,primerMagazineSeed,true);
            looseTrialTwin.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(looseTrialTwin.gameObject);
            Debug.Log($"[Gear] Cartridge applied seq={saved.AppliedAt.Value} first={saved.First} last={saved.Last}");
            Debug.Log($"[LooseReconnect] PASS consumed gun={primerGunSeed} mag={primerMagazineSeed} moved=1 twin=untouched replacement=SLL");
        }
    }
}
