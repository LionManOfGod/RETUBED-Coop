using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // The host lays a magazine into an ammo terminal. The guest pulls both levers of its
    // own copy of the machine, then fills a magazine that it holds in its hand.
    internal sealed partial class GunTrial
    {
        private TippyTerminal ammo;
        private Interactable ammoMagazine;
        private long ammoAt, ammoStepAt;
        private int ammoStep, ammoMetal;
        private float farthest;

        private Interactable EmptyMagazine()
        {
            var item = Items.SpawnItem(Named("PPC_Magazine"), Bay, Quaternion.identity).GetComponent<Interactable>();
            var magazine = item.GetComponent<Magazine>();
            while (magazine.RoundCount() > 0) magazine.RoundHolder.RemoveRound(0);
            return item;
        }

        private Vector3 Bay => ((VendoObjectSensor)HarmonyLib.AccessTools.Field(typeof(TippyTerminal), "_objectSensor").GetValue(ammo)).transform.position;

        private bool CheckTerminal(long now)
        {
            if (ammoAt == 0)
            {
                ammoAt = ammoStepAt = now;
                Handovers.TrialTerminal = true;
                var found = Resources.FindObjectsOfTypeAll<TippyTerminal>();
                Debug.Log($"[Terminal] Found {found.Length}: {string.Join(", ", found.Select(f => f.name + " in " + f.gameObject.scene.name))}");
                if (found.Length == 0) throw new InvalidOperationException("This level has no ammo terminal to try.");
                foreach (var other in found) if (other.gameObject.scene.IsValid()) other.gameObject.SetActive(false);
                ammo = UnityEngine.Object.Instantiate(found[0].gameObject, player.Head.position + Vector3.forward * .7f, Quaternion.identity).GetComponent<TippyTerminal>();
                ammo.gameObject.SetActive(true);
                return false;
            }
            string State() => $"step={ammoStep} metal={Handovers.TrialMetal(ammo)} text={Handovers.TrialText(ammo)} pulled={Handovers.Pulled} filled={Handovers.Filled} out={Handovers.Dispensed} " +
                $"charged={Handovers.Charged} rounds={(ammoMagazine ? ammoMagazine.GetComponent<Magazine>().RoundCount() : -1)}";
            if (now >= noteAt) { noteAt = now + 3000; Debug.Log("[Terminal] " + State()); }
            if (now - ammoAt > 30000) throw new TimeoutException($"Terminal trial stalled guest={guest} {State()}");
            void Step(string done) { Debug.Log("[Terminal] PASS " + done); ammoStep++; ammoStepAt = now; }
            long wait = now - ammoStepAt;
            if (!guest)
            {
                switch (ammoStep)
                {
                    case 0:
                        if (wait < 1000) return false;
                        ammoMagazine = EmptyMagazine();
                        shared.Register(ammoMagazine, true);
                        Step("the host laid an empty magazine in");
                        return false;
                    case 1:
                        farthest = Mathf.Max(farthest, Handovers.TrialHandles(ammo).Fill);
                        if (Handovers.Filled < 5) return false;
                        if (farthest < .9f) throw new InvalidOperationException($"The lever only moved to {farthest:F2} here.");
                        if (ammoMagazine.GetComponent<Magazine>().RoundCount() < 4) throw new InvalidOperationException("No rounds went in. " + State());
                        Step("the guest's lever filled the host's magazine");
                        return false;
                    case 2:
                        if (Handovers.Dispensed == 0) return false;
                        Step("the guest's lever put out a round");
                        return false;
                    case 3:
                        if (Handovers.Charged == 0) return false;
                        Step("the guest's own magazine used the shared metal");
                        return false;
                    default:
                    {
                        // Its own half pull, then the spring takes the lever back.
                        float at = Handovers.TrialHandles(ammo).Fill;
                        if (wait < 1000) return false;
                        if (wait < 3000) { Handovers.TrialHaul(ammo, .6f); return false; }
                        if (at > .05f) return false;
                        Debug.Log($"[Terminal] PASS the lever followed the guest to {farthest:F2} and went back.");
                        return true;
                    }
                }
            }
            var hand = player.RightInteractionHand;
            switch (ammoStep)
            {
                case 0:
                    if (wait < 2500 || Handovers.TrialText(ammo).Length == 0) return false;
                    ammoMetal = Handovers.TrialMetal(ammo);
                    Handovers.TrialLevers = 1;
                    Step("the guest reads the host's screen: " + Handovers.TrialText(ammo));
                    return false;
                case 1:
                    if (Handovers.TrialMetal(ammo) > ammoMetal - 5) return false;
                    Handovers.TrialLevers = 0;
                    Step("the guest sees the metal go down");
                    return false;
                case 2:
                    if (wait < 700) return false;
                    Handovers.TrialLevers = 2;
                    if (wait < 1000) return false;
                    Handovers.TrialLevers = 0;
                    if (Handovers.Guessed != 2) throw new InvalidOperationException($"{Handovers.Guessed} of 2 pulls showed at once.");
                    Step($"the guest pulled the other lever, both showed at once, the host answered after {Handovers.GuessWait} ms");
                    return false;
                case 3:
                    if (wait < 1000) return false;
                    if (!ammoMagazine)
                    {
                        ammoMagazine = EmptyMagazine();
                        Palm(hand, Bay, Quaternion.identity);
                        hand.ForceGrab(ammoMagazine.Root, null, InteractionHand.GrabInput.Grip);
                    }
                    hand.doNotDrop.Set(1);
                    Palm(hand, Bay, Quaternion.identity);
                    if (wait < 2500) return false;
                    Handovers.TrialLevers = 1;
                    if (ammoMagazine.GetComponent<Magazine>().RoundCount() < 3) return false;
                    Handovers.TrialLevers = 0;
                    Step("the guest filled a magazine in its hand");
                    return false;
                default:
                {
                    float at = Handovers.TrialHandles(ammo).Fill;
                    if (farthest < .4f) { farthest = at; return false; }
                    if (at > .05f) return false;
                    Debug.Log($"[Terminal] PASS the guest saw the host's lever at {farthest:F2} and go back.");
                    Open(hand);
                    return true;
                }
            }
        }
    }
}
