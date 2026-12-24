using System;
using System.Linq;
using Footlong;
using Footlong.Damage;
using UnityEngine;
using HarmonyLib;

namespace RetubedCoop
{
    // Disposable two-process test. Script desktop poses and damage.
    internal sealed class ReviveTrial
    {
        internal bool Squeezing, SqueezingRight, Captured;
        private int stage;
        private long started;
        private long settled;
        private bool sawHostProgress, sawGuestProgress, sawHostRecovery, sawGuestRecovery;

        private Interactable probe;
        private bool checkedDown, checkedRecovery, triggered;
        private Vector3 beforeFall;
        private bool fallChecked;

        private static void TestLanding()
        {
            var platform = new GameObject("Trial platform");
            var obstruction = new GameObject("Trial obstacle");
            try
            {
                var history = new FallRecovery();
                var origin = new Vector3(1000, 1000, 1000);
                platform.transform.position = origin - Vector3.up * .1f;
                platform.AddComponent<BoxCollider>().size = new Vector3(5, .2f, 3);
                Physics.SyncTransforms();
                history.Remember(origin, 1);
                history.Remember(origin + Vector3.right, 1);
                platform.transform.position += Vector3.forward * 4;
                Physics.SyncTransforms();
                var first = origin + Vector3.forward * 4 + Vector3.up * .04f;
                void Check(Vector3 expected)
                {
                    if (!history.Landing(origin.y - 2, 1, 1, out var point) || Vector3.Distance(point, expected) > .01f)
                        throw new InvalidOperationException($"Wrong recovery floor {point}, expected {expected}.");
                }
                Check(first + Vector3.right);
                obstruction.transform.position = first + Vector3.right + Vector3.up;
                obstruction.AddComponent<BoxCollider>();
                Physics.SyncTransforms();
                Check(first);
                platform.SetActive(false);
                if (history.Landing(origin.y - 2, 1, 1, out _))
                    throw new InvalidOperationException("Returned to a missing floor.");
                Debug.Log("[CoopTrial] PASS moved, obstructed and removed recovery floors.");
            }
            finally
            {
                UnityEngine.Object.Destroy(platform);
                UnityEngine.Object.Destroy(obstruction);
            }
        }

        private void Fall(Player player)
        {
            TestLanding();
            var controller = player.CharacterController;
            beforeFall = player.transform.position;
            Debug.Log($"[CoopTrial] Fall origin={beforeFall} grounded={controller.IsGrounded} velocity={controller.Velocity}");
            // An inactive, disposable plane uses the native crossing check without
            // replacing the Hub's singleton or invoking its scene-specific callbacks.
            var root = new GameObject("Trial death plane");
            root.SetActive(false);
            try
            {
                root.transform.position = beforeFall + Vector3.down;
                var plane = root.AddComponent<DeathPlane>();
                AccessTools.Field(typeof(DeathPlane), "onPass").SetValue(plane, new UnityEngine.Events.UnityEvent());
                controller.SetPosition(beforeFall + Vector3.down * 2, false);
                controller.Velocity = Vector3.down * 6;
                if (!plane.IsPointPastPlane(player.transform.position))
                    throw new InvalidOperationException("Trial player did not cross death plane.");
                AccessTools.Method(typeof(DeathPlane), "Update").Invoke(plane, null);
            }
            finally { UnityEngine.Object.Destroy(root); }
        }

        internal void BeforeGate(Player player, CombatItems items, Life phase)
        {
            helper = player;
            if (phase != Life.Down || checkedDown || probe) return;
            var hand = player.RightInteractionHand;
            probe = Items.SpawnItem(items.TrialItem("extref://footlong.base/M1911A1_7rd_Magazine"),
                hand.transform.position, Quaternion.identity).GetComponent<Interactable>();
            hand.ForceGrab(probe);
            if (!hand.IsHoldingSomething) throw new InvalidOperationException("Failed to hold trial magazine.");
        }

