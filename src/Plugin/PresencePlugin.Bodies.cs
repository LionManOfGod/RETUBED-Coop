using System.Collections.Generic;
using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private readonly Dictionary<ulong,FallenBody> fallen = new();
        private ulong helping;
        private Side helpingHand;

        // How fast each player moves, and the blows of the last moment, for the way they fall.
        private readonly Dictionary<ulong,(Vector3 At, long Time, Vector3 Speed)> motion = new();
        private readonly Dictionary<ulong,(Vector3 At, Vector3 Push, long Time)> shoves = new();
        internal static Vector3 LastShove;

        // Host: remembers a blow that may be the one that fells this player.
        private void Shove(ulong id, Vector3 at, Vector3 push)
        {
            if (guest || clock == null) return;
            long now = clock.ElapsedMilliseconds;
            if (shoves.TryGetValue(id, out var before) && now - before.Time < 200) push += before.Push;
            shoves[id] = (at, Vector3.ClampMagnitude(push, 700), now);
        }

        // A hit that only says how much it hurt. Taking somebody's whole health sends them off their feet.
        private const float ShovePerLife = 600;
        private void Shove(ulong id, Transform head, Vector3 at, Vector3 way, float amount)
        {
            if (!head) return;
            // From the side that was hit toward the middle of the body.
            if (way.sqrMagnitude < .01f) way = Vector3.ProjectOnPlane(head.position - at, Vector3.up);
            if (way.sqrMagnitude < .0001f) return;
            Shove(id, at, way.normalized * (ShovePerLife * Mathf.Clamp(amount / Mathf.Max(1, player.MaxHealth), .4f, 1)));
        }

        // Host: the Berserker threw this player. If that was the end of them, their body flies on just as fast.
        private readonly Dictionary<ulong, (Vector3 Speed, long Time)> launches = new();
        internal static float Launched;
        private void Launch(ulong id, Vector3 speed)
        {
            if (!guest && clock != null) launches[id] = (speed, clock.ElapsedMilliseconds);
        }

        private void Forget(ulong id)
        {
            if (fallen.TryGetValue(id, out var body)) body.Dispose();
            fallen.Remove(id);
        }

        private void SimulateBody(ulong id, Squad.Member member, long now)
        {
            if (member.Phase == Life.Standing || !member.Pose.Head.IsValid || id == session.LocalId && (hostExtracted || session.Server))
            {
                Forget(id);
                member.Body = null;
                if (member.Phase != Life.Standing) return;
                var head = At(member.Pose.Head);
                if (!motion.TryGetValue(id, out var moved) || now - moved.Time > 400) motion[id] = (head, now, Vector3.zero);
                else if (now - moved.Time >= 80) motion[id] = (head, now, Vector3.ClampMagnitude((head - moved.At) * 1000 / (now - moved.Time), 6));
                return;
            }
            if (fallen.TryGetValue(id, out var body) && !body.Alive) { fallen.Remove(id); body = null; }
            if (body == null)
            {
                var speed = motion.TryGetValue(id, out var moved) && now - moved.Time < 600 ? moved.Speed : Vector3.zero;
                // Let the victim publish a grounded pose after a lethal fall.
                if (speed.y < -3 && member.Phase == Life.Down && (member.DownAt < 0 || now - member.DownAt < 200)) return;
                if (speed.y < -3) speed = Vector3.zero;
                body = new FallenBody(member.Pose.Head, player.CharacterController.Motor.StableGroundLayers, speed);
                if (shoves.TryGetValue(id, out var shove) && now - shove.Time < 600)
                {
                    body.Fell(shove.At, shove.Push);
                    LastShove = shove.Push;
                    Debug.Log($"[Fall] {id} goes down at {speed.magnitude:F1} m/s with a blow of {shove.Push.magnitude:F0} Ns.");
                }
                if (launches.TryGetValue(id, out var launch) && now - launch.Time < 600)
                {
                    body.Launch(launch.Speed);
                    Launched = launch.Speed.magnitude;
                    Debug.Log($"[Fall] The Berserker sends the body of {id} flying at {Launched:F1} m/s.");
                }
                launches.Remove(id);
                shoves.Remove(id);
                fallen.Add(id, body);
            }
            HoldBody(id, member, body, now);
            if (body.OutOfReach(player.CharacterController.Motor.StableGroundLayers)) Debug.Log($"[Fall] The body of {id} fell into a pit and is back at the edge.");
            body.Update();
            member.Body = body.Links;
            if (now < body.NextSend) return;
            session.PublishBody(id,body.Links);
            body.NextSend = now + 50;
        }

        // Guest: the solid shape of the bodies that the host moves.
        private void FollowBodies()
        {
            foreach (var id in fallen.Keys.Where(k => BodyFor(k) == null || !fallen[k].Alive).ToArray()) Forget(id);
            foreach (var pair in session.Bodies)
            {
                if (!fallen.TryGetValue(pair.Key, out var body)) fallen.Add(pair.Key, body = new FallenBody(pair.Value.Links));
                body.Update();
            }
        }

        // The stars over everybody who is down, this player included.
        private readonly Dictionary<ulong, Stars> stars = new();
        internal static int StarsLeft = -1;
        private void ShowStars(ulong id, HealthSnapshot health)
        {
            var body = health.Phase == Life.Down ? BodyFor(id) : null;
            if (body == null)
            {
                if (stars.TryGetValue(id, out var gone)) { gone.Dispose(); stars.Remove(id); }
                return;
            }
            if (!stars.TryGetValue(id, out var ring)) stars.Add(id, ring = new Stars());
            int wanted = Stars.For(health.Progress);
            if (ring.Count != wanted) Debug.Log($"[Stars] {id} has {wanted}, drawn {ring.Drawn}.");
            ring.Show(body[3], wanted);
            StarsLeft = wanted;
        }

        private void ClearBodies()
        {
            foreach (var body in fallen.Values) body.Dispose();
            fallen.Clear();
            foreach (var ring in stars.Values) ring.Dispose();
            stars.Clear();
            motion.Clear();
            shoves.Clear();
            launches.Clear();
        }

        private readonly HashSet<(ulong, Side)> holding = new HashSet<(ulong, Side)>();
        internal static int Carried;

        // Host: a hand that grabs a downed player drags them along, or lifts them.
        private void HoldBody(ulong id, Squad.Member member, FallenBody body, long now)
        {
            holding.Clear();
            foreach (var (by, side, hand, strong) in squad.Holders(id, now))
            {
                if (!body.Holds(by, side))
                {
                    if (!squad.CanHold(by, hand, member.Body, ClearReach)) continue;
                    body.Take(by, side, hand);
                    Carried++;
                    Debug.Log($"[Carry] Player {by} took hold of {id}.");
                }
                holding.Add((by, side));
                body.Follow(by, side, hand, strong);
            }
            body.Keep(holding);
        }

        private static Vector3 At(TrackedPose pose) => new Vector3(pose.X, pose.Y, pose.Z);

        // A downed player's view stays with their body when somebody carries it off.
        private const float Leash = 1;
        private long strayed;
        private void Trail(ref Vector3 velocity)
        {
            var body = appliedPhase == Life.Down && !session.AwaitingHazard ? BodyFor(session.LocalId) : null;
            if (body == null) return;
            var way = (At(body[1]) + At(body[2])) * .5f - player.Head.position;
            way.y = 0;
            float far = way.magnitude;
            var pace = far > Leash ? way / far * Mathf.Min(6, (far - Leash + .1f) * 5) : Vector3.zero;
            velocity.x = pace.x;
            velocity.z = pace.z;
            if (pace != Vector3.zero) Moved(pace.magnitude);
        }

        // It went over a ledge, up some stairs or through a door that the view cannot follow.
        private Vector3? reviveFoot;
        private void StandAtBody(HealthSnapshot state)
        {
            if (state.Phase == Life.Down && !session.AwaitingHazard)
            {
                if (appliedPhase != Life.Down) reviveFoot = null;
                if (BodyFor(session.LocalId) is { Length: 4 } links)
                    reviveFoot = At(links[0]);
                return;
            }
            // The health change can arrive after the last body packet was retired.
            var last = reviveFoot;
            reviveFoot = null;
            if (appliedPhase != Life.Down || state.Phase != Life.Standing || session.AwaitingHazard ||
                !player || !player.Head || !last.HasValue) return;
            var foot = last.Value;
            var motor = player.CharacterController.Motor;
            // Prefer the exact footprint. Only move aside for an obstruction or ledge.
            for (int i = 0; i <= 16; i++)
            {
                var offset = i == 0 ? Vector3.zero : Quaternion.Euler(0, i * 45, 0) * Vector3.forward * (i <= 8 ? .35f : .7f);
                if (!Physics.Raycast(foot + offset + Vector3.up * .25f, Vector3.down, out var floor, 3.25f,
                    motor.StableGroundLayers, QueryTriggerInteraction.Ignore) || floor.normal.y < .7f) continue;
                var feet = floor.point + Vector3.up * .04f;
                if (Physics.CheckCapsule(feet + Vector3.up * .28f, feet + Vector3.up * 1.62f, .26f,
                    motor.CollidableLayers, QueryTriggerInteraction.Ignore)) continue;
                player.Teleport(feet, player.Head.forward);
                Debug.Log($"[Carry] Revived at {feet} by ragdoll feet {foot}, offset {offset.magnitude:F2} m.");
                return;
            }
            Debug.LogWarning("[Carry] No safe floor by the ragdoll feet.");
        }

        private void CatchUp(long now)
        {
            var body = appliedPhase == Life.Down && !session.AwaitingHazard && player && player.Head ? BodyFor(session.LocalId) : null;
            if (body == null) { strayed = 0; return; }
            var middle = (At(body[1]) + At(body[2])) * .5f;
            var way = middle - player.Head.position;
            float below = middle.y - player.transform.position.y;
            way.y = 0;
            if (way.magnitude < 3 && below > -1 && below < 2.2f) { strayed = 0; return; }
            if (strayed == 0) strayed = now;
            if (now - strayed < 700) return;
            strayed = now;
            var motor = player.CharacterController.Motor;
            foreach (var part in new[] { middle, At(body[2]), At(body[1]), At(body[3]), At(body[0]) })
            {
                if (!Physics.Raycast(part, Vector3.down, out var floor, 3, motor.StableGroundLayers, QueryTriggerInteraction.Ignore) || floor.normal.y < .7f) continue;
                var feet = floor.point + Vector3.up * .04f;
                if (Physics.CheckCapsule(feet + Vector3.up * .28f, feet + Vector3.up * 1.62f, .26f, motor.CollidableLayers, QueryTriggerInteraction.Ignore)) continue;
                player.Teleport(feet, player.Head.forward);
                Debug.Log("[Carry] The view caught up with this player's body.");
                return;
            }
        }

        private TrackedPose[] BodyFor(ulong id)
        {
            if (!guest)
                return fallen.TryGetValue(id, out var body) ? body.Links : null;
            return session.Bodies.TryGetValue(id, out var remote) ? remote.Links : null;
        }

        // This player's own body, as the others see it, for as long as they are down.
        private PlayerView ownBody;
        private Transform[] ownMarkers;
        internal bool SeesOwnBody => ownBody != null;

        private void ShowOwnBody()
        {
            var links = appliedPhase == Life.Standing || appearance == null || items == null ? null : BodyFor(session.LocalId);
            if (links == null) { HideOwnBody(); return; }
            bool repaint = false;
            if (ownBody == null)
            {
                ownMarkers = new[] { Marker("own head", .2f), Marker("own left", .09f), Marker("own right", .09f) };
                foreach (var marker in ownMarkers)
                    foreach (var part in marker.GetComponentsInChildren<Renderer>()) part.enabled = false;
                ownBody = new PlayerView(items, ownMarkers);
                repaint = true;
                Logger.LogInfo("Showing this player's own body.");
            }
            var head = links[3];
            Move(ownMarkers[0], head, 1);
            ownBody.Wear(Clothes.Own, false);
            ownBody.Update(appearance.Look, 1, null, links);
            if (repaint) Repaint(session.LocalId, ownBody);
        }

        private void HideOwnBody()
        {
            ownBody?.Dispose();
            ownBody = null;
            if (ownMarkers != null) foreach (var marker in ownMarkers) if (marker) Destroy(marker.gameObject);
            ownMarkers = null;
        }

        // Players stop at each other. Each game holds back only its own player, so
        // two people who walk together share the push and neither is thrown around.
        private void Bump(ref Vector3 velocity)
        {
            if (session == null || !player || !player.Head || appliedPhase != Life.Standing)
            {
                thrown = Vector3.zero;
                if (session != null && player && player.Head) Trail(ref velocity);
                return;
            }
            velocity += TakeKnock();
            var before = velocity;
            var own = player.Head.position;
            foreach (var entry in session.Tracks)
            {
                if (session.IsServer(entry.Key) || session.Parked(entry.Key) || clock.ElapsedMilliseconds - entry.Value.ReceivedAt > 500 || BodyFor(entry.Key) != null) continue;
                var head = entry.Value.Latest.Head;
                velocity = Separate(velocity, own - new Vector3(head.X, head.Y, head.Z));
            }
            Moved((velocity - before).magnitude);
        }

        internal const float Shoulder = .5f;
        internal static Vector3 Separate(Vector3 velocity, Vector3 apart)
        {
            // One stands on a floor above or on the other's head.
            if (Mathf.Abs(apart.y) > 1.5f) return velocity;
            apart.y = 0;
            float distance = apart.magnitude;
            if (distance >= Shoulder || distance < .001f) return velocity;
            var away = apart / distance;
            float wanted = Mathf.Min(2, (Shoulder - distance) * 6), current = Vector3.Dot(velocity, away);
            return current >= wanted ? velocity : velocity + away * (wanted - current);
        }

        private Harmony bumping;
        private static PresencePlugin walker;
        private static void AfterVelocity(RaycastCharacterController __instance, ref Vector3 currentVelocity)
        {
            // Alone, only the Berserker throws anybody.
            if (walker && walker.session == null) { if (walker.thrown != Vector3.zero && Singleton<Player>.I && Singleton<Player>.I.CharacterController == __instance) currentVelocity += walker.TakeKnock(); }
            else if (walker && walker.player && __instance == walker.player.CharacterController) walker.Bump(ref currentVelocity);
        }

        private void PatchBump()
        {
            walker = this;
            bumping = new Harmony("lionmanofgod.coop.bump");
            bumping.Patch(AccessTools.Method(typeof(RaycastCharacterController), nameof(RaycastCharacterController.UpdateVelocity)),
                postfix: new HarmonyMethod(typeof(PresencePlugin), nameof(AfterVelocity)));
            PatchBlows();
            PatchTouch();
            PatchBlueprints();
            RoomUpgrades.Patch(bumping);
            FriendVendo.Patch(bumping);
            VendoTemplate.Watch();
        }

        private bool CanRescue(ulong id) => guest
            ? session.HealthStates.TryGetValue(id,out var healthState) && healthState.Phase == Life.Down
            : targets.TryGetValue(id,out var target) && target.Member.Phase == Life.Down;

        private bool heldLeft, heldRight;

        private void SelectRescue(PoseFrame pose, bool left, bool right)
        {
            // Only a hand that closes on the body takes hold. A fist that arrives closed is a punch.
            bool newLeft = left && !heldLeft, newRight = right && !heldRight;
            heldLeft = left;
            heldRight = right;
            bool keepLeft = false, keepRight = false;
            if (helping != 0 && CanRescue(helping) && BodyFor(helping) is TrackedPose[] held)
            {
                keepLeft = left && PoseFrame.Covers(helpingHand, Side.Left) && Squad.Reach(pose.LeftHand, held) <= Squad.Slip;
                keepRight = right && PoseFrame.Covers(helpingHand, Side.Right) && Squad.Reach(pose.RightHand, held) <= Squad.Slip;
            }
            if (!keepLeft && !keepRight) helping = 0;
            float best = Squad.Grab;
            ulong selected = helping;
            // The second hand can only join the first one's body.
            if (selected == 0) foreach (var id in avatars.Keys)
            {
                if (!CanRescue(id) || BodyFor(id) is not TrackedPose[] links) continue;
                float near = Mathf.Min(newLeft ? Squad.Reach(pose.LeftHand, links) : 9, newRight ? Squad.Reach(pose.RightHand, links) : 9);
                if (near > best) continue;
                best = near;
                selected = id;
            }
            if (selected != 0 && BodyFor(selected) is TrackedPose[] body)
            {
                keepLeft |= newLeft && Squad.Reach(pose.LeftHand, body) <= Squad.Grab;
                keepRight |= newRight && Squad.Reach(pose.RightHand, body) <= Squad.Grab;
            }
            helping = selected;
            helpingHand = keepLeft ? keepRight ? PoseFrame.BothHands : Side.Left : keepRight ? Side.Right : Side.None;
            if (helpingHand == Side.None) helping = 0;
        }

        private readonly BodyHold leftHold = new BodyHold(), rightHold = new BodyHold();

        private void ShowHolding()
        {
            if (!player) return;
            if (guest) FollowBodies();
            foreach (var pair in fallen)
            {
                bool own = pair.Key == session.LocalId;
                pair.Value.PassThrough(player.LeftInteractionHand, own || pair.Key == helping && PoseFrame.Covers(helpingHand, Side.Left));
                pair.Value.PassThrough(player.RightInteractionHand, own || pair.Key == helping && PoseFrame.Covers(helpingHand, Side.Right));
            }
            var body = helping != 0 ? BodyFor(helping) : null;
            leftHold.Update(player.LeftInteractionHand, PoseFrame.Covers(helpingHand, Side.Left) ? body : null);
            rightHold.Update(player.RightInteractionHand, PoseFrame.Covers(helpingHand, Side.Right) ? body : null);
        }
    }
}
