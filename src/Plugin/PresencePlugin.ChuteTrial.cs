using System.Collections;
using System.Linq;
using Footlong;
using Footlong.VendOS.RecyclR;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // The guest recycles in the Hub: things of its own, one it had put down before, one of the host's, and at the
        // host's machine. Then the host allows nobody.
        private static readonly string ChuteKnife = "M3TrenchKnife", ChuteMagazine = "M1911A1_7rd_Magazine";
        private RecyclR ChuteApp(Vendo machine) => ((Footlong.VendOS.VendOS)VendoTemplate.Screen.GetValue(machine)).GetComponentInChildren<RecyclR>(true);
        private static Vector3 ChuteAt(Vendo machine) => ((Transform[])HarmonyLib.AccessTools.Field(typeof(VendoObjectSensor), "_senseVolumes").GetValue(machine.RecycleChuteSensor))[0].position;
        private static int ChuteLies(Vendo machine) => machine.RecycleChuteSensor.SensedObjects?.Sum(g => g.Count(b => b)) ?? 0;
        private static int ChuteWorth => EconomyManager.CurrentMeat + EconomyManager.CurrentMetal + EconomyManager.CurrentMustard;

        private void ChuteDrop(Interactable item, Vendo machine)
        {
            item.transform.position = ChuteAt(machine) + Vector3.up * .2f;
            item.Rigidbody.linearVelocity = item.Rigidbody.angularVelocity = Vector3.zero;
        }

        private void ChuteStand(int station)
        {
            HubLanding.Place(station, false, out var front, out var facing);
            player.Teleport(front + facing * Vector3.forward * 1.1f, facing * Vector3.back);
        }

        private IEnumerator ChuteOpen(Vendo machine)
        {
            var app = ChuteApp(machine);
            yield return Until(() => app.VendOS && app.VendOS.CurrentApp, "the machine's screen never came on");
            app.VendOS.NavigateAppState(app, null);
        }

        private IEnumerator ChuteFetch(string name)
        {
            int had = handovers.Sent;
            float next = 0;
            yield return Until(() =>
            {
                if (handovers.Sent == had && Time.realtimeSinceStartup > next && FarGrab.TrialPull(player, name)) next = Time.realtimeSinceStartup + 3;
                return handovers.Sent > had;
            }, "the " + name + " never came", 30);
            yield return Rest(1.2f);
        }

        private IEnumerator ChuteGuest()
        {
            foreach (var use in sharing) use.Value = Sharing.Who.Anyone;
            Tell("here", session.LocalId.ToString());
            yield return Await("host", "here", 150);
            AvatarSource.PrepareDesktopHands(player);
            ulong host = session.Tracks.Keys.Single();
            yield return Until(() => session.Station == 1 && stations?.VendoOf(host) != null, "there is no station");
            yield return Rest(3);
            var own = stations.Machine;
            ChuteStand(1);
            // It lay on the floor for a while, so the host has it.
            var knife = LoanItem(ChuteKnife, player.transform.position + player.transform.right * .6f + Vector3.up * .4f);
            int seed = Seed(knife);
            hubLoans.TrialOffer(knife);
            yield return Until(() => hubLoans.Hidden == 1, "the knife was never shared");
            yield return ChuteOpen(own);
            yield return Until(() => own.RecycleChuteOpened && recyclers.TrialCount(session.LocalId) == 0, "the host does not count: " + recyclers.Trial(session.LocalId));
            Tell("open");
            yield return Await("host", "sees it open");
            RaidPass("opened its own recycler and the host's game opened it too");

            yield return ChuteFetch(ChuteKnife);
            // The host drops it where it sees this hand, so the hand is over the basket by then.
            var thrown = handovers.LastItem;
            float held = 0;
            for (float until = Time.realtimeSinceStartup + 8; held < .7f;)
            {
                RaidNeed(Time.realtimeSinceStartup < until, "the hand never came over the basket");
                var miss = ChuteAt(own) + Vector3.up * .25f - player.RightInteractionHand.transform.position;
                player.CharacterController.DisableAllPhysics.Set(.3f);
                player.CharacterController.SetPosition(player.transform.position + miss, false);
                held = miss.magnitude < .06f ? held + Time.deltaTime : 0;
                yield return null;
            }
            ChuteDrop(thrown, own);
            LetGoRight();
            ChuteDrop(thrown, own);
            Tell("threw");
            ChuteStand(1);
            yield return Until(() => recyclers.TrialCount(session.LocalId) == 1, "the knife is not in the basket: " + recyclers.Trial(session.LocalId), 15);
            yield return Rest(4);
            RaidNeed(recyclers.TrialCount(session.LocalId) == 1, "the knife fell through: " + recyclers.Trial(session.LocalId));
            RaidPass("threw what the host had into the basket, and it stayed in");

            // One that nobody else ever had.
            var magazine = LoanItem(ChuteMagazine, ChuteAt(own) + Vector3.up * .12f);
            hubLoans.TrialOffer(magazine);
            yield return Rest(1);
            Debug.Log($"[Recycler] own magazine at {(magazine ? magazine.transform.position : default):F2}, {ChuteLies(own)} in the own basket at {ChuteAt(own):F2}");
            yield return Until(() => recyclers.TrialCount(session.LocalId) == 2, "the magazine is not counted: " + recyclers.Trial(session.LocalId), 15);
            Tell("two");
            yield return Await("host", "saw two");
            var app = ChuteApp(own);
            yield return Rest(.5f);
            string words = ((TMPro.TMP_Text)HarmonyLib.AccessTools.Field(typeof(RecyclR), "_recycleText").GetValue(app)).text;
            StashPanel.Capture(app.transform.position - app.transform.forward * .8f, app.transform, "chute-screen.png", ~0, 1, 60);
            RaidNeed(words.Contains("[2]"), "the button says " + words);
            int before = ChuteWorth;
            app.DoRecycle();
            app.DoRecycle();
            yield return Until(() => ChuteWorth > before, "nothing came for it");
            int gain = ChuteWorth - before;
            yield return Rest(3);
            RaidNeed(ChuteWorth == before + gain, "it was paid twice");
            RaidNeed(WithSeed(seed).Length == 0 && !magazine && hubLoans.Hidden == 0, $"something is left: {WithSeed(seed).Length} {(bool)magazine} {hubLoans.Hidden}");
            RaidNeed(TakenItems.Own.Entries.Count == 0, "what was recycled is listed as lent");
            RaidPass($"recycled both for {gain}, once");
            Tell("recycled");
            yield return Await("host", "nothing left");

            // The host's machine, with something the host threw in.
            ChuteStand(0);
            var theirs = stations.VendoOf(host).Machine;
            yield return ChuteOpen(theirs);
            yield return Await("host", "threw one in", 40);
            yield return Until(() => recyclers.TrialCount(host) == 1, "the host's knife is not counted: " + recyclers.Trial(host), 15);
            before = ChuteWorth;
            ChuteApp(theirs).DoRecycle();
            Tell("pressed");
            yield return Await("host", "was paid");
            RaidNeed(ChuteWorth == before, "the guest was paid for it");
            RaidPass("recycled at the host's machine, for the host");

            yield return Await("host", "nobody");
            yield return Until(() => !stations.VendoOf(host).May(Sharing.Spawner), "may still use it");
            yield return Until(() => !theirs.RecycleChuteOpened, "the basket stays open", 10);
            ChuteApp(theirs).DoRecycle();
            RaidNeed(stations.VendoOf(host).Message.StartsWith("Look only"), "it says " + stations.VendoOf(host).Message);
            Tell("tried");
            yield return Await("host", "kept it");
            RaidPass("may only look when the host allows nobody");
            FinishAloneTrial();
        }

        private IEnumerator ChuteHost()
        {
            foreach (var use in sharing) use.Value = Sharing.Who.Anyone;
            Tell("here", session.LocalId.ToString());
            yield return Await("guest", "here", 150);
            AvatarSource.PrepareDesktopHands(player);
            ulong guestId = session.Tracks.Keys.Single();
            yield return Until(() => stations?.VendoOf(guestId) != null, "the guest has no station");
            ChuteStand(0);
            var theirs = stations.VendoOf(guestId).Machine;
            yield return Await("guest", "open");
            yield return Until(() => theirs.RecycleChuteOpened, "the guest's basket stays shut here", 10);
            Tell("sees it open");
            yield return Await("guest", "threw", 60);
            for (int i = 0; i < 8 && ChuteLies(theirs) == 0; i++)
            {
                var lies = UnityEngine.Object.FindObjectsByType<Footlong.Serialization.SerializableObjectRoot>(FindObjectsSortMode.None).Where(o => o.name.StartsWith(ChuteKnife)).ToArray();
                Debug.Log($"[Recycler] basket at {ChuteAt(theirs):F2} open={theirs.RecycleChuteOpened} lies={ChuteLies(theirs)}; " +
                    string.Join("; ", lies.Select(o => $"{o.name} at {o.transform.position:F2} kinematic={o.GetComponent<Rigidbody>()?.isKinematic} active={o.gameObject.activeInHierarchy}")));
                yield return Rest(.5f);
            }
            Debug.Log($"[Recycler] {ChuteLies(theirs)} in the basket. " + recyclers.Why(theirs, guestId));
            for (float until = Time.realtimeSinceStartup + 40; !Told("guest", "two") && Time.realtimeSinceStartup < until;)
            {
                foreach (var o in UnityEngine.Object.FindObjectsByType<Footlong.Serialization.SerializableObjectRoot>(FindObjectsSortMode.None).Where(o => o.name.StartsWith(ChuteMagazine)))
                    Debug.Log($"[Recycler] {o.name} at {o.transform.position:F2} kinematic={o.GetComponent<Rigidbody>()?.isKinematic}; {recyclers.Why(theirs, guestId)}");
                yield return Rest(1);
            }
            yield return Await("guest", "two", 120);
            yield return Until(() => ChuteLies(theirs) == 2, $"{ChuteLies(theirs)} things lie in the basket here", 10);
            StashPanel.Capture(ChuteAt(theirs) + (theirs.transform.position - ChuteAt(theirs)).normalized * -.1f + Vector3.up * .9f + (player.Head.position - ChuteAt(theirs)).normalized * .8f, theirs.RecycleChuteSensor.transform, "chute-host.png", ~0, 1, 60);
            RaidPass("sees the basket open with both things in it");
            Tell("saw two");
            yield return Await("guest", "recycled");
            yield return Until(() => ChuteLies(theirs) == 0 && hubLoans.Copies == 0, "something is left here", 10);
            Tell("nothing left");

            yield return Until(() => stations.Machine.RecycleChuteOpened, "the host's own basket stays shut", 40);
            yield return Rest(1);
            LoanItem(ChuteKnife, ChuteAt(stations.Machine) + Vector3.up * .12f);
            Tell("threw one in");
            int before = ChuteWorth;
            yield return Await("guest", "pressed", 40);
            yield return Until(() => ChuteWorth > before, "was not paid");
            RaidPass($"was paid {ChuteWorth - before} for what the guest recycled here");
            Tell("was paid");

            foreach (var use in sharing) use.Value = Sharing.Who.NoOne;
            var last = LoanItem(ChuteKnife, player.transform.position + player.transform.right * .6f + Vector3.up);
            before = ChuteWorth;
            Tell("nobody");
            yield return Await("guest", "tried", 40);
            yield return Rest(1);
            RaidNeed(last && ChuteWorth == before && !stations.Machine.RecycleChuteOpened, "the guest still worked it");
            RaidPass("keeps its machine to itself");
            Tell("kept it");
            yield return Until(() => session.Tracks.Count == 0, "the guest never left", 60);
            FinishAloneTrial();
        }
    }
}
