using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Ballistics;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    // Two players and the doors of a raid: glass to look and shoot through, metal that falls in pieces, wings that both
    // slide by hand, a button that is shot off, a locked door that only two can pull open, and doors that are run down.
    public sealed partial class PresencePlugin
    {
        private bool doorQuiet;
        private IEnumerator DoorCalm()
        {
            doorQuiet = true;
            while (doorQuiet && player) { ClearForTrial(clock.ElapsedMilliseconds); yield return null; }
        }

        private sealed class Brushed : MonoBehaviour
        {
            private readonly HashSet<string> met = new HashSet<string>();
            internal int Steps;
            private static string Way(Transform at) => at.parent ? Way(at.parent) + "/" + at.name : at.name;
            private void OnCollisionStay(Collision hit)
            {
                if (hit.contactCount > 0 && met.Add(hit.collider.name)) Debug.Log($"[Doors] {name} touches {Way(hit.collider.transform)}, body {(hit.rigidbody ? hit.rigidbody.name + " fixed=" + hit.rigidbody.isKinematic : "none")}, size {hit.collider.bounds.size}, with {hit.GetContact(0).thisCollider.name}, normal {hit.GetContact(0).normal}, deep {hit.GetContact(0).separation:F3}.");
            }
            private void FixedUpdate()
            {
                if (Steps-- <= 0) return;
                var body = GetComponent<Rigidbody>();
                Debug.Log($"[Doors] {name} step: at {transform.localPosition.x:F4} v={body.linearVelocity} fixed={body.isKinematic} damp={body.linearDamping} mass={body.mass} bounds={body.constraints}");
            }
        }

        private IEnumerator Works(DoorPieces.Leaves door, bool open, string what)
        {
            foreach (var leaf in door.Wings) (leaf.gameObject.GetComponent<Brushed>() is { } old && old ? old : leaf.gameObject.AddComponent<Brushed>()).Steps = 6;
            if (open) door.Door.Open(); else door.Door.Close();
            float began = Time.time;
            yield return Rest(.2f);
            for (int i = 0; i < 40 && door.Door.Animating; i++) yield return Rest(.2f);
            bool good = open ? door.Door.IsFullyOpen : door.Door.IsFullyClosed;
            Debug.Log($"[Doors] {what}: {(open ? "open" : "shut")}={good} after {Time.time - began:F1} s, {string.Join(" ", door.Wings.Select(w => w.transform.localPosition.x.ToString("F2")))}.");
            if (!good) workFaults++;
        }
        private int workFaults;

        private sealed class Catcher : MonoBehaviour, IGetHit
        {
            internal float Energy;
            internal int Hits;
            public void OnHit(in HitSummary hit) { if (hit.Hits.Length == 0) return; Energy = Mathf.Max(Energy, hit.TotalEnergy); Hits++; }
            public void OnExit(in HitSummary hit) { }
        }

        private void ShootDoor(ItemRoundDef round, Vector3 from, Vector3 at, float speed) =>
            Ballistics.Instance.Spawn(round.ProjectileDef.Baked(), (at - from).normalized * speed).WithPosition(from).WithSource(player.GetDamageSource());

        private static string Pieces(DoorPieces.Leaves door) => string.Join("/", door.Wings.Select(w => string.Concat(w.Gone.Select(g => g ? "1" : "0"))));

        // Where somebody can stand in front of it, on both sides.
        private static bool Roomy(DoorPieces.Leaves door, out Vector3 floor)
        {
            floor = default;
            var through = DoorSmash.Through(door.Door);
            var middle = door.Door.transform.position;
            foreach (float side in new[] { -1f, 1f })
            {
                if (!Physics.Raycast(middle + through * side * 2.2f + Vector3.up * 1.2f, Vector3.down, out var below, 2, 1 | LayerMask.GetMask("Environment"), QueryTriggerInteraction.Ignore)) return false;
                if (Mathf.Abs(below.point.y - middle.y) > .15f || Physics.CheckCapsule(below.point + Vector3.up * .5f, below.point + Vector3.up * 1.7f, .3f, 1 | LayerMask.GetMask("Environment"), QueryTriggerInteraction.Ignore)) return false;
                if (Physics.Raycast(below.point + Vector3.up * 1.2f, -through * side, out var wall, 2.1f, 1 | LayerMask.GetMask("Environment"), QueryTriggerInteraction.Ignore) && !wall.collider.GetComponentInParent<Door>()) return false;
                if (side < 0) floor = below.point;
            }
            return true;
        }

        private IEnumerator DoorRun()
        {
            var pieces = campaign.Doors.Pieces;
            yield return Until(() => pieces.On && pieces.All.All(d => d.Counted || !d.Door), "the doors do not get ready", 60);
            yield return Rest(2);
            RaidPass($"has {pieces.All.Sum(d => d.Wings.Length)} wings that break, {pieces.All.Sum(d => d.Wings.Count(w => w.Handle))} with a handle from {DoorPieces.GripFrom}");
            if (guest) yield return DoorGuest(pieces, Other("host")); else yield return DoorHost(pieces, Other("guest"));
        }

        private IEnumerator Frames(string what)
        {
            var took = new List<float>();
            yield return Rest(.5f);
            for (int i = 0; i < 150; i++) { yield return null; took.Add(Time.unscaledDeltaTime * 1000); }
            took.Sort();
            Debug.Log($"[Doors] Frames {what}: middle {took[75]:F1} ms, slowest tenth {took[135]:F1} ms.");
        }

        private IEnumerator DoorHost(DoorPieces pieces, ulong other)
        {
            StartCoroutine(DoorCalm());
            foreach (var bots in campaign.Raid.Bots) foreach (var bot in bots.Members.ToArray()) if (bot.Alive) bot.Body.gameObject.SetActive(false);
            DoorPieces.Leaves Pick(string kind, bool locked, params DoorPieces.Leaves[] not) => pieces.All.FirstOrDefault(d => d.Door && !not.Contains(d) && d.Wings.Length == 2 && d.Door.name.Contains(kind) &&
                d.Door.IsLocked == locked && d.Door.IsFullyClosed && d.Button && (DoorSmash.Spared == null || !DoorSmash.Spared(d.Door)) && Roomy(d, out _));
            var door = Pick("BigWindows", false);
            var solid = Pick("Metal", false, door) ;
            var third = Pick("Metal", false, door, solid);
            var locked = Pick("", true);
            RaidNeed(door != null && solid != null && third != null && locked != null, $"doors are missing: {door != null} {solid != null} {third != null} {locked != null}");
            Roomy(door, out var floor);
            var through = DoorSmash.Through(door.Door);
            var side = Vector3.Cross(Vector3.up, through);
            Stand(floor, through);
            Tell("door", $"{door.Index} {solid.Index} {third.Index} {locked.Index}");
            yield return Await("guest", "stands");
            yield return Rest(1.5f);
            var wing = door.Wings[0];
            var pane = wing.transform.TransformPoint(wing.Shape.Out.MultiplyPoint3x4(new Vector3(wing.Shape.Window.Value.center.x, wing.Shape.Window.Value.center.y, 0)));
            var metal = wing.World(wing.Shape.Cuts.First(c => !c.Glass && c.Middle.y > .6f && c.Middle.y < 1.6f && Mathf.Abs(wing.World(c).x + wing.World(c).z) < 1e9f));
            void Picture(string name, float back = 2.6f) => StashPanel.Capture(door.Door.transform.position - through * back + side * .5f + Vector3.up * 1.6f, wing.transform, name, 0, 2, 75);
            var eye = door.Door.transform.position - through * 1.6f + Vector3.up * 1.5f;
            StashPanel.Capture(eye, door.Button.transform, "door-1-glass.png", 0, 2, 92);

            // Everybody can look through the glass, and nobody through the metal.
            int walls = LayerMask.GetMask("Environment");
            RaidNeed(!Physics.Linecast(pane - through, pane + through, walls, QueryTriggerInteraction.Ignore) && Physics.Linecast(metal - through, metal + through, walls, QueryTriggerInteraction.Ignore), "the guards' eyes do not go through the glass only");
            RaidNeed(!DoorFire.Shut(pane - through, pane + through) && DoorFire.Shut(metal - through, metal + through), "the bosses' eyes do not go through the glass only");
            RaidNeed(wing.Clear && door.Portal && !door.Portal.closed, $"the glass is not clear: {wing.Clear}, room behind {(door.Portal ? !door.Portal.closed : (bool?)null)}");
            RaidPass("sees through the glass, and so do guards and bosses");
            yield return Frames("with clear glass");
            pieces.TrialFrost(true);
            yield return Frames("with frosted glass");
            pieces.TrialFrost(false);

            // Bullets. Behind the door something counts what comes through.
            var pistol = items.TrialItem("extref://footlong.base/Round_9x19mm_FMJ_115gr").GetProperty<ItemRoundDef>();
            var rounds = ContentLoadManager.GetAssetsOfType<ItemDef>().Where(d => d && d.name.StartsWith("Round_556", System.StringComparison.Ordinal) || d && d.name.StartsWith("Round_5_56", System.StringComparison.Ordinal) || d && d.name.StartsWith("Round_762", System.StringComparison.Ordinal)).ToArray();
            var rifle = rounds.Select(d => d.GetProperty<ItemRoundDef>()).FirstOrDefault(r => r != null);
            RaidNeed(rifle != null, "no rifle round");
            var plate = new GameObject("Trial catcher");
            plate.transform.position = door.Door.transform.position + through * .9f + Vector3.up * 1.2f;
            plate.transform.rotation = Quaternion.LookRotation(through);
            plate.AddComponent<BoxCollider>().size = new Vector3(3, 2.6f, .1f);
            var caught = plate.AddComponent<Catcher>();
            int lost = wing.Lost;
            ShootDoor(pistol, pane - through * 1.5f, pane, 380);
            yield return Until(() => wing.Lost > lost, "a bullet does not break the glass", 5);
            yield return Rest(.4f);
            RaidNeed(wing.Lost - lost <= 3 && caught.Hits > 0 && caught.Energy > 250, $"glass: {wing.Lost - lost} pieces, {caught.Energy:F0} J came through");
            RaidPass($"shot {wing.Lost - lost} triangle out of the glass, and {caught.Energy:F0} J went on");
            caught.Energy = 0; caught.Hits = 0;
            int shots = 0;
            lost = wing.Lost;
            while (wing.Lost == lost && shots < 14) { ShootDoor(pistol, metal - through * 1.5f, metal, 380); shots++; yield return Rest(.25f); }
            float pistolThrough = caught.Energy;
            RaidNeed(wing.Lost > lost && shots is >= 3 and <= 8, $"metal took {shots} rounds of 9 mm");
            var other2 = door.Wings[1];
            var fresh = other2.World(other2.Shape.Cuts.First(c => !c.Glass && c.Middle.y > .6f && c.Middle.y < 1.6f));
            caught.Energy = 0;
            for (int i = 0; i < 3; i++) { ShootDoor(rifle, fresh - through * 1.5f, fresh, 900); yield return Rest(.3f); Debug.Log($"[Doors] {rounds.First(d => d.GetProperty<ItemRoundDef>() == rifle).name}, round {i + 1}: {caught.Energy:F0} J behind the metal, {other2.Lost} pieces gone."); }
            float rifleThrough = caught.Energy;
            RaidNeed(pistolThrough < 60 && rifleThrough > 300, $"through metal: 9 mm {pistolThrough:F0} J, rifle {rifleThrough:F0} J");
            RaidPass($"broke metal with {shots} rounds of 9 mm that stayed in it. A rifle round came out with {rifleThrough:F0} J");
            // The guest has heard nothing so far, like somebody who comes late.
            var fifth = Pick("Metal", false, door, solid, third);
            RaidNeed(fifth != null, "no door for the late one");
            pieces.LoseButton(fifth, through);
            for (float until = Time.time + 1; Time.time < until;) { pieces.Drag(fifth, fifth.Wings[1], .4f, session.LocalId); yield return null; }
            Tell("before", $"{fifth.Index}");
            yield return Await("guest", "late", 20);
            pieces.TrialAgain();
            yield return Await("guest", "caught", 20);
            for (int i = 0; i < 12; i++) { var at = pane + side * Random.Range(-.3f, .3f) + Vector3.up * Random.Range(-.6f, .6f); ShootDoor(rifle, at - through * 1.5f, at, 900); yield return null; }
            yield return Rest(1);
            Destroy(plate);
            StashPanel.Capture(eye, door.Button.transform, "door-2-shot.png", 0, 2, 92);
            Tell("shot", Pieces(door));
            yield return Await("guest", "same", 30);
            yield return Until(() => pieces.Flying <= pieces.Lying / 8, $"{pieces.Flying} pieces do not lie still, {pieces.Lying} do", 25);
            RaidPass($"has {pieces.Lying} pieces asleep on the floor, {pieces.Flying} still move");

            // By hand.
            Roomy(solid, out floor);
            through = DoorSmash.Through(solid.Door);
            Stand(floor + through * 1.5f, through);
            yield return Works(solid, true, "Never touched");
            yield return Works(solid, false, "Never touched");
            Tell("slide");
            yield return Await("guest", "beside");
            yield return Rest(1);
            wing = solid.Wings[0];
            RaidNeed(wing.Handle, "there is no handle");
            var hand = player.RightInteractionHand;
            // The simulated hand has no body of its own to put down again.
            var fist = hand.collider;
            hand.collider = null;
            var grip = wing.Handle.transform.position - through * .05f;
            void Reach(float share)
            {
                // Without a headset the hand goes back to its place every frame.
                DoorPieces.TrialPalm = grip + wing.transform.parent.TransformVector(wing.Slide) * share;
                hand.transform.position += DoorPieces.TrialPalm.Value - hand.animator.GetUnanimatedPalmPosition();
            }
            Reach(0);
            hand.ForceGrab(wing.Handle);
            for (int i = 0; i < 20; i++) { Reach(0); yield return null; }
            RaidNeed(hand.HoldingInteractable == wing.Handle, "the hand does not hold the door");
            StashPanel.Capture(solid.Door.transform.position - through * 1.1f + Vector3.up * 1.5f + Vector3.Cross(Vector3.up, through) * .35f, wing.Handle.transform, "door-3-hand.png", 0, 2, 70);
            for (float began = Time.time; Time.time < began + 1.5f;) { Reach(.3f * Mathf.Clamp01(Time.time - began)); yield return null; }
            Debug.Log($"[Doors] The hand has pulled it to {wing.At:F2}, holds={hand.HoldingInteractable == wing.Handle}.");
            hand.ForceDrop();
            hand.collider = fist;
            DoorPieces.TrialPalm = null;
            RaidNeed(Mathf.Abs(wing.At - .3f) < .01f && !solid.Door.IsOpen, $"it stands at {wing.At:F2}");
            yield return Rest(1);
            RaidNeed(Mathf.Abs(wing.At - .3f) < .01f, "it does not stay where it was left");
            StashPanel.Capture(solid.Door.transform.position - through * 1.6f + Vector3.up * 1.5f, solid.Button.transform, "door-4-peek.png", 0, 2, 75);
            Tell("ajar");
            yield return Await("guest", "opened", 30);
            yield return Until(() => solid.Door.IsFullyOpen && !solid.Manual, $"the guest's hands do not open it: open={solid.Door.IsOpen} by hand={solid.Manual} {string.Join(" ", solid.Wings.Select(w => w.At.ToString("F2")))}", 10);
            RaidPass("slid a door, left it ajar, and the guest opened it by hand");
            yield return Works(solid, false, "Slid by hand before");
            RaidNeed(workFaults == 0, "a door does not work with its button any more");
            pieces.LoseButton(solid, through);
            yield return Rest(.5f);
            solid.Door.AgentOpen();
            yield return Until(() => solid.Door.IsFullyOpen, "enemies cannot open a door without its button", 10);
            Tell("button");
            yield return Await("guest", "nobutton", 20);
            RaidPass("lost the button, and enemies still open the door");

            // A lock.
            bool vault = locked.Door.IsLocked;
            int rang = DoorPieces.Rang, calls = BreakIn.Calls, forced = DoorPieces.Forced;
            for (float until = Time.time + 3; Time.time < until;) { pieces.Drag(locked, locked.Wings[0], .5f, session.LocalId); yield return null; }
            RaidNeed(vault && locked.Door.IsLocked && locked.Wings[0].At < .03f, "one player alone pulls a locked door open");
            RaidPass("cannot pull a locked door open alone");
            Tell("pull");
            for (float until = Time.time + 12; locked.Door.IsLocked && Time.time < until;) { pieces.Drag(locked, locked.Wings[0], .5f, session.LocalId); yield return null; }
            RaidNeed(!locked.Door.IsLocked && DoorPieces.Forced == forced + 1, "two players together do not pull it open");
            RaidNeed(DoorPieces.Rang == rang + 1 && BreakIn.Calls == calls + 1, "no alarm");
            yield return Await("guest", "alarm", 20);
            RaidPass("pulled a locked door open with the guest, and the alarm called the bosses");

            // Too fast to stop.
            Roomy(third, out floor);
            through = DoorSmash.Through(third.Door);
            Stand(floor, through);
            yield return Rest(1);
            int crashed = DoorPieces.Crashed;
            for (float until = Time.time + 2; DoorPieces.Crashed == crashed && Time.time < until;) { player.CharacterController.Velocity = through * 5.5f; yield return new WaitForFixedUpdate(); }
            RaidNeed(!DoorSmash.Is(third.Door), "a walk breaks a door");
            Stand(floor, through);
            yield return Rest(.5f);
            for (float until = Time.time + 2; DoorPieces.Crashed == crashed && Time.time < until;) { player.CharacterController.Velocity = through * 7; yield return new WaitForFixedUpdate(); }
            for (int i = 0; i < 25; i++) { player.CharacterController.Velocity = through * 7; yield return new WaitForFixedUpdate(); }
            RaidNeed(DoorSmash.Is(third.Door), "a run does not break it");
            float past = Vector3.Dot(player.transform.position - third.Door.transform.position, through);
            StashPanel.Capture(third.Door.transform.position - through * 2.8f + Vector3.up * 1.6f, third.Door.transform, "door-5-run.png", 0, 2, 80);
            RaidNeed(past > .4f, $"the door still holds the runner, {past:F1} m");
            Tell("ran");
            yield return Await("guest", "sawrun", 20);
            RaidPass($"ran through a door and was {past:F1} m behind it");
            yield return Await("guest", "ran", 40);
            RaidNeed(DoorSmash.Is(door.Door), "the guest's run breaks nothing here");
            RaidPass("saw the guest run through a door");
            doorQuiet = false;
        }

        private IEnumerator DoorGuest(DoorPieces pieces, ulong other)
        {
            yield return Await("host", "door", 60);
            var doors = Numbers(Said("host", "door")).Select(n => pieces.All[(int)n]).ToArray();
            var (door, solid, third, locked) = (doors[0], doors[1], doors[2], doors[3]);
            var through = DoorSmash.Through(door.Door);
            Roomy(door, out var floor);
            Stand(floor - through * .6f + Vector3.Cross(Vector3.up, through) * .9f, through);
            DoorPieces.Deaf = true;
            Tell("stands");
            yield return Await("host", "before", 120);
            var fifth = pieces.All[(int)Numbers(Said("host", "before"))[0]];
            RaidNeed(!fifth.NoButton && !Pieces(door).Contains("1"), "the late guest knows it already");
            DoorPieces.Deaf = false;
            Tell("late");
            yield return Until(() => fifth.NoButton && Mathf.Abs(fifth.Wings[1].At - .4f) < .02f && Pieces(door).Count(c => c == '1') >= 3, $"the late guest does not catch up: button gone={fifth.NoButton}", 10);
            RaidPass($"came late and caught up: {Pieces(door).Count(c => c == '1')} pieces, a lost button and a door left ajar");
            Tell("caught");
            yield return Await("host", "shot", 120);
            string there = Said("host", "shot");
            yield return Until(() => Pieces(door) == there, "other pieces are missing here", 15);
            yield return Rest(.5f);
            StashPanel.Capture(door.Door.transform.position - through * 1.6f + Vector3.up * 1.5f, door.Button.transform, "door-2-guest.png", 0, 2, 92);
            RaidPass($"misses the same {there.Count(c => c == '1')} pieces as the host");
            Tell("same");
            yield return Await("host", "slide", 60);
            Roomy(solid, out floor);
            through = DoorSmash.Through(solid.Door);
            Stand(floor + Vector3.Cross(Vector3.up, through) * .8f, through);
            Tell("beside");
            yield return Await("host", "ajar", 40);
            yield return Until(() => Mathf.Abs(solid.Wings[0].At - .3f) < .02f, $"the door is not ajar here: {solid.Wings[0].At:F2}", 5);
            RaidPass("sees the door the host left ajar");
            for (float until = Time.time + 1.5f; Time.time < until;) { foreach (var wing in solid.Wings) pieces.Drag(solid, wing, 1, session.LocalId); yield return null; }
            Tell("opened");
            yield return Await("host", "button", 40);
            yield return Until(() => solid.NoButton && solid.Door.IsFullyOpen, $"the button is still here, open={solid.Door.IsOpen}", 5);
            Tell("nobutton");
            yield return Await("host", "pull", 40);
            int rang = DoorPieces.Rang;
            for (float until = Time.time + 12; locked.Door.IsLocked && Time.time < until;) { pieces.Drag(locked, locked.Wings[1], .5f, session.LocalId); yield return null; }
            yield return Until(() => !locked.Door.IsLocked && DoorPieces.Rang > rang, $"locked={locked.Door.IsLocked}, sirens {DoorPieces.Rang}", 6);
            RaidPass("pulled the locked door open with the host and hears the alarm");
            Tell("alarm");
            yield return Await("host", "ran", 60);
            yield return Until(() => DoorSmash.Is(third.Door), "the host's run broke nothing here", 5);
            Tell("sawrun");
            Roomy(door, out floor);
            through = DoorSmash.Through(door.Door);
            Stand(floor, through);
            yield return Rest(1);
            for (float until = Time.time + 2; !DoorSmash.Is(door.Door) && Time.time < until;) { player.CharacterController.Velocity = through * 7; yield return new WaitForFixedUpdate(); }
            RaidNeed(DoorSmash.Is(door.Door), "a run does not break a door here");
            yield return Rest(1.5f);
            RaidPass("ran through a door");
            Tell("ran");
        }
    }
}