        internal void AfterGate(Player player, Life phase)
        {
            var hand = player.RightInteractionHand;
            if (triggered && phase == Life.Down && !fallChecked)
            {
                var offset = Vector3.Distance(player.transform.position, beforeFall);
                if (offset > .2f || player.CharacterController.Velocity.y < -1)
                    throw new InvalidOperationException($"Unsafe fall return offset={offset} velocity={player.CharacterController.Velocity}");
                fallChecked = true;
                Debug.Log("[CoopTrial] PASS death plane returned guest within reach.");
            }
            if (phase == Life.Down && !checkedDown)
            {
                if (hand.IsHoldingSomething) throw new InvalidOperationException("Downed hand retained equipment.");
                hand.ForceGrab(probe);
                if (hand.IsHoldingSomething) throw new InvalidOperationException("Downed hand picked up equipment.");
                var movement = player.LocomotionController;
                var cc = player.CharacterController;
                cc.SetMoveVector(Vector3.forward);
                var teleport = AccessTools.Field(typeof(LocomotionController), "oldInput");
                var swing = AccessTools.Field(typeof(LocomotionController), "m_curArmSwingerImpetus");
                teleport.SetValue(movement, true);
                swing.SetValue(movement, 1f);
                AccessTools.Method(typeof(LocomotionController), "Update").Invoke(movement, null);
                AccessTools.Method(typeof(LocomotionController), "FixedUpdate").Invoke(movement, null);
                if ((bool)teleport.GetValue(movement) || (float)swing.GetValue(movement) != 0 ||
                    (Vector3)AccessTools.Field(typeof(RaycastCharacterController), "moveVector").GetValue(cc) != Vector3.zero)
                    throw new InvalidOperationException("Downed locomotion remained active.");
                checkedDown = true;
            }
            if (phase != Life.Standing || !checkedDown || checkedRecovery) return;
            hand.ForceGrab(probe);
            if (!hand.IsHoldingSomething) throw new InvalidOperationException("Grab blocked after revival.");
            DownedFireGate.Release(hand);
            UnityEngine.Object.Destroy(probe.gameObject);
            checkedRecovery = true;
            Debug.Log("[CoopTrial] PASS downed movement and pickup blocked, grab restored on revive.");
        }

        private Player helper;
        private Interactable club;
        private long bodyAt, swingAt;
        private Vector3 heldFrom;
        private int carryStep;
        private bool untracked, fell;
        private Vector3 letGo;
        private bool fewer;

