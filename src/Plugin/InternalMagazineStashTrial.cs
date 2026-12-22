using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        // Draw registers the root before its first network snapshot exists.
        internal Interactable[] TrialStashRoots() => bodies.Keys.ToArray();
    }

    internal sealed partial class CampaignStorage
    {
        // Run before VerifyHost on an empty, disposable host account. The normal
        // facility extraction hook writes the record and Draw performs the debit.
        internal void VerifyInternalMagazineStash(CombatItems items, Vector3 position, SharedItems shared)
        {
            if (!trial || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TUBE_STASH") != "1") return;
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_PAIR") != "1" ||
                !session.Playing || session.Sandbox || session.HostEndpoint != null ||
                session.StageNumber != 0 || active != this || RepeatTrial || HandoffTrial.TravelTrial ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HOST_RETRY") == "1")
                throw new InvalidOperationException("Run the Model37 stash trial with a fresh standalone -Pair -Campaign.");

            var id = session.LocalId;
            var account = accounts[id];
            CampaignAccount Reopen() => new CampaignAccount(Folder(id),owners[id]);
            if (account.Stash.Count != 0 || account.Balance != 0 || hostExtraction.Count != 0 ||
                Reopen().Stash.Count != 0)
                throw new InvalidOperationException("Expected an empty Model37 trial account.");

            var original = new InternalMagazineTrial.Handoff().Spawn(position+Vector3.up*2f);
            Interactable withdrawn = null;
            try
            {
                if (!original.TryGetComponent<Storable>(out var storable) || !Complete(original,1))
                    throw new InvalidOperationException("Expected a single storable Model37 root.");
                var seed = original.GetComponent<SerializableObjectRoot>().InstanceSeed;
                // The original and the withdrawal are both destroyed this frame.
                // Finish the native muzzle loads before releasing their handles.
                var profile = original.GetComponent<SelfLoadingFirearm>().GetBarrel(0).MuzzleVFX;
                if (profile)
                {
                    foreach (var effect in profile.SmokeVFX) _ = effect.VfxPrefab;
                    foreach (var effect in profile.FlashVFX) _ = effect.VfxPrefab;
                }
                Singleton<Facility>.I.ExtractLoot(new List<Storable> { storable });
                original.gameObject.SetActive(false);
                var saved = Reopen();
                if (saved.Stash.Count != 1 || saved.Balance != 0 || !saved.Stash.SequenceEqual(account.Stash) ||
                    hostExtraction.Count != 0)
                    throw new InvalidOperationException("Expected one durable Model37 extraction.");
                var record = Load(saved.Stash[0]);
                var model = items.TrialItem("extref://footlong.base/Model37");
                if (!Supported(record) || record.Objects.Count != 1 || record.Objects[0].InstanceSeed != seed ||
                    record.Objects[0].ItemDef.GetAsset() != model)
                    throw new InvalidOperationException("Model37 disk record lost its original identity.");
                Debug.Log($"[Tube] Model37 extracted seed={seed} records=1");

                var before = shared.TrialStashRoots();
                var point = position+Vector3.up*2f+Vector3.right;
                // Draw deploys before debiting. Force the real account write to fail
                // and check the rollback before another draw can hide a leaked root.
                using (account.LockDepositTrial())
                {
                    try
                    {
                        Draw(id,0,shared,point);
                        throw new InvalidOperationException("Model37 withdrawal never hit the locked account write.");
                    }
                    catch (System.IO.IOException) { }
                }
                var unchanged = Reopen();
                if (!saved.Stash.SequenceEqual(account.Stash) || !saved.Stash.SequenceEqual(unchanged.Stash) ||
                    account.Balance != saved.Balance || unchanged.Balance != saved.Balance ||
                    shared.Count != before.Length || before.Except(shared.TrialStashRoots()).Any())
                    throw new InvalidOperationException("Locked Model37 withdrawal changed the stash or shared roots.");
                Debug.Log("[Tube] PASS Model37 locked withdrawal preserved stash and left no shared copy.");

                if (!Draw(id,0,shared,point))
                    throw new InvalidOperationException("Model37 stash withdrawal failed.");
                var additions = shared.TrialStashRoots().Except(before).ToArray();
                if (additions.Length != 1 || !additions[0] || additions[0] == original)
                    throw new InvalidOperationException("Model37 withdrawal did not deploy one new native root.");
                withdrawn = additions[0];
                var serial = withdrawn.GetComponent<SerializableObjectRoot>();
                var gun = withdrawn.GetComponent<SelfLoadingFirearm>();
                if (!serial || serial.InstanceSeed != seed || serial.ItemDef.GetAsset() != model ||
                    !gun || gun.GetInternalMagazines().Length != 1 || gun.GetMagazineWells().Length != 0 ||
                    gun.GetBarrels().Length != 1 || !Complete(withdrawn,1))
                    throw new InvalidOperationException("Model37 withdrawal changed the gun or detached its tube.");
                var tube = gun.GetInternalMagazine(0);
                var breech = gun.GetBreechFromBarrelIndex(0);
                if (tube == null || !tube.Magazine || tube.Magazine.currentInternalMagazine != tube ||
                    gun.IsActionOpen() || breech == null || breech.HasRound || breech.ConnectedRoundCarrier?.HasRound() == true)
                    throw new InvalidOperationException("Model37 withdrawal changed the action or feed state.");
                var buck = items.TrialItem("extref://footlong.base/Round_12GA_2_75_00Buck");
                var slug = items.TrialItem("extref://footlong.base/Round_12GA_2_75_LeadRoundSlug");
                var chamber = gun.GetBarrel(0).chamber.LoadedRound();
                var rounds = tube.Magazine.GetLoadedRounds();
                if (chamber?.def != buck || !chamber.fired || rounds.Length != 2 ||
                    rounds[0]?.def != buck || rounds[0].fired || rounds[1]?.def != slug || !rounds[1].fired)
                    throw new InvalidOperationException("Withdrawn Model37 changed its shell order or primers.");

                if (Draw(id,0,shared,point) || shared.Count != before.Length+1 || account.Stash.Count != 0)
                    throw new InvalidOperationException("Model37 remained available after withdrawal.");
                for (int pass = 1; pass <= 2; pass++)
                {
                    var debited = Reopen();
                    if (debited.Stash.Count != 0 || debited.Balance != 0 || account.Balance != 0)
                        throw new InvalidOperationException($"Model37 withdrawal did not persist exactly one debit on reopen {pass}.");
                }
                shared.ConsumeAssembly(withdrawn);
                withdrawn = null;
                if (shared.Count != before.Length || before.Except(shared.TrialStashRoots()).Any())
                    throw new InvalidOperationException("Model37 trial changed unrelated shared items.");
                Debug.Log($"[Tube] PASS Model37 stash seed={seed} spent chamber, live buck, spent slug, one durable withdrawal.");
            }
            finally
            {
                if (withdrawn) shared.ConsumeAssembly(withdrawn);
                if (original) Object.Destroy(original.gameObject);
            }
        }
    }
}
