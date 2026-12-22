using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    // Only the disposable disconnect pair changes primer state. No shots are fired.
    internal sealed partial class AvatarSource
    {
        private bool primerTrial;
        private Magazine primerOriginal;
        private RoundData[] originalCartridges, replacementCartridges;
        private int primerGunSeed, primerMagazineSeed;
        private static bool PrimerTrialEnabled(string role)
        {
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PRIMER_SWAP") != "1") return false;
            if (!FieldVendos.TrialProfile(role) ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_DISCONNECT") != "1" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_DRAW_TETHER") != "1" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HARNESS") != "1" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUN_GRID") != "1" ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN")) ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_MAG_SWAP") == "1" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_ATTACHMENT_SWAP") == "1" ||
                BlockedGearTrial)
                throw new InvalidOperationException("Expected a dedicated primer swap disconnect pair.");
            return true;
        }

        private const string PrimerAmmo = "extref://footlong.base/Round_45ACP_FMJ_M1911";

        private static void CheckPrimerOrder(Magazine magazine,CombatItems items,int seed,bool replacement)
        {
            var serial = magazine.GetComponent<SerializableObjectRoot>();
            var ammo = items.TrialItem(PrimerAmmo);
            var rounds = magazine.GetLoadedRounds();
            if (!serial || serial.InstanceSeed != seed || seed == 0 ||
                serial.ItemDef.GetAsset() != items.TrialItem("extref://footlong.base/M1911A1_7rd_Magazine") ||
                rounds.Length != 3 || rounds.Where((r,i) => r == null || r.def != ammo ||
                    r.fired != (i == (replacement ? 0 : 2))).Any())
                throw new InvalidOperationException("Wrong magazine, seed, ammunition or primer order.");
        }

        private void SetPrimerOrder(Magazine magazine,ItemDef ammo,bool replacement)
        {
            var rounds = new[] {
                new RoundData(ammo) { fired = replacement }, new RoundData(ammo),
                new RoundData(ammo) { fired = !replacement }
            };
            magazine.RoundHolder.SetRounds(rounds);
            if (replacement) replacementCartridges = rounds;
            else originalCartridges = rounds;
        }

        // GetLoadedRounds returns a new array of the actual magazine objects.
        // Keep identity checks separate from the immutable expected primer pattern.
        private static void CheckLocalCartridges(Magazine magazine,RoundData[] expected)
        {
            var actual = magazine.GetLoadedRounds();
            if (expected == null || actual.Length != expected.Length ||
                actual.Where((r,i) => !ReferenceEquals(r,expected[i])).Any())
                throw new InvalidOperationException("A trial cartridge was replaced or reordered.");
        }

        private void PrepareTrialPrimers(Magazine original)
        {
            if (!PrimerTrialEnabled("Guest")) return;
            primerTrial = true;
            primerOriginal = original;
            primerGunSeed = trialWeapon.GetComponent<SerializableObjectRoot>().InstanceSeed;
            primerMagazineSeed = original.GetComponent<SerializableObjectRoot>().InstanceSeed;
            if (primerGunSeed == 0 || original.RoundCount() != 3)
                throw new InvalidOperationException("Missing original primer trial pistol.");
            SetPrimerOrder(original,catalog.TrialItem(PrimerAmmo),false);
            CheckPrimerOrder(original,catalog,primerMagazineSeed,false);
            Debug.Log($"[Primers] original gun={primerGunSeed} mag={primerMagazineSeed} order=LLS");
        }

        private void VerifyTrialPrimers(bool complete)
        {
            if (swapSeed != primerMagazineSeed || ReferenceEquals(primerOriginal,replacementTrialMagazine))
                throw new InvalidOperationException("Missing same-seed replacement.");
            CheckPrimerOrder(replacementTrialMagazine,catalog,primerMagazineSeed,true);
            CheckLocalCartridges(replacementTrialMagazine,replacementCartridges);
            if (!complete)
            {
                if (!ReferenceEquals(primerOriginal,originalTrialMagazine))
                    throw new InvalidOperationException("Original magazine was substituted.");
                CheckPrimerOrder(originalTrialMagazine,catalog,primerMagazineSeed,false);
                CheckLocalCartridges(originalTrialMagazine,originalCartridges);
            }
            else if (primerOriginal || replacementTrialMagazine.GetComponent<Storable>().IsInStorage)
                throw new InvalidOperationException("Original survived or replacement remained stored.");
            string phase = complete ? "PASS retained" : "offline";
            Debug.Log($"[Primers] {phase} gun={primerGunSeed} mag={primerMagazineSeed} order=SLL");
        }

        internal static void VerifyPrimerDrop(SharedItems shared,CombatItems items)
        {
            if (!PrimerTrialEnabled("Host")) return;
            if (!items.TryGetId(items.TrialItem("extref://footlong.base/M1911A1"),out var id))
                throw new InvalidOperationException("Missing trial pistol definition.");
            var state = shared.States().Single(s => s.Owner == 0 && s.Content == id && HandoffTrial.Equipped(s));
            var body = shared.FindBody(state.Id);
            var gun = body.GetComponent<SelfLoadingFirearm>();
            var chamber = gun.GetBarrel(0).chamber;
            var well = gun.GetMagazineWell(0);
            int gunSeed = body.GetComponent<SerializableObjectRoot>().InstanceSeed;
            if (!well.HasLockedMagazine || !well.CurrentMagazine || !chamber.Loaded() ||
                chamber.LoadedRound().fired || chamber.LoadedRound().def != items.TrialItem(PrimerAmmo) ||
                state.Shots != 0 || gunSeed == 0 || body.Root.IsBeingHeld)
                throw new InvalidOperationException("Expected a loose unfired trial pistol with a locked magazine.");
            int seed = well.CurrentMagazine.GetComponent<SerializableObjectRoot>().InstanceSeed;
            CheckPrimerOrder(well.CurrentMagazine,items,seed,false);
            Debug.Log($"[Primers] PASS dropped gun={gunSeed} mag={seed} order=LLS");
        }
    }
}