        // Lifts the body and pulls it along, lets go, and wakes them with a hammer.
        private Vector3 Rescue(TrackedPose[] body)
        {
            long now = (long)(Time.unscaledTime * 1000);
            var chest = new Vector3(body[2].X, body[2].Y, body[2].Z);
            if (bodyAt == 0) { bodyAt = now + 1500; carryStep = 0; }
            long spent = now - bodyAt;
            if (now >= leftNote) { leftNote = now + 400; Debug.Log($"[Carry] t={spent} body={string.Join(" ", body.Select(b => $"({b.X:F2},{b.Y:F2},{b.Z:F2})"))} from={heldFrom:F2}"); }
            // The real glove goes along, above the chest where a hand would be.
            var arm = helper.LeftInteractionHand;
            if (carryStep < 3)
            {
                AvatarSource.PrepareDesktopHands(helper);
                if (!untracked) { untracked = true; if (arm.collider) arm.collider.gameObject.SetActive(false); arm.collider = null; GunTrial.Untrack(arm); }
                GunTrial.Wave(arm, chest + Vector3.up * .25f, Quaternion.Euler(60, 90, 0));
            }
            if (!fell && spent > -200)
            {
                fell = true;
                Debug.Log($"[Fall] thuds={FallenBody.Thuds} fastest={FallenBody.Fastest:F1} m/s blow={PresencePlugin.LastShove} stars={PresencePlugin.StarsLeft}.");
                if (FallenBody.Thuds == 0 || FallenBody.Fastest < 1.5f || FallenBody.Fastest > 8) throw new InvalidOperationException("The body did not fall like a body.");
                if (PresencePlugin.StarsLeft != Stars.Most) throw new InvalidOperationException($"{PresencePlugin.StarsLeft} stars over a player who just went down.");
                var crown = new GameObject("Trial crown").transform;
                crown.position = new Vector3(body[3].X, body[3].Y + .35f, body[3].Z);
                StashPanel.Capture(crown.position + new Vector3(.9f, .35f, -.6f), crown, "stars.png");
                UnityEngine.Object.Destroy(crown.gameObject);
                Debug.Log("[CoopTrial] PASS the body fell with a thud, under all its stars.");
            }
            if (spent < 0) { heldFrom = chest; Squeezing = false; return chest; }
            Squeezing = spent < 5250;
            SqueezingRight = spent > 2700 && Squeezing;
            float Way(int from, int time) => Mathf.Clamp01((spent - from) / (float)time);
            // One hand pulls, two hands lift, and then both swing and let go.
            var goal = heldFrom + new Vector3(0, .35f, -.5f) * Way(700, 1500) + Vector3.up * .6f * Way(3000, 1000) + Vector3.back * Way(5000, 250);
            if (spent > 2600 && carryStep == 0)
            {
                float moved = Vector3.Distance(chest, heldFrom);
                if (moved < .3f) throw new InvalidOperationException($"The body did not follow the hand: {moved:F2} m.");
                if (BodyHold.Shown > 0 && helper.LeftInteractionHand.animator.GrabbingPoint)
                {
                    var glove = helper.LeftInteractionHand.animator.GrabbingPoint.transform.position;
                    if (body.Min(b => Vector3.Distance(glove, new Vector3(b.X, b.Y, b.Z))) > .4f) throw new InvalidOperationException($"The glove at {glove} is not on the body.");
                    Debug.Log($"[CoopTrial] PASS the glove takes the grip of an enemy ({BodyHold.Grip.Length}), sounds={BodyHold.Heard}.");
                }
                else throw new InvalidOperationException("The glove did not close on the body.");
                // Without a headset the game switches the hands off. Its own posing runs here for the picture.
                var hold = helper.LeftInteractionHand.animator;
                var woken = new System.Collections.Generic.List<GameObject>();
                for (var t = hold.transform; t && t != helper.transform; t = t.parent) if (!t.gameObject.activeSelf) woken.Add(t.gameObject);
                Debug.Log($"[Carry] gloves={hold.WearingGloves} grab={hold.GrabbingPoint} hands={UnityEngine.Object.FindObjectsByType<Gloves>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length}");
                foreach (var o in woken) o.SetActive(true);
                if (hold.FreePose == null) AccessTools.PropertySetter(typeof(HandAnimator), "FreePose").Invoke(hold, new object[] { new HandPose(hold.hand) });
                AccessTools.Method(typeof(HandAnimator), "Update").Invoke(hold, null);
                for (int i = 0; i < 20; i++) AccessTools.Method(typeof(HandAnimator), "UpdateHand").Invoke(hold, null);
                var glovePalm = hold.WearingGloves.GetBone(hold.hand, 1);
                var spine = (new Vector3(body[3].X, body[3].Y, body[3].Z) - chest).normalized;
                float off = Vector3.ProjectOnPlane(glovePalm.position - chest, spine).magnitude;
                var side = Vector3.Cross(spine, Vector3.up).normalized;
                Debug.Log($"[Carry] The glove is {off:F2} m from the spine, {Vector3.Distance(glovePalm.position, chest):F2} m from the chest, the hand {Vector3.Distance(hold.GetUnanimatedPalmPosition(), chest):F2} m. Switched on: {string.Join(",", woken.Select(o => o.name))}.");
                StashPanel.Capture(glovePalm.position + Vector3.ProjectOnPlane(glovePalm.position - chest, spine).normalized * .55f + side * .45f, glovePalm, "holding.png");
                foreach (var o in woken) o.SetActive(false);
                if (off > .35f) throw new InvalidOperationException("The glove is not on the body.");
                Debug.Log($"[CoopTrial] PASS carried the body {moved:F2} m.");
                carryStep = 1;
            }
            if (spent > 4900 && carryStep == 1)
            {
                float up = chest.y - heldFrom.y;
                if (up < .5f) throw new InvalidOperationException($"Two hands lifted the body {up:F2} m.");
                Debug.Log($"[CoopTrial] PASS two hands lifted the body {up:F2} m.");
                carryStep = 2;
            }
            if (Squeezing) return goal;
            if (carryStep == 2) { carryStep = 3; letGo = chest; }
            if (carryStep == 3)
            {
                if (spent < 6300) return chest;
                float flew = Vector3.ProjectOnPlane(chest - letGo, Vector3.up).magnitude;
                if (flew < .2f || helper.LeftInteractionHand.animator.GrabbingPoint) throw new InvalidOperationException($"The body flew {flew:F2} m.");
                Debug.Log($"[CoopTrial] PASS the body flew {flew:F2} m after the hands let go.");
                carryStep = 4;
                swingAt = now + 900;
            }
            var hand = helper.LeftInteractionHand;
            AvatarSource.PrepareDesktopHands(helper);
            if (!club)
            {
                GunTrial.Wave(hand, chest + Vector3.up * .9f, Quaternion.identity);
                club = Items.SpawnItem(GunTrial.Named(GunTrial.Club), hand.ControllerRefTransform().position, Quaternion.identity).GetComponent<Interactable>();
                hand.ForceGrab(club);
                swingAt = now + 700;
                return chest;
            }
            hand.doNotDrop.Set(1);
            if (PresencePlugin.StarsLeft < Stars.Most && !fewer)
            {
                fewer = true;
                if (PresencePlugin.StarsLeft < 1) throw new InvalidOperationException("One blow took all the stars.");
                Debug.Log($"[CoopTrial] PASS a blow left {PresencePlugin.StarsLeft} stars.");
            }
            if (now - swingAt > 700) swingAt = now + 500;
            GunTrial.Wave(hand, chest + Vector3.up * (.9f - .9f * Mathf.Clamp01((now - swingAt) / 200f)), Quaternion.identity);
            return chest;
        }

