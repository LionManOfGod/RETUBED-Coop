using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    // Two players, one rifle: the guest steers it, pulls it away, loses it again,
    // works its charging handle, takes the magazine out, puts it back and slips off.
    internal sealed partial class GunTrial
    {
        private readonly bool gripping = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUNS") == "grip";
        private Vector3 basePoint, rest, aimed;
        private FirearmBase rifle;
        private Interactable spareMagazine;
        private float mostBolt;

        private static Transform Tracked(InteractionHand hand) =>
            (Transform)HarmonyLib.AccessTools.Field(typeof(InteractionHand), "controller").GetValue(hand);

        // There is no headset here, and whatever follows one would put the hands back.
        internal static void Untrack(InteractionHand hand)
        {
            for (var part = Tracked(hand); part && !part.GetComponent<Player>(); part = part.parent)
                foreach (var script in part.GetComponents<Behaviour>())
                {
                    string name = script.GetType().Name;
                    bool off = name.Contains("Track") || name.Contains("Pose") || name.Contains("XR") || name.Contains("Anchor");
                    Debug.Log($"[Grip] {part.name} has {script.GetType().FullName} off={off}");
                    if (off && script is not Camera) script.enabled = false;
                }
        }

        private static InteractionHand Palm(InteractionHand hand, Vector3 at, Quaternion turn)
        {
            var center = hand.ControllerRefTransform();
            var tracked = Tracked(hand);
            tracked.rotation = turn * Quaternion.Inverse(center.rotation) * tracked.rotation;
            tracked.position += at - center.position;
            return hand;
        }

        private void Press(Side side, Vector3 point, long now)
        {
            bool open = (now - partAt) % 6000 < 400;
            Handovers.TrialPoint = point;
            Handovers.TrialGrip = Handovers.TrialSide = open ? Side.None : side;
        }

        private FirearmBase Holding(InteractionHand hand) => HeldGunView.Held(hand) is { } gun && gun ? gun : null;
        private static HeldSolid Theirs => HeldSolid.All.FirstOrDefault(s => s.Gun && s.Shown && s.Shown.gameObject.activeInHierarchy);

        private Interactable MagazineFor(FirearmBase gun)
        {
            var well = gun.GetMagazineWell(0);
            foreach (var def in ContentLoadManager.GetAssetsOfType<ItemDef>().Where(d => d && d.name.Contains("30rd")).OrderBy(d => d.name, StringComparer.Ordinal))
            {
                var handle = def.Prefab.GetHandle();
                bool fits = false;
                try { fits = handle.Object && handle.Object.TryGetComponent<Magazine>(out var type) && well.CompatibleType(type.ContainerType); }
                finally { handle.Release(); }
                if (fits) return Items.SpawnItem(def, gun.transform.position + Vector3.up, Quaternion.identity).GetComponent<Interactable>();
            }
            throw new InvalidOperationException("No magazine fits the rifle.");
        }

        private bool CheckGrip(long now)
        {
            AvatarSource.PrepareDesktopHands(player);
            if (ammoAt != 0) return CheckTerminal(now) && Older();
            if (thingsAt == 0)
            {
                thingsAt = partAt = now;
                Handovers.PoseTrial = true;
                basePoint = player.Head.position;
                foreach (var hand in new[] { player.LeftInteractionHand, player.RightInteractionHand }) { hand.collider = null; Untrack(hand); }
                foreach (var pit in UnityEngine.Object.FindObjectsByType<DeathTrigger>(FindObjectsSortMode.None))
                    foreach (var volume in pit.GetComponentsInChildren<Collider>()) volume.enabled = false;
            }
            string State() => $"part={part} me={player.Head.position} joined={Handovers.Joined} helping={Handovers.Helping} steered={Handovers.Steered} share={Handovers.TrialShare:F2} " +
                $"worked={Handovers.Worked} bolt={mostBolt:F2} out={Handovers.Unloaded} in={Handovers.Loaded} slipped={Handovers.Slipped} passed={Handovers.Passed} sent={Handovers.Sent} " +
                $"{Handovers.TrialPull} hand={player.RightInteractionHand.ControllerRefTransform().position} mine={(Holding(player.RightInteractionHand) ? "yes" : "no")} theirs={(Theirs ? Theirs.Shown.name + Theirs.Shown.position + " by " + Theirs.Owner : "none")}";
            if (now >= noteAt) { noteAt = now + 3000; Debug.Log("[Grip] " + State()); }
            if (now - thingsAt > 50000) throw new TimeoutException("Grip trial stalled guest=" + guest + " " + State());
            if (guest ? !GuestGrip(now) : !HostGrip(now)) return false;
            Handovers.TrialGrip = Handovers.TrialSide = Side.None;
            Handovers.TrialPoint = null;
            // The game trips over a gun that is still in a hand when it closes.
            Open(player.LeftInteractionHand);
            Open(player.RightInteractionHand);
            Debug.Log("[Hand] PASS two players shared one gun");
            CheckTerminal(now);
            return false;
        }

        private void Went(long now, string done)
        {
            Handovers.TrialSide = Side.None;
            Part(now, done);
        }

        // A second player tips a derringer's barrel and lets go. Its owner must be able to close it.
        private void CheckLatch()
        {
            var gun = Items.SpawnItem(Named("Model6Derringer"), basePoint + Vector3.up * 2, Quaternion.identity).GetComponent<BreachLoadingFirearm>();
            var hinge = gun.breakActionHinge;
            foreach (bool open in new[] { true, false })
            {
                var other = ManualGun.For(gun);
                other.Begin();
                other.Work(false, true, ManualGun.Anchor(gun), 0);
                other.Set(open);
                other.Work(false, true, ManualGun.Anchor(gun), 1);
                other.Release();
                if (hinge.Locked == open || Mathf.Abs(hinge.GetHingeAngle()) > 5 != open) throw new InvalidOperationException($"The barrel is stuck. open={open} latched={hinge.Locked} angle={hinge.GetHingeAngle():F0}");
            }
            gun.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(gun.gameObject);
            Debug.Log("[Hand] PASS a barrel that another player tipped can be closed again");
        }

        private bool HostGrip(long now)
        {
            var hand = player.RightInteractionHand;
            if (!rifle && part == 0)
            {
                rest = basePoint + new Vector3(.2f, -.1f, .5f);
                Palm(hand, rest, Quaternion.identity);
                rifle = Items.SpawnItem(new CombatItems().TrialItem("extref://footlong.base/M4A1"), rest, Quaternion.identity).GetComponent<FirearmBase>();
                if (!rifle.GetMagazineWell(0).TryInsertMagazine(MagazineFor(rifle).GetComponent<Magazine>(), 1, true)) throw new InvalidOperationException("The magazine did not seat.");
                hand.ForceGrab(rifle.interactable.Root, rifle.mainGrip, InteractionHand.GrabInput.Grip);
                return false;
            }
            var mine = Holding(hand);
            float wait = now - partAt;
            var at = rest;
            if (part == 6 && Handovers.Joined != 0) aimed = aimed == default ? rest + Vector3.back * 1.1f : aimed;
            if (part == 6 && aimed != default) at = Vector3.Lerp(rest, aimed, launchAt == 0 ? 0 : (now - launchAt) / 350f);
            Palm(hand, at, Quaternion.identity);
            if (mine) hand.doNotDrop.Set(1);
            switch (part)
            {
                case 0:
                    if (Handovers.Joined == 0) { if (mine && wait > 1500) aimed = mine.transform.forward; return false; }
                    if (Vector3.Angle(aimed, mine.transform.forward) < 5) return false;
                    Went(now, $"the guest's hand turned the host's rifle by {Vector3.Angle(aimed, mine.transform.forward):F0} degrees");
                    return false;
                case 1:
                    if (mine) return false;
                    if (Handovers.Slipped != 1) throw new InvalidOperationException("The rifle left the host some other way.");
                    Went(now, "the guest pulled the rifle away");
                    return false;
                case 2:
                    if (mine && wait > 1000) { rifle = mine; Went(now, "the host took the firing grip back"); return false; }
                    if (Theirs && wait > 2500) Press(Side.Right, Theirs.Shown.TransformPoint(Theirs.Template.InverseTransformPoint(Theirs.Gun.mainGrip.transform.position)), now);
                    return false;
                case 3:
                    if (mine is SelfLoadingFirearm auto) mostBolt = Mathf.Max(mostBolt, auto.GetCyclicBolt(0).PosNrm);
                    if (Handovers.Worked == 0 || mostBolt < .7f) return false;
                    Went(now, "the guest pulled the charging handle");
                    return false;
                case 4:
                    if (Handovers.Unloaded == 0) return false;
                    if (mine.GetMagazineWell(0).CurrentMagazine) throw new InvalidOperationException("The magazine is still in.");
                    Went(now, "the guest took the magazine");
                    return false;
                case 5:
                    if (Handovers.Loaded == 0) return false;
                    if (!mine.GetMagazineWell(0).CurrentMagazine) throw new InvalidOperationException("The magazine did not go in.");
                    Went(now, "the guest loaded the rifle");
                    aimed = default;
                    launchAt = 0;
                    return false;
                case 6:
                    if (Handovers.Joined != 0 && launchAt == 0) launchAt = now + 700;
                    if (launchAt == 0 || Handovers.Joined != 0) return false;
                    if (!mine || Handovers.Slipped != 2) throw new InvalidOperationException("The guest's hand came off some other way.");
                    CheckLatch();
                    Went(now, "the host pulled the rifle free");
                    return false;
                default:
                    return wait > 1500;
            }
        }

        private bool GuestGrip(long now)
        {
            var hand = player.RightInteractionHand;
            var mine = Holding(hand);
            var gun = Theirs;
            float wait = now - partAt;
            if (mine) hand.doNotDrop.Set(1);
            Vector3 On(GrabPoint point) => gun.Shown.TransformPoint(gun.Template.InverseTransformPoint(point.transform.position));
            GrabPoint Fore() => SharedItems.Foregrips(gun.Gun.gameObject, gun.Gun.mainGrip)?.OrderByDescending(p => gun.Template.InverseTransformPoint(p.transform.position).z).First();
            switch (part)
            {
                case 0:
                case 6:
                {
                    if (part == 0 && (!gun || wait < 3000)) { if (!gun) partAt = now; return false; }
                    if (Handovers.Helping == 0 && launchAt == 0)
                    {
                        if (!gun) return false;
                        rest = On(Fore());
                        Palm(hand, rest, Quaternion.identity);
                        Press(Side.Right, rest, now);
                        return false;
                    }
                    if (launchAt == 0) launchAt = now;
                    if (part == 6)
                    {
                        if (Handovers.Helping != 0) return false;
                        if (mine) throw new InvalidOperationException("The guest won against the stronger pull.");
                        Went(now, "the guest's hand slipped off");
                        return false;
                    }
                    Palm(hand, rest + Vector3.up * Mathf.Min(.12f, (now - launchAt) / 4000f), Quaternion.identity);
                    if (now - launchAt < 2500) return false;
                    aimed = hand.ControllerRefTransform().position;
                    Went(now, "the guest steered");
                    // The hand stays closed for the pull.
                    Handovers.TrialGrip = Handovers.TrialSide = Side.Right;
                    return false;
                }
                case 1:
                    Handovers.TrialSide = Side.Right;
                    Handovers.TrialGrip = Side.Right;
                    // The grab opens the hand for a moment; this part keeps it closed.
                    if (!mine) Palm(hand, Vector3.Lerp(aimed, basePoint + new Vector3(.2f, .95f, .5f), wait / 300f), Quaternion.identity);
                    if (!mine) return false;
                    Went(now, "the guest holds the rifle");
                    return false;
                case 2:
                    if (mine) { Palm(hand, basePoint + new Vector3(-.2f, -.1f, .6f), Quaternion.identity); return false; }
                    if (Handovers.Holding != 0) return false;
                    Went(now, "the host has the rifle again");
                    launchAt = 0;
                    return false;
                case 3:
                {
                    if (!gun || wait < 2500) return false;
                    if (Handovers.Helping == 0 && launchAt == 0)
                    {
                        var handle = SharedSlide.Handles((SelfLoadingFirearm)gun.Gun).First();
                        rest = On(handle);
                        Palm(hand, rest, Quaternion.identity);
                        Press(Side.Right, rest, now);
                        return false;
                    }
                    if (launchAt == 0) launchAt = now;
                    float back = Mathf.Clamp01((now - launchAt - 500) / 800f) * .11f;
                    Palm(hand, rest - gun.Shown.forward * back, Quaternion.identity);
                    if (now - launchAt < 2500) return false;
                    Went(now, "the guest let the charging handle go");
                    launchAt = 0;
                    return false;
                }
                case 4:
                {
                    if (SharedItems.Primary(hand.HoldingInteractable) is { } got && got && got.GetComponent<Magazine>())
                    {
                        hand.doNotDrop.Set(1);
                        spareMagazine = got;
                        Went(now, "the guest holds the magazine");
                        launchAt = 0;
                        return false;
                    }
                    if (!gun || wait < 2000) return false;
                    if (Handovers.Helping == 0 && launchAt == 0)
                    {
                        var well = gun.Template.GetComponentInChildren<MagazineWell>(true);
                        rest = gun.Shown.TransformPoint(gun.Template.InverseTransformPoint(well.transform.position)) - gun.Shown.up * .1f;
                        Palm(hand, rest, Quaternion.identity);
                        Press(Side.Right, rest, now);
                        return false;
                    }
                    if (launchAt == 0) launchAt = now;
                    Palm(hand, rest - gun.Shown.up * Mathf.Min(.2f, (now - launchAt) / 3000f), Quaternion.identity);
                    if (now - launchAt > 5000) { launchAt = 0; Handovers.TrialGrip = Handovers.TrialSide = Side.None; }
                    return false;
                }
                case 5:
                {
                    if (!spareMagazine || !hand.IsHoldingSomething)
                    {
                        if (Handovers.Holding != 0) return false;
                        Went(now, "the guest pushed the magazine in");
                        launchAt = 0;
                        return false;
                    }
                    hand.doNotDrop.Set(1);
                    if (!gun || wait < 1500) return false;
                    var into = gun.Shown.TransformPoint(gun.Template.InverseTransformPoint(gun.Template.GetComponentInChildren<MagazineWell>(true).transform.position));
                    Tracked(hand).position += into - spareMagazine.transform.position;
                    return false;
                }
                default:
                    return wait > 1500;
            }
        }
    }
}
