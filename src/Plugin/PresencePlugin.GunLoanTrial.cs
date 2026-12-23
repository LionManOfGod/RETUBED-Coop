using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // A guest puts down two loaded pistols and a spare magazine. The host
        // swaps the spare into one pistol, then the run starts. Everything has to
        // go home: the untouched pistol at once, the changed one as it is now.
        private readonly bool gunLoanTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_INVENTORY") is "guns" or "gunsleave";
        // Or the guest quits in the Hub. Its own three items come back as they were,
        // and a magazine the host put into one of them stays with the host.
        private readonly bool gunLeaveTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_INVENTORY") == "gunsleave";
        private Interactable hostMagazine;
        private ulong lender;
        private readonly Interactable[] lentGear = new Interactable[3];
        private int lentGun, lentSpare, lentFirst;

        private Interactable LoanItem(string name, Vector3 at) =>
            Items.SpawnItem(items.TrialItem("extref://footlong.base/" + name), at, Quaternion.identity).GetComponent<Interactable>();

        private Interactable LoanMagazine(Vector3 at, int rounds)
        {
            var item = LoanItem("M1911A1_7rd_Magazine", at);
            var round = items.TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911");
            if (!item.GetComponent<Magazine>().LoadWithRound(round, rounds)) throw new InvalidOperationException("The trial magazine stayed empty.");
            return item;
        }

        private static int Seed(Interactable item) => ObjectSerialization.SaveObjectState(item.gameObject).Objects[0].InstanceSeed;

        private void UpdateGunLoanTrial(long now)
        {
            switch (ownStep)
            {
                case 100: // Guest
                    var at = player.Head.position + player.Head.forward * .6f;
                    for (int i = 0; i < 2; i++)
                    {
                        var gun = LoanItem("M1911A1", at + Vector3.right * i * .4f);
                        if (!gun.GetComponent<FirearmBase>().GetMagazineWell(0).TryInsertMagazine(LoanMagazine(at + Vector3.up, 3).GetComponent<Magazine>(), 1f, true))
                            throw new InvalidOperationException("The trial magazine did not seat.");
                        lentGear[i] = gun;
                    }
                    lentGear[2] = LoanMagazine(at - Vector3.right * .4f, 7);
                    foreach (var item in lentGear) hubLoans.TrialOffer(item);
                    InventoryStep(101, now, 0, "put down two pistols and a magazine");
                    break;
                case 101:
                    if (hubLoans.Hidden != 3) return;
                    foreach (var item in lentGear.Take(2))
                    {
                        uint id = hubLoans.SharedId(item);
                        if (!shared.States().Any(s => s.Id == id && s.Magazine != 0 && s.Rounds == 3)) return;
                    }
                    Debug.Log("[OwnTrial] PASS guest sees both pistols loaded with 3 rounds.");
                    InventoryStep(gunLeaveTrial ? 104 : 102, now, gunLeaveTrial ? 9000 : 0, "waiting for the host");
                    break;
                case 102:
                    if (!session.Playing) { ownAt = System.Math.Max(ownAt, now - 20000); if (++ownKey > 9000) throw new TimeoutException("The run never started."); return; }
                    InventoryStep(103, now, 4000, "arrived in the run");
                    break;
                case 103:
                    NeedStored(ownBefore[5] + 1);
                    Debug.Log("[OwnTrial] PASS guest kept the untouched pistol.");
                    Debug.Log($"[OwnTrial] PASS guest finished with stored={StoredItems()}");
                    FinishAloneTrial();
                    break;
                case 104:
                    if (hubLoans.Hidden != 3) throw new InvalidOperationException($"Only {hubLoans.Hidden} of 3 items are still shared.");
                    Debug.Log($"[OwnTrial] PASS guest finished with stored={StoredItems()}");
                    FinishAloneTrial();
                    // What the game itself saves for the next start, now that co-op is closed.
                    var kept = FindFirstObjectByType<AutoStoreLooseItems>().SerializeLooseItems();
                    if (kept.Length != 3 || lentGear.Any(i => !i || !i.gameObject.activeInHierarchy || i.GetComponentsInChildren<Collider>().All(x => !x.enabled)))
                        throw new InvalidOperationException($"The game would save {kept.Length} of 3 items.");
                    Debug.Log("[OwnTrial] PASS guest left co-op and has all three items again.");
                    break;
                case 110: // Host
                    if (hubLoans.Placed < 3) { ownAt = System.Math.Max(ownAt, now - 1000); if (++ownKey > 6000) throw new TimeoutException("The guest never lent its gear."); return; }
                    var copies = hubLoans.TrialCopies;
                    var spare = copies.Single(c => c.GetComponent<Magazine>());
                    var target = copies.First(c => c.GetComponent<FirearmBase>());
                    var well = target.GetComponent<FirearmBase>().GetMagazineWell(0);
                    var first = well.CurrentMagazine.GetComponent<Interactable>();
                    lentGun = Seed(target);
                    lentSpare = Seed(spare);
                    if (!well.RemoveMagazine()) throw new InvalidOperationException("The magazine is stuck.");
                    shared.Register(first, true);
                    lentFirst = Seed(first);
                    if (!well.TryInsertMagazine(spare.GetComponent<Magazine>(), 1f, true)) throw new InvalidOperationException("The spare magazine did not seat.");
                    lender = session.Tracks.Keys.Single();
                    if (gunLeaveTrial)
                    {
                        var other = copies.Last(c => c.GetComponent<FirearmBase>()).GetComponent<FirearmBase>().GetMagazineWell(0);
                        var second = other.CurrentMagazine.GetComponent<Interactable>();
                        hostMagazine = LoanMagazine(player.Head.position + Vector3.up, 5);
                        if (!other.RemoveMagazine() || !other.TryInsertMagazine(hostMagazine.GetComponent<Magazine>(), 1f, true)) throw new InvalidOperationException("The host's magazine did not seat.");
                        shared.Register(second, true);
                    }
                    ownKey = 0;
                    InventoryStep(gunLeaveTrial ? 114 : 111, now, gunLeaveTrial ? 2000 : 5000, "swapped the guest's magazines");
                    break;
                case 111:
                    if (hubLoans.Copies != 3) throw new InvalidOperationException($"Only {hubLoans.Copies} of 3 items are still the guest's.");
                    campaign.StartOwnTrial();
                    InventoryStep(112, now, 0, "starts the run");
                    break;
                case 112:
                    if (!session.Playing) { ownAt = System.Math.Max(ownAt, now - 20000); if (++ownKey > 9000) throw new TimeoutException("The run never started."); return; }
                    NeedStored(ownBefore[5]);
                    var saved = storage.TrialSaved(lender);
                    if (saved.Length != 2 || !saved.Any(s => s.Length == 2 && s[0] == lentGun && s[1] == lentSpare) || !saved.Any(s => s.Length == 1 && s[0] == lentFirst))
                        throw new InvalidOperationException($"Saved for the guest: {string.Join(" / ", saved.Select(s => string.Join(",", s)))}. Expected {lentGun},{lentSpare} / {lentFirst}.");
                    Debug.Log("[OwnTrial] PASS host sent the changed pistol and its first magazine home, one of each.");
                    InventoryStep(113, now, 2000, "waiting for the guest to finish");
                    break;
                case 114:
                    if (hubLoans.Copies != 0) { ownAt = System.Math.Max(ownAt, now - 1000); if (++ownKey > 6000) throw new TimeoutException("The guest never left."); return; }
                    if (storage.TrialSaved(lender).Length != 0) throw new InvalidOperationException("The host saved a second copy for the guest.");
                    if (!hostMagazine || !hostMagazine.gameObject.activeInHierarchy || hostMagazine.IsCompoundBody || hostMagazine.GetComponent<Magazine>().RoundCount() != 5)
                        throw new InvalidOperationException($"The host's magazine is gone. exists={(bool)hostMagazine} active={hostMagazine && hostMagazine.gameObject.activeInHierarchy} inside={(hostMagazine ? SharedItems.Primary(hostMagazine).name : "")} rounds={(hostMagazine ? hostMagazine.GetComponent<Magazine>().RoundCount() : -1)}");
                    var found = FindObjectsByType<Storable>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Where(s => s.name is "M1911A1(Clone)" or "M1911A1_7rd_Magazine(Clone)").ToArray();
                    int left = found.Length;
                    if (left != 1) throw new InvalidOperationException($"{left} of the trial's items are in the room, expected the host's magazine. {string.Join(" ", found.Select(s => $"{s.name}@{s.transform.position}/{s.transform.root.name}/{(s.TryGetComponent<Magazine>(out var m) ? m.RoundCount() : -1)}/{shared.RegisteredItem(s.interactable)}"))}");
                    Debug.Log("[OwnTrial] PASS host kept its own magazine and none of the guest's items.");
                    Debug.Log($"[OwnTrial] PASS host finished with stored={StoredItems()}");
                    FinishAloneTrial();
                    break;
                case 113:
                    if (session.Tracks.Count != 0) { ownAt = System.Math.Max(ownAt, now - 1000); return; }
                    Debug.Log($"[OwnTrial] PASS host finished with stored={StoredItems()}");
                    FinishAloneTrial();
                    break;
            }
        }
    }
}
