using System;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        private bool ForeignTrial => primerTrial &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_FOREIGN_MAGAZINE") == "1";
        private Func<uint,uint,bool> foreignProbe;
        private Round toForeign;
        private uint foreignToken, foreignSequence;
        private float inspectForeignAfter;
        private CartridgeWitness foreignWitness;
        private bool foreignChecked;

        private static void TrialLoadCartridge(Magazine magazine,Round round)
        {
            var loader = magazine.GetComponentsInChildren<RoundLoadTrigger>(true)
                .FirstOrDefault(t => t && t.target != null && ReferenceEquals(t.target.Value,magazine));
            var load = HarmonyLib.AccessTools.Method(typeof(RoundLoadTrigger),"TryLoad",new[] { typeof(Round) });
            if (!loader || load == null || !(bool)load.Invoke(loader,new object[] { round }) || !round.hasBeenLoaded)
                throw new InvalidOperationException("Native cartridge trial load failed.");
        }

        private void CheckLiveTransfer(Round round)
        {
            if (!round || !round.gameObject.activeInHierarchy || round.hasBeenLoaded ||
                !ReferenceEquals(round.roundData,originalCartridges[0]) || round.roundData.fired)
                throw new InvalidOperationException("Expected an independent physical original live round.");
        }

        private void CheckForeignContents()
        {
            if (!originalTrialMagazine || !replacementTrialMagazine ||
                !ReferenceEquals(originalTrialMagazine,primerOriginal) || originalCartridges[0].fired ||
                PersonalHand(player.LeftInteractionHand) != originalTrialMagazine.GetComponent<Interactable>() ||
                PersonalHand(player.RightInteractionHand) != trialWeapon ||
                trialWeapon.GetComponent<SelfLoadingFirearm>().GetMagazineWell(0).CurrentMagazine != replacementTrialMagazine)
                throw new InvalidOperationException("Foreign transfer lost a hand or its replacement.");
            CheckLocalCartridges(originalTrialMagazine,new[] {originalCartridges[1],originalCartridges[2]});
            CheckLocalCartridges(replacementTrialMagazine,new[] {
                originalCartridges[0],replacementCartridges[0],replacementCartridges[1],replacementCartridges[2] });
        }

        private void BeginForeignTrial()
        {
            foreignSequence = look.Sequence[0];
            if (!PrimerTrialEnabled("Guest") || foreignProbe == null ||
                !weaponTokens.TryGetValue(trialWeapon,out foreignToken) || foreignToken == 0 ||
                !foreignProbe(foreignToken,foreignSequence) || originalTrialMagazine.currentMagazineWell ||
                replacementTrialMagazine.currentMagazineWell || !cartridges.TryGetValue(foreignToken,out var history))
                throw new InvalidOperationException("Expected a frozen private magazine witness.");
            foreignWitness = history.Single(w => w.Covers(foreignSequence));
            if (foreignWitness.Original != originalTrialMagazine ||
                !SameCartridges(originalTrialMagazine,foreignWitness.Saved,0))
                throw new InvalidOperationException("Witness differs from the actual original magazine.");
            toForeign = originalTrialMagazine.ExtractRoundPhysically();
            CheckLiveTransfer(toForeign);
            TrialLoadCartridge(replacementTrialMagazine,toForeign);
            inspectForeignAfter = Time.unscaledTime + 1f;
        }

        private void CheckForeignPreflight()
        {
            if (foreignChecked || Time.unscaledTime < inspectForeignAfter) return;
            if (toForeign || foreignSequence != look.Sequence[0] ||
                !weaponTokens.TryGetValue(trialWeapon,out var token) || token != foreignToken)
                throw new InvalidOperationException("Foreign cartridge source survived or outfit changed.");
            CheckForeignContents();
            if (!foreignProbe(token,foreignSequence) || foreignWitness.Used ||
                !foreignWitness.MatchesMove(originalTrialMagazine,replacementTrialMagazine))
                throw new InvalidOperationException("Foreign cartridge blocked or consumed during preflight.");
            CheckForeignContents();
            // Exercise the same classifier with corrupted copies of the proof.
            // The actual magazine and its primer flags stay untouched.
            bool Accepts(int index,Cartridge entry)
            {
                var copy = new CartridgeWitness { Original=originalTrialMagazine,
                    Saved=(Cartridge[])foreignWitness.Saved.Clone() };
                copy.Saved[index] = entry;
                return copy.MatchesMove(originalTrialMagazine,replacementTrialMagazine);
            }
            var top = originalCartridges[0];
            if (foreignWitness.Covers(unchecked(foreignWitness.First-1u)) ||
                foreignWitness.Covers(unchecked(foreignWitness.Last+1u)) ||
                Accepts(0,new Cartridge(new RoundData(top.def))) ||
                Accepts(1,foreignWitness.Saved[2]) || Accepts(0,new Cartridge(replacementCartridges[1])))
                throw new InvalidOperationException("Foreign cartridge classifier accepted stale or unrelated evidence.");
            var firedProbe = new RoundData(top.def);
            var frozen = new Cartridge(firedProbe);
            firedProbe.fired = true;
            if (frozen.Matches(firedProbe))
                throw new InvalidOperationException("Primer changed without invalidating the witness.");
            CheckDisposableTop();
            if (RetryCartridgeTrial) ArmCartridgeRetry();
            foreignChecked = true;
            Debug.Log($"[Cartridge] PASS preflight gun={primerGunSeed} mag={primerMagazineSeed} original=LS replacement=LSLL controls=ok");
        }

        // A fresh magazine with no ownership or connection to the trial
        // assembly. Isolate each refusal against the same matching live top.
        private void CheckDisposableTop()
        {
            var obj = Items.SpawnItem(catalog.TrialItem("extref://footlong.base/M1911A1_7rd_Magazine"),
                player.Head.position + Vector3.up * 2f,Quaternion.identity);
            if (!obj || obj == originalTrialMagazine.gameObject || obj == replacementTrialMagazine.gameObject)
                throw new InvalidOperationException("Missing disposable retry control.");
            try
            {
                var mag = obj.GetComponent<Magazine>();
                var ammo = catalog.TrialItem(PrimerAmmo);
                var spent = new RoundData(ammo) { fired=true };
                var first = new RoundData(ammo);
                var next = new RoundData(ammo);
                var last = new RoundData(ammo) { fired=true };
                mag.RoundHolder.SetRounds(new[] { spent,first,next,last });
                var prior = ReadCartridges(mag,0);
                var dead = new CartridgeWitness { Saved=new[] { prior[0] } };
                if (!prior[0].Matches(spent) || prior[0].MatchesLive(spent))
                    throw new InvalidOperationException("Same-reference spent primer accepted.");
                ConsumeMovedTop(dead,mag,ReadCartridges(mag,1));
                if (dead.Used || dead.Removed || !SameCartridges(mag,prior,0))
                    throw new InvalidOperationException("Spent control was consumed.");

                mag.RoundHolder.SetRounds(new[] { first,next,last });
                prior = ReadCartridges(mag,0);
                var rest = ReadCartridges(mag,1);
                var repeat = new CartridgeWitness { Saved=new[] { prior[0] }, Used=true };
                ConsumeMovedTop(repeat,mag,rest);
                if (repeat.Removed || !SameCartridges(mag,prior,0))
                    throw new InvalidOperationException("A matching used receipt removed another round.");
                var fresh = new CartridgeWitness { Saved=repeat.Saved };
                ConsumeMovedTop(fresh,mag,rest);
                if (!fresh.Used || !fresh.Removed || !SameCartridges(mag,rest,0))
                    throw new InvalidOperationException("Fresh matching receipt did not remove the top.");

                // Native indexed removal invokes this event after RemoveAt.
                // The exact exception must escape, leaving the suffix intact.
                var fault = new CartridgeWitness { Saved=new[] { rest[0] } };
                var tail = ReadCartridges(mag,1);
                var expected = new InvalidOperationException("Disposable round callback.");
                void Fail() => throw expected;
                bool caught = false;
                mag.RoundHolder.OnContentsChanged += Fail;
                try { ConsumeMovedTop(fault,mag,tail); }
                catch (InvalidOperationException error) when (ReferenceEquals(error,expected)) { caught = true; }
                finally { mag.RoundHolder.OnContentsChanged -= Fail; }
                if (!caught || !fault.Used || !fault.Removed || !SameCartridges(mag,tail,0))
                    throw new InvalidOperationException("Native callback failure lost the observed removal.");
            }
            finally { if (obj) { obj.SetActive(false); UnityEngine.Object.Destroy(obj); } }
        }

        private void VerifyForeignReceipt()
        {
            if (!foreignChecked || toForeign || !foreignWitness.Used || !foreignWitness.Removed ||
                !foreignWitness.AppliedAt.HasValue ||
                unchecked(foreignWitness.AppliedAt.Value-foreignWitness.First) >
                    unchecked(foreignWitness.Last-foreignWitness.First) ||
                trialWeapon || originalTrialMagazine || cartridges.ContainsKey(foreignToken) ||
                foreignWitness.Covers(foreignSequence) || originalCartridges[0].fired)
                throw new InvalidOperationException("Expected exactly one completed live cartridge receipt.");
            CheckLocalCartridges(replacementTrialMagazine,replacementCartridges);
            // Real survivor after native cleanup. The independent control
            // above checks the used guard with a still-matching live top.
            ConsumeMovedTop(foreignWitness,replacementTrialMagazine,ReadCartridges(replacementTrialMagazine,1));
            CheckLocalCartridges(replacementTrialMagazine,replacementCartridges);
            CheckPrimerOrder(replacementTrialMagazine,catalog,primerMagazineSeed,true);
            if (RetryCartridgeTrial) VerifyCartridgeRetry();
            Debug.Log($"[Gear] Cartridge applied seq={foreignWitness.AppliedAt.Value} first={foreignWitness.First} last={foreignWitness.Last}");
            Debug.Log($"[Cartridge] PASS consumed gun={primerGunSeed} mag={primerMagazineSeed} moved=1 replacement=SLL retry=unchanged");
        }
    }
}
