using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Ballistics;
using Footlong.Content;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    // Two players and the doors of a raid: glass to look and shoot through, metal that falls whole, wings that both
    // slide by hand, a button that is shot off, a locked door that only two can pull open, and doors that are run down.
    public sealed partial class PresencePlugin
    {
        private bool doorQuiet;
        private IEnumerator DoorCalm()
        {
            doorQuiet = true;
            while (doorQuiet && player)
            {
                ClearForTrial(clock.ElapsedMilliseconds);
                var list = Singleton<AIManager>.I.sosigs;
                for (int i = list.Count - 1; i >= 0; i--) if (!list[i]) list.RemoveAt(i);
                yield return null;
            }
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

        private IEnumerator ProbePane(DoorPieces.Wing wing, Vector3 direction, int layer)
        {
            var hole = wing.Shape.Window.Value;
            var middle = wing.Panel.TransformPoint(wing.Shape.Out.MultiplyPoint3x4(new Vector3(hole.center.x, hole.center.y, (wing.Shape.PaneLow + wing.Shape.PaneHigh) / 2)));
            var probe = new GameObject("Body contact trial") { layer = layer };
            probe.transform.position = middle - direction * .18f;
            var ball = probe.AddComponent<SphereCollider>();
            ball.radius = .045f;
            var body = probe.AddComponent<Rigidbody>();
            body.useGravity = false;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            for (float until = Time.fixedTime + .45f; Time.fixedTime < until;)
            {
                body.linearVelocity = direction * 1.5f;
                yield return new WaitForFixedUpdate();
            }
            float offset = Vector3.Dot(body.position - middle, direction);
            Destroy(probe);
            RaidNeed(offset < -.02f && offset > -.13f && wing.Lost == 0, $"body layer {layer} went through glass or broke it, offset {offset}");
            RaidPass($"glass blocked sustained contact on NPC and ragdoll layer {layer}");
        }

        private void CheckGlass(DoorPieces.Wing wing)
        {
            if (!wing.GlassPart) return;
            Physics.SyncTransforms();
            var direction = wing.Panel.TransformDirection(wing.Shape.Out.MultiplyVector(Vector3.forward)).normalized;
            int mask = player.CharacterController.Motor.CollidableLayers;
            for (int i = wing.Shape.MetalParts; i < wing.Gone.Length; i++)
            {
                var center = wing.World(wing.Shape.Cuts[i]);
                var blocked = Physics.SphereCastAll(center - direction * .12f, .005f, direction, .24f, mask, QueryTriggerInteraction.Ignore)
                    .Any(h => h.collider.gameObject == wing.Barrier);
                RaidNeed(blocked == wing.There(i), $"body collision on pane {i} blocked={blocked} intact={wing.There(i)} fallen={wing.Fallen}");
            }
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
            Debug.Log($"[Doors] Motor mask {player.CharacterController.Motor.CollidableLayers.value}, glass layer {wing.GlassPart.layer}, frame {wing.gameObject.layer}, radius {player.CharacterController.Motor.Capsule.radius}.");
            var metal = wing.World(wing.Shape.Cuts.First(c => !c.Glass && c.Middle.y > .6f && c.Middle.y < 1.6f && Mathf.Abs(wing.World(c).x + wing.World(c).z) < 1e9f));
            CheckGlass(wing);
            var link = campaign.Raid.Bots.SelectMany(s => s.Members).First(m => m.Alive).Body.body.links[2];
            yield return ProbePane(wing, through, link.gameObject.layer);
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
            StashPanel.Capture(eye, door.Button.transform, "door-original.png", 0, 2, 92);
            pieces.TrialFrost(false);
            yield return Until(() => wing.Clear, "the pane stayed frosted", 3);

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
            var clear = wing.PaneLook.sharedMaterial;
            RaidNeed(wing.Clear && clear != wing.Frosted[0] && clear.GetTexture("_BaseMap")?.name == "Co-op window wire", "the original wire pattern is missing");
            var shardSpeeds = new List<float>();
            var shotWay = through;
            pieces.InspectShards = (body, panel) => shardSpeeds.Add(Vector3.Dot(shotWay, body.linearVelocity));
            int lost = wing.Lost;
            ShootDoor(pistol, pane - through * 1.5f, pane, 380);
            yield return Until(() => wing.Lost > lost, "a bullet does not break the glass", 5);
            yield return Rest(.4f);
            RaidNeed(wing.Lost - lost <= 3 && caught.Hits > 0 && caught.Energy > 250, $"glass: {wing.Lost - lost} pieces, {caught.Energy:F0} J came through");
            RaidPass($"shot {wing.Lost - lost} triangle out of the glass, and {caught.Energy:F0} J went on");
            RaidNeed(shardSpeeds.Count > 0 && shardSpeeds.All(v => v > 0), "pistol fragments flew backwards");
            shardSpeeds.Clear();
            caught.Energy = 0; caught.Hits = 0;
            RaidNeed(wing.FrameHurt == 0, "glass damaged the frame");
            lost = wing.Lost;
            for (int i = 0; i < 4; i++) { ShootDoor(pistol, metal - through * 1.5f, metal, 380); yield return Rest(.25f); }
            float pistolThrough = caught.Energy;
            RaidNeed(wing.Lost == lost && wing.FrameHurt > 1500 && !DoorSmash.Is(door.Door), $"metal took {wing.FrameHurt:F0} J");
            CheckGlass(wing);
            var other2 = door.Wings[1];
            var impact = other2.World(other2.Shape.Cuts.First(c => c.Glass));
            for (int i = 0; i < 20; i++) pieces.Hit(other2, impact, 30, through, physical: true);
            yield return Rest(.3f);
            RaidNeed(other2.Hurt.All(h => h == 0), "repeated taps accumulated");
            pieces.Hit(other2, impact, 149, through, physical: true);
            yield return Rest(.3f);
            RaidNeed(other2.Lost == 0, "reinforced glass broke below 150 J");
            var strong = other2.World(other2.Shape.Cuts.Last(c => c.Glass));
            pieces.Hit(other2, strong, 150, through, physical: true);
            yield return Until(() => other2.Lost > 0, "hard strike did not break reinforced glass", 3);
            CheckGlass(other2);
            RaidPass("reinforced glass ignored taps and broke at 150 J");
            int afterStrike = other2.Lost;
            var fresh = other2.World(other2.Shape.Cuts.First(c => !c.Glass && c.Middle.y > .6f && c.Middle.y < 1.6f));
            caught.Energy = 0;
            ShootDoor(rifle, fresh - through * 1.5f, fresh, 900);
            yield return Rest(.4f);
            float rifleThrough = caught.Energy;
            RaidNeed(pistolThrough < 60 && rifleThrough > 300 && other2.Lost == afterStrike && !DoorSmash.Is(door.Door), $"through metal: 9 mm {pistolThrough:F0} J, rifle {rifleThrough:F0} J");
            RaidPass($"metal stayed whole, 9 mm behind it {pistolThrough:F0} J, rifle {rifleThrough:F0} J");
            // The guest has heard nothing so far, like somebody who comes late.
            var fifth = Pick("Metal", false, door, solid, third);
            RaidNeed(fifth != null, "no door for the late one");
            pieces.LoseButton(fifth, fifth.Button.transform.position);
            DoorPieces.TrialStays = true;
            for (float until = Time.time + 1; Time.time < until;) { pieces.Drag(fifth, fifth.Wings[1], .4f, session.LocalId); yield return null; }
            Tell("before", $"{fifth.Index}");
            yield return Await("guest", "late", 20);
            pieces.TrialAgain();
            yield return Await("guest", "caught", 20);
            DoorPieces.TrialStays = false;
            var target = wing.World(wing.Shape.Cuts.First(c => c.Glass && (c.Middle - wing.Local(pane)).magnitude > .35f));
            shotWay = -through;
            shardSpeeds.Clear();
            ShootDoor(pistol, target + through * .65f, target, 380);
            yield return Until(() => wing.Lost > lost, "the second window hit did not register", 5);
            yield return Rest(1);
            RaidNeed(shardSpeeds.Count > 0 && shardSpeeds.All(v => v > 0), "reverse pistol fragments flew backwards");
            RaidPass("glass follows gunfire from both sides");
            Destroy(plate);
            yield return Rest(.2f);
            foreach (var way in new[] {through, -through})
            {
                shotWay = way;
                shardSpeeds.Clear();
                var center = other2.Shape.Window.Value.center;
                var spot = other2.World(other2.Shape.Cuts.Where((c,i) => c.Glass && other2.There(i))
                    .OrderBy(c => (c.Middle - center).sqrMagnitude).First());
                int before = other2.Lost;
                var tool = Items.SpawnItem(GunTrial.Named("HPoint380_Magazine_8rd"), spot - way * .35f, Quaternion.identity);
                var body = tool.GetComponent<Rigidbody>();
                body.mass = 4;
                body.useGravity = false;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                body.linearVelocity = way * 12;
                yield return Rest(.35f);
                Debug.Log($"[Doors] Strike from {way}, lost {other2.Lost-before}, shard speeds {string.Join(",", shardSpeeds)} item {body.position}, target {spot}.");
                Destroy(tool);
                RaidNeed(other2.Lost > before && shardSpeeds.Count > 0 && shardSpeeds.All(v => v > 0), "physical strike missed or sent fragments back");
            }
            pieces.InspectShards = null;
            RaidPass("glass follows physical strikes from both sides");
            StashPanel.Capture(eye, door.Button.transform, "door-2-shot.png", 0, 2, 92);
            Tell("shot", Pieces(door));
            yield return Await("guest", "same", 30);
            yield return Until(() => pieces.Flying <= pieces.Lying / 8, $"{pieces.Flying} pieces do not lie still, {pieces.Lying} do", 25);
            RaidPass($"has {pieces.Lying} pieces asleep on the floor, {pieces.Flying} still move");

            // A shot on the opposite wing must not finish the first one.
            var one = fifth.Wings[0];
            var two = fifth.Wings[1];
            pieces.Hit(one, one.World(one.Shape.Cuts[0]), DoorPieces.FrameStrength - 1, through);
            yield return Rest(.4f);
            RaidNeed(!DoorSmash.Is(fifth.Door) && one.FrameHurt == 79999 && two.FrameHurt == 0 && fifth.Wings.All(w => w.Lost == 0), $"premature break at {one.FrameHurt} J");
            pieces.Hit(two, two.World(two.Shape.Cuts[0]), 1, through);
            yield return Rest(.4f);
            RaidNeed(!one.Fallen && two.FrameHurt == 1, "damage leaked between panels");
            Tell("miss");
            yield return Await("guest", "miss", 10);
            pieces.Hit(one, one.World(one.Shape.Cuts[0]), 1, through);
            yield return Until(() => one.Fallen && one.FallenFrame, "first panel did not fall at 80000 J", 5);
            RaidNeed(!two.Fallen && two.FrameHurt == 1 && two.Boxes.All(b => b.enabled) && two.HandleLook.activeSelf, "the remaining panel is disabled");
            Tell("half");
            yield return Await("guest", "recover", 10);
            pieces.TrialAgain();
            yield return Await("guest", "half", 20);
            DoorPieces.TrialStays = true;
            for (float until = Time.time + .7f; Time.time < until;) { pieces.Drag(fifth, two, .45f, session.LocalId); yield return null; }
            RaidNeed(two.At > .35f && !two.Fallen && two.FrameHurt == 1, "survivor no longer slides");
            CheckGlass(two);
            DoorPieces.TrialStays = false;
            pieces.Hit(two, two.World(two.Shape.Cuts[0]), 79999, through);
            yield return Until(() => Ran(fifth), "second panel did not fall independently", 5);
            RaidPass("each frame fell independently at 80000 J");
            Tell("frame");
            yield return Await("guest", "frame", 20);

            CheckGlass(one);
            CheckGlass(two);
            var frame = one.FallenFrame;
            yield return Until(() => frame.IsSleeping(), "the fallen door did not sleep", 18);
            RaidNeed(!frame.isKinematic && frame.detectCollisions, "sleep disabled the frame");
            var box = frame.GetComponentsInChildren<BoxCollider>().Where(c => c.enabled && c.gameObject == one.Frame.gameObject).OrderByDescending(b => b.size.sqrMagnitude).First();
            var face = frame.rotation * Vector3.forward;
            if (face.y < 0) face = -face;
            ShootDoor(pistol, box.bounds.center + face * .3f, box.bounds.center, 380);
            yield return Until(() => fifth.PlateHits > 0, "a bullet missed the sleeping frame", 4);
            RaidPass("shot the sleeping door and woke its rigidbody");
            if (one.GlassPart)
            {
                foreach (var cut in one.Shape.Cuts.Where(c => c.Glass)) pieces.Hit(one, one.World(cut), 350, face);
                yield return Until(() => one.Lost == one.Shape.GlassParts, "fallen glass remained", 5);
                CheckGlass(one);
                Tell("empty");
                yield return Await("guest","empty",10);
            }

            // By hand.
            Roomy(solid, out floor);
            through = DoorSmash.Through(solid.Door);
            Stand(floor + through * 1.5f, through);
            yield return Works(solid, true, "Never touched");
            yield return Works(solid, false, "Never touched");
            var blocks = pieces.TrialBlock(solid);
            yield return Works(solid, true, "With broken pieces in the way");
            yield return Works(solid, false, "With broken pieces in the way");
            foreach (var block in blocks) Destroy(block);
            RaidNeed(workFaults == 0, "a broken piece stops a door");
            RaidPass("opens doors over broken pieces");
            Tell("slide");
            yield return Await("guest", "beside");
            yield return Rest(1);
            wing = solid.Wings[0];
            RaidNeed(wing.Handle && wing.Handle.GetComponentsInChildren<MeshRenderer>().Length == 0, "missing seam grip or visible grab bars");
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
            StashPanel.Capture(solid.Door.transform.position - through * .46f + Vector3.up * 1.4f - Vector3.Cross(Vector3.up, through) * .32f, wing.Handle.transform, "door-3-hand.png", 0, 2, 70);
            for (float began = Time.time; Time.time < began + 1.5f;) { Reach(.3f * Mathf.Clamp01(Time.time - began)); yield return null; }
            Debug.Log($"[Doors] The hand has pulled it to {wing.At:F2}, holds={hand.HoldingInteractable == wing.Handle}.");
            RaidNeed(Mathf.Abs(wing.At - .3f) < .02f && !solid.Door.IsOpen, $"it stands at {wing.At:F2}");
            StashPanel.Capture(solid.Door.transform.position - through * 1.6f + Vector3.up * 1.5f - Vector3.Cross(Vector3.up, through) * .75f, wing.Handle.transform, "door-4-peek.png", 0, 2, 75);
            Tell("ajar");
            for (float until = Time.time + 20; !Told("guest", "sawajar") && Time.time < until;) { Reach(.3f); yield return null; }
            RaidNeed(hand.HoldingInteractable == wing.Handle, "the hand lost the door");
            hand.ForceDrop();
            hand.collider = fist;
            DoorPieces.TrialPalm = null;
            string State() => $"open={solid.Door.IsOpen} by hand={solid.Manual} {string.Join(" ", solid.Wings.Select(w => w.At.ToString("F2")))}";
            float let = Time.time;
            yield return Until(() => solid.Door.IsFullyClosed && !solid.Manual, "it does not push back shut: " + State(), 6);
            float back = Time.time - let;
            Tell("shut");
            yield return Until(() => solid.Wings.All(w => w.At > .95f) && solid.Door.IsOpen, "the guest's hands do not open it: " + State(), 20);
            yield return Await("guest", "opened", 30);
            yield return Until(() => solid.Door.IsFullyClosed && !solid.Manual, "it does not push back after the guest: " + State(), 8);
            Tell("shutagain");
            RaidPass($"slid a door, it pushed back shut in {back:F1} s, and the same after the guest opened it by hand");
            yield return Works(solid, false, "Slid by hand before");
            RaidNeed(workFaults == 0, "a door does not work with its button any more");
            var button = FacilityDoors.Position(solid.Button);
            ShootDoor(pistol, button - through * .35f, button, 350);
            yield return Until(() => solid.NoButton, "the round did not disable the control", 4);
            foreach (var control in solid.Controls) control.Press();
            solid.Door.AgentOpen();
            yield return Rest(.5f);
            RaidNeed(solid.Door.IsFullyClosed && solid.Controls.All(c => !DoorPieces.MayPress(c)), "a disabled control opened the door");
            Tell("button");
            yield return Await("guest", "nobutton", 20);
            var npc = campaign.Raid.Bots.SelectMany(group => group.Members).First(b => b.Alive).Body;
            var beside = solid.Door.transform.position + through * 1.1f;
            RaidNeed(NavMesh.SamplePosition(beside, out var approach, 1, NavMesh.AllAreas), "no NPC approach");
            // DoorCalm cleared nearby guards while the squad was disabled. Native
            // NearbySosigCount dereferences every entry as soon as combat resumes.
            var actors = Singleton<AIManager>.I.sosigs;
            for (int i = actors.Count - 1; i >= 0; i--) if (!actors[i]) actors.RemoveAt(i);
            npc.gameObject.SetActive(true);
            Debug.Log($"[Doors] Bot trial at {approach.position}, door {solid.Door.transform.position}.");
            float report = 0;
            for (float until = Time.time + 70; !solid.Wings.Any(w => w.Fallen) && Time.time < until;)
            {
                if ((npc.transform.position - approach.position).sqrMagnitude > .36f)
                {
                    var was = npc.transform.position;
                    npc.brain.Locomotor.nav.Warp(approach.position);
                    npc.body.Teleport(was, npc.transform.position);
                }
                solid.Door.AgentOpen();
                if (Time.time >= report)
                {
                    report = Time.time + 1;
                    Debug.Log($"[Doors] Waiting {solid.WaitingUntil-Time.time:F1} s, bot {npc.transform.position}, chest {npc.body.links[2].transform.position}, active {npc.isActiveAndEnabled}, control {npc.body.FullyInControl}, listed {Singleton<AIManager>.I.sosigs.Contains(npc)}, dead {npc.Dead}.");
                }
                RaidNeed(!solid.Door.IsOpen || solid.Wings.Any(w => w.Fallen), "NPC opened the disabled door");
                yield return new WaitForSeconds(.2f);
            }
            npc.gameObject.SetActive(false);
            RaidNeed(solid.Wings.Count(w => w.Fallen && w.FrameHurt >= 80000) == 1, $"NPC breach damage {string.Join(",", solid.Wings.Select(w => w.FrameHurt))}");
            RaidPass("lost the button, stayed closed until repeated melee knocked one panel down");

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
            CheckResponders(campaign.Raid.Bots.ToArray());
            RaidPass("pulled a locked door open with the guest, and the alarm called the bosses");

            // Two fresh doors, one runner on either side of the seam.
            var left = Pick("Metal", false, door, solid, third, fifth);
            var right = Pick("Metal", false, door, solid, third, fifth, left);
            RaidNeed(left != null && right != null, "missing side-run fixtures");
            for (int n = 0; n < 2; n++)
            {
                var targetDoor = n == 0 ? left : right;
                var normal = DoorSmash.Through(targetDoor.Door);
                var across = Vector3.Cross(Vector3.up, normal);
                var sides = targetDoor.Wings.OrderBy(w => Vector3.Dot(w.transform.TransformPoint(w.Frame.sharedMesh.bounds.center), across)).ToArray();
                var struck = sides[n];
                var spared = sides[1-n];
                RaidNeed(Roomy(targetDoor, out var start), "side run blocked");
                float shift = Vector3.Dot(struck.transform.TransformPoint(struck.Frame.sharedMesh.bounds.center) - start, across);
                pieces.Hit(spared, spared.World(spared.Shape.Cuts[0]), 123, normal);
                Stand(start + across * shift, normal);
                yield return Rest(.7f);
                for (float until = Time.fixedTime + .7f; Time.fixedTime < until; ) { player.CharacterController.Velocity = normal * 7; yield return new WaitForFixedUpdate(); }
                RaidNeed(struck.FallenFrame && !spared.Fallen && spared.FrameHurt == 123 && !DoorSmash.Is(targetDoor.Door),
                    $"side {n} shifted {shift} hit {struck.Fallen} opposite {spared.Fallen}, damage {spared.FrameHurt}, position {player.transform.position}, at {targetDoor.Door.transform.position}");
                Tell("side" + n, $"{targetDoor.Index} {struck.Number}");
                yield return Await("guest", "side" + n, 15);
            }
            RaidPass("left and right runs kept the opposite leaf attached and damaged");

            // Too fast to stop.
            Debug.Log($"[Doors] Center setup {third.Door.transform.position} closed={third.Door.IsFullyClosed} animating={third.Door.Animating}");
            third.Door.SetOpenInstantly(false);
            yield return Rest(.5f);
            RaidNeed(Roomy(third, out floor) && third.Door.IsFullyClosed, "no closed center fixture");
            through = DoorSmash.Through(third.Door);
            Stand(floor, through);
            yield return Rest(1);
            int crashed = DoorPieces.Crashed;
            for (float until = Time.time + 2; DoorPieces.Crashed == crashed && Time.time < until;) { player.CharacterController.Velocity = through * 5.5f; yield return new WaitForFixedUpdate(); }
            RaidNeed(!DoorSmash.Is(third.Door), "a walk breaks a door");
            Debug.Log($"[Doors] After walk {player.transform.position} closed={third.Door.IsFullyClosed} animating={third.Door.Animating}.");
            if (!third.Door.IsFullyClosed) third.Door.SetOpenInstantly(false);
            Stand(floor, through);
            yield return Rest(.5f);
            RaidNeed(third.Door.IsFullyClosed, "door opened before center sprint");
            for (float until = Time.time + 2; DoorPieces.Crashed == crashed && Time.time < until;) { player.CharacterController.Velocity = through * 7; yield return new WaitForFixedUpdate(); }
            for (float until = Time.fixedTime + .4f; Time.fixedTime < until;) { player.CharacterController.Velocity = through * 7; yield return new WaitForFixedUpdate(); }
            RaidNeed(Ran(third), $"center run failed, feet {player.transform.position}, door {third.Door.transform.position}, start {floor}, speed {player.CharacterController.Velocity}, closed {third.Door.IsFullyClosed}, wings {string.Join(",",third.Wings.Select(w => w.Fallen))}");
            float past = Vector3.Dot(player.transform.position - third.Door.transform.position, through);
            StashPanel.Capture(third.Door.transform.position - through * 2.8f + Vector3.up * 1.6f, third.Door.transform, "door-5-run.png", 0, 2, 80);
            RaidNeed(past > .4f, $"the door still holds the runner, {past:F1} m");
            Debug.Log($"[Doors] Headset {player.Head.position.y - player.Playspace.position.y:F2} m up.");
            Tell("ran");
            yield return Await("guest", "sawrun", 20);
            RaidPass($"ran through a door and was {past:F1} m behind it");
            // Finish the repeat before the guest can add to the shared crash count.
            crashed = DoorPieces.Crashed;
            var fallen = third.Wings[0].FallenFrame;
            RaidNeed(fallen.detectCollisions && !fallen.isKinematic && fallen.GetComponentsInChildren<BoxCollider>().Where(c => c.gameObject.layer == 3).All(c =>
                c.enabled && c.attachedRigidbody == fallen && c.GetComponent<SurfaceMaterial>()), "the frame is cosmetic");
            Stand(floor, through);
            yield return Rest(.5f);
            for (float until = Time.fixedTime + .8f; Time.fixedTime < until;) { player.CharacterController.Velocity = through * 7; yield return new WaitForFixedUpdate(); }
            past = Vector3.Dot(player.transform.position - third.Door.transform.position, through);
            Debug.Log($"[Doors] Repeat sprint after 0.8 s: {past:F2} m past door, physics step {Time.fixedDeltaTime:F4} s.");
            RaidNeed(past > .4f && DoorPieces.Crashed == crashed && third.Wings[0].FallenFrame == fallen, $"repeat pass failed, {past:F1} m, {DoorPieces.Crashed - crashed} more crashes");
            RaidPass($"the next run cleared the same doorway, {past:F1} m");
            StashPanel.Capture(third.Door.transform.position - through * 2.8f + Vector3.up * 1.6f, third.Door.transform, "door-5-rest.png", 0, 2, 80);
            Tell("repeatdone");
            yield return Await("guest", "ran", 40);
            yield return Until(() => Ran(door), "the guest crash did not reach the host", 8);
            through = DoorSmash.Through(door.Door);
            StashPanel.Capture(door.Door.transform.position - through * 2.8f + Vector3.up * 1.6f, door.Door.transform, "door-6-guest-run.png", 0, 2, 80);
            RaidPass("saw the guest run through a door, with the frame intact");
            doorQuiet = false;
        }

        private static bool Ran(DoorPieces.Leaves door) => DoorSmash.Is(door.Door) &&
            door.Wings.All(w => w.Fallen && w.FallenFrame && w.Frame.transform.parent == w.FallenFrame.transform) &&
            door.Wings.Select(w => w.FallenFrame).Distinct().Count() == door.Wings.Length;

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
            yield return Until(() => fifth.NoButton && Mathf.Abs(fifth.Wings[1].At - .4f) < .02f && Pieces(door).Count(c => c == '1') >= 1, $"the late guest does not catch up: button gone={fifth.NoButton}", 10);
            RaidPass($"came late and caught up: {Pieces(door).Count(c => c == '1')} pieces, a lost button and a door left ajar");
            Tell("caught");
            yield return Await("host", "shot", 120);
            string there = Said("host", "shot");
            yield return Until(() => Pieces(door) == there, "other pieces are missing here", 15);
            yield return Rest(.5f);
            StashPanel.Capture(door.Door.transform.position - through * 1.6f + Vector3.up * 1.5f, door.Button.transform, "door-2-guest.png", 0, 2, 92);
            foreach (var w in door.Wings) CheckGlass(w);
            RaidPass($"misses the same {there.Count(c => c == '1')} pieces as the host");
            Tell("same");
            yield return Await("host","miss",45);
            DoorPieces.Deaf = true;
            Tell("miss");
            yield return Await("host", "half", 15);
            yield return Rest(.4f);
            RaidNeed(!fifth.Wings[0].Fallen, "missed event fixture received the break");
            DoorPieces.Deaf = false;
            Tell("recover");
            yield return Until(() => fifth.Wings[0].FallenFrame && fifth.Wings[1].FrameHurt == 1 && !fifth.Wings[1].Fallen, "half breach missing", 8);
            RaidPass("caught up with one fallen leaf and the surviving leaf's damage");
            Tell("half");
            yield return Await("host", "frame", 45);
            yield return Until(() => Ran(fifth), "the guest did not see two fallen frames", 8);
            foreach (var w in fifth.Wings) CheckGlass(w);
            Tell("frame");
            if (fifth.Wings[0].GlassPart)
            {
                yield return Await("host","empty",35);
                yield return Until(() => fifth.Wings[0].Lost == fifth.Wings[0].Shape.GlassParts, "guest fallen glass remained", 5);
                CheckGlass(fifth.Wings[0]);
                Tell("empty");
            }
            yield return Await("host", "slide", 60);
            Roomy(solid, out floor);
            through = DoorSmash.Through(solid.Door);
            Stand(floor + Vector3.Cross(Vector3.up, through) * 1.5f, through);
            Tell("beside");
            yield return Await("host", "ajar", 40);
            yield return Until(() => Mathf.Abs(solid.Wings[0].At - .3f) < .02f, $"the door is not ajar here: {solid.Wings[0].At:F2}", 5);
            RaidPass("sees the door the host holds ajar");
            Tell("sawajar");
            yield return Await("host", "shut", 20);
            yield return Until(() => solid.Door.IsFullyClosed && !solid.Manual, $"the door does not shut here: {solid.Wings[0].At:F2}", 5);
            for (float until = Time.time + 3; Time.time < until;) { foreach (var wing in solid.Wings) pieces.Drag(solid, wing, 1, session.LocalId); yield return null; }
            RaidNeed(solid.Wings.All(w => w.At > .95f), "the door does not stay open in the hand");
            Tell("opened");
            yield return Await("host", "shutagain", 20);
            yield return Until(() => solid.Door.IsFullyClosed && !solid.Manual, $"the door does not shut again here: {solid.Wings[0].At:F2}", 5);
            RaidPass("held it open, and saw it push back shut");
            yield return Await("host", "button", 40);
            yield return Until(() => solid.NoButton && solid.Door.IsFullyClosed, $"the button is still here, open={solid.Door.IsOpen}", 5);
            Tell("nobutton");
            yield return Until(() => solid.Wings.Count(w => w.Fallen) == 1, "missing melee breach", 80);
            yield return Await("host", "pull", 40);
            int rang = DoorPieces.Rang;
            for (float until = Time.time + 12; locked.Door.IsLocked && Time.time < until;) { pieces.Drag(locked, locked.Wings[1], .5f, session.LocalId); yield return null; }
            yield return Until(() => !locked.Door.IsLocked && DoorPieces.Rang > rang, $"locked={locked.Door.IsLocked}, sirens {DoorPieces.Rang}", 6);
            RaidPass("pulled the locked door open with the host and hears the alarm");
            Tell("alarm");
            for (int n = 0; n < 2; n++)
            {
                yield return Await("host", "side" + n, 60);
                var data = Numbers(Said("host", "side" + n));
                var sideDoor = pieces.All[(int)data[0]];
                yield return Until(() => sideDoor.Wings.Single(w => w.Number == data[1]).FallenFrame &&
                    sideDoor.Wings.Any(w => !w.Fallen && w.FrameHurt == 123), "wrong side fell on guest", 8);
                Tell("side" + n);
            }
            RaidPass("saw both one-sided runs");
            yield return Await("host", "ran", 60);
            yield return Until(() => Ran(third), "the host crash did not reach the guest", 8);
            Tell("sawrun");
            yield return Await("host", "repeatdone", 20);
            Roomy(door, out floor);
            through = DoorSmash.Through(door.Door);
            Stand(floor, through);
            yield return Rest(1);
            for (float until = Time.fixedTime + .8f; Time.fixedTime < until;) { player.CharacterController.Velocity = through * 7; yield return new WaitForFixedUpdate(); }
            RaidNeed(Ran(door), "the guest did not knock down the frame");
            yield return Rest(1.5f);
            RaidNeed(Vector3.Dot(player.transform.position - door.Door.transform.position, through) > .4f, "guest could not pass through the broken door");
            RaidPass("ran through a door");
            Tell("ran");
        }
    }
}
