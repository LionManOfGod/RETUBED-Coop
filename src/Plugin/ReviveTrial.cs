using System;
using Footlong;
using Footlong.Damage;
using UnityEngine;
using HarmonyLib;

namespace RetubedCoop
{
    // Disposable two-process test. Script desktop poses and damage.
    internal sealed class ReviveTrial
    {
        internal bool Squeezing, Captured;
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

        public PoseFrame Reach(PoseFrame frame, PoseSession session, bool guest, Func<ulong,TrackedPose[]> bodyFor)
        {
            Squeezing = false;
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
                if (h.Y > point.y - .95f) continue;
                var crouched = new TrackedPose(point.x, point.y - .65f, point.z, 0,0,0,1);
                var hand = new TrackedPose(h.X, h.Y, h.Z, 0, 0, 0, 1);
                Squeezing = true;
                return new PoseFrame(frame.Sequence, frame.TimeMilliseconds, crouched, hand, crouched);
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
            if (now - started > 30000) throw new TimeoutException($"Revive trial stalled at {stage}");
            if (player.IsDead) throw new InvalidOperationException("Solo death triggered.");
            float restored = 1;
            if (remote == null)
            {
                foreach (var entry in session.Tracks)
                {
                    if (!session.LocalHealth.HasValue ||
                        !session.HealthStates.TryGetValue(entry.Key, out var host)) return false;
                    var mine = session.LocalHealth.Value;
                    sawHostProgress |= host.Phase == Life.Down && host.Progress >= 2400;
                    sawGuestProgress |= mine.Phase == Life.Down && mine.Progress >= 2400 && player.CurrentHealth == 1;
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