        private long leftNote;

        public PoseFrame Reach(PoseFrame frame, PoseSession session, bool guest, Func<ulong,TrackedPose[]> bodyFor)
        {
            Squeezing = SqueezingRight = false;
            // Desktop camera height may put the chest under the raised spawn platform.
            var origin = new Vector3(frame.Head.X, frame.Head.Y, frame.Head.Z);
            var point = origin + (guest ? new Vector3(-.6f, 0, -.53f) : Vector3.zero);
            if (Physics.Raycast(point + Vector3.up, Vector3.down, out var floor, 3f,
                Singleton<AIManager>.I.environmentLayerMask & ~(1 << 11), QueryTriggerInteraction.Ignore))
                point.y = floor.point.y + 1.65f;
            var head = new TrackedPose(point.x, point.y, point.z, 0, 0, 0, 1);
            frame = new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, head, head);
            foreach (var entry in session.Tracks)
            {
                var body = bodyFor(entry.Key);
                if (body == null) continue;
                var h = body[2];
                if (bodyAt == 0 && h.Y > point.y - .95f || !helper) continue;
                var at = Rescue(body);
                // The helper steps along, an arm's length from the body.
                var stand = Vector3.MoveTowards(new Vector3(at.x, point.y - .65f, at.z), new Vector3(point.x, point.y - .65f, point.z), .8f);
                var crouched = new TrackedPose(stand.x, stand.y, stand.z, 0,0,0,1);
                var hand = new TrackedPose(at.x, at.y, at.z, 0, 0, 0, 1);
                return new PoseFrame(frame.Sequence, frame.TimeMilliseconds, crouched, hand, SqueezingRight ? new TrackedPose(at.x + .1f, at.y, at.z, 0, 0, 0, 1) : crouched);
            }
            bodyAt = 0;
            if (club)
            {
                helper.LeftInteractionHand.doNotDrop.Reset();
                helper.LeftInteractionHand.ForceDrop();
                UnityEngine.Object.Destroy(club.gameObject);
                club = null;
            }
            return frame;
        }

        private static void DownHost(Player player, Squad.Member local)
        {
            player.Damage(new DamageSummary { amount = player.MaxHealth * 2 }, false, false, false, false);
            if (local.Phase != Life.Down || player.IsDead || player.CurrentHealth != 1)
                throw new InvalidOperationException("Native lethal damage bypassed co-op downing.");
        }

        public bool Done(long now, Player player, Squad.Member local, RemoteTarget remote, PoseSession session)
        {
            if (started == 0) started = now;
            if (now - started > 60000) throw new TimeoutException($"Revive trial stalled at {stage}");
            if (player.IsDead) throw new InvalidOperationException("Solo death triggered.");
            float restored = 1;
            if (remote == null)
            {
                foreach (var entry in session.Tracks)
                {
                    if (!session.LocalHealth.HasValue ||
                        !session.HealthStates.TryGetValue(entry.Key, out var host)) return false;
                    var mine = session.LocalHealth.Value;
                    sawHostProgress |= host.Phase == Life.Down && host.Progress >= 800;
                    sawGuestProgress |= mine.Phase == Life.Down && mine.Progress >= 800 && player.CurrentHealth == 1;
                    sawHostRecovery |= sawHostProgress && host.Phase == Life.Standing && host.Health == restored;
                    if (sawHostRecovery && !triggered && mine.Phase == Life.Standing)
                    {
                        triggered = true;
                        BeforeGate(player, new CombatItems(), Life.Down);
                        Fall(player);
                        if (player.IsDead || player.CurrentHealth != 1 || !session.AwaitingHazard)
                            throw new InvalidOperationException("Guest scripted kill bypassed squad.");
                        Debug.Log("[CoopTrial] PASS guest scripted kill reported.");
                    }
                    sawGuestRecovery |= sawGuestProgress && mine.Phase == Life.Standing && mine.Health == restored && player.CurrentHealth == restored;
                    if (mine.Phase != Life.Wiped || host.Phase != Life.Wiped) return false;
                    if (!sawHostRecovery || !sawGuestRecovery || !fallChecked || player.CurrentHealth != 1)
                        throw new InvalidOperationException("Missing guest-side recovery or wipe.");
                    Debug.Log("[CoopTrial] PASS guest saw both revives and wipe");
                    return true;
                }
                return false;
            }
            switch (stage)
            {
                case 0:
                    DownHost(player, local);
                    stage++;
                    break;
                case 1:
                    if (local.Phase != Life.Standing || player.CurrentHealth != restored) break;
                    Debug.Log("[CoopTrial] Guest revived native host");
                    stage++;
                    break;
                case 2:
                    if (!remote.Active || remote.Health != restored) break;
                    Debug.Log("[CoopTrial] Host revived remote target");
                    settled = now;
                    stage++;
                    break;
                case 3:
                    if (now - settled < 1200) break;
                    player.SetHealth(0);
                    if (player.IsDead || local.Phase != Life.Down || player.CurrentHealth != 1)
                        throw new InvalidOperationException("Host zero-health setter bypassed squad.");
                    Debug.Log("[CoopTrial] PASS host scripted death intercepted.");
                    remote.RecordHit(player.AIEntity, player.MaxHealth * 2);
                    settled = now;
                    stage++;
                    break;
                case 4:
                    if (now - settled < 900 || local.Phase != Life.Wiped ||
                        remote.Member.Phase != Life.Wiped) break;
                    Debug.Log("[CoopTrial] PASS host saw both revives and wipe");
                    return true;
            }
            return false;
        }
    }
}
