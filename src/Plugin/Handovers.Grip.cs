using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // Two players on one gun. Whoever has the firing grip has the real one. The other
    // player's hand is a second hand on it: it steers, works the parts, or wins the gun.
    internal sealed partial class Handovers
    {
        private const byte GripOn = 214, GripOff = 215, PassOn = 216, LoadAsk = 217, LoadYes = 218, Load = 128;
        private const int GripSize = HeaderSize + 22;
        // How far a gun may move out of a hand before that hand loses it.
        internal const float Slip = .25f;
        private const float SameSpot = .07f, Slack = .04f, PullOut = .06f;

        private enum Use { Hold, Action, Magazine }

        // Here: another player's hand on this player's gun.
        private sealed class Joint
        {
            internal ulong Helper;
            internal Side Side, Own;
            internal FirearmBase Gun;
            internal Interactable Item;
            internal Use Use;
            internal Magazine Magazine;
            // Where the hand holds the gun, and where that spot lies in the hand.
            internal Vector3 Spot, Grip, Start, Action;
            internal Throwable Bent;
            internal Throwable.PoseModifier Mod;
            internal SharedSlide Slide;
            internal ManualGun Manual;
            internal float Share = .5f, OwnGap, HelperGap, OwnPull, HelperPull;
            internal Vector3 Away, LastOwn, LastHelper;
            internal long OwnLost, HelperLost;
            internal bool Moved, Begun;
        }
        // Here: this player's hand on somebody else's gun.
        private sealed class Reached
        {
            internal ulong Owner;
            internal Side From, Side;
            internal HeldSolid Solid;
            internal GrabPoint Point;
            internal Vector3 Spot, Grip;
            internal Quaternion Turn;
            internal long Since, Lost;
        }
        private readonly List<Joint> joints = new List<Joint>();
        private readonly List<Reached> helping = new List<Reached>();
        private readonly Queue<(ulong To, byte[] Data)> errands = new Queue<(ulong, byte[])>();
        private readonly List<(Side Side, ulong Owner, long Until)> rejoin = new List<(Side, ulong, long)>();
        private readonly List<(Magazine Item, ulong Owner, Side Side, long At)> pulled = new List<(Magazine, ulong, Side, long)>();
        private long nextAsk;

        internal static int Steered, Worked, Unloaded, Loaded, Slipped;
        internal int Joined => joints.Count;
        internal int Helping => helping.Count;
        internal static bool PoseTrial;
        internal Side TrialSide = Side.None;
        internal float TrialShare => joints.Count == 0 ? -1 : joints[0].Share;
        internal string TrialPull => joints.Count == 0 ? "" : $"own={joints[0].OwnGap:F2}/{joints[0].OwnPull:F2} helper={joints[0].HelperGap:F2}/{joints[0].HelperPull:F2} palm={At(Palm(joints[0].Helper, joints[0].Side))} grip={joints[0].Grip} spot={joints[0].Spot}";

        private static Vector3 At(TrackedPose p) => new Vector3(p.X, p.Y, p.Z);
        private static Quaternion Facing(TrackedPose p) => new Quaternion(p.Qx, p.Qy, p.Qz, p.Qw);
        private InteractionHand Hand(Side side) => side == Side.Left ? player.LeftInteractionHand : player.RightInteractionHand;
        private static Side Other(Side side) => side == Side.Left ? Side.Right : Side.Left;
        private TrackedPose Palm(ulong id, Side side)
        {
            if (!session.Tracks.TryGetValue(id, out var track)) return default;
            return side == Side.Left ? track.Latest.LeftHand : track.Latest.RightHand;
        }
        private TrackedPose OwnPalm(Side side)
        {
            var center = Hand(side).ControllerRefTransform();
            return center ? PresencePlugin.Capture(center) : default;
        }

        private static byte[] Note(byte command, ulong who, Side from, Side side, Vector3 point)
        {
            var data = new byte[GripSize];
            data[PoseSize] = command;
            BitConverter.GetBytes(who).CopyTo(data, HeaderSize);
            data[HeaderSize + 8] = (byte)from;
            data[HeaderSize + 9] = (byte)side;
            for (int i = 0; i < 3; i++) BitConverter.GetBytes(point[i]).CopyTo(data, HeaderSize + 10 + i * 4);
            return data;
        }

        private void Send(byte command, ulong to, Side from, Side side, Vector3 point = default)
        {
            var data = Note(command, to, from, side, point);
            if (guest) receipts.Enqueue((Guid.NewGuid(), data));
            else
            {
                BitConverter.GetBytes(session.LocalId).CopyTo(data, HeaderSize);
                errands.Enqueue((to, data));
            }
        }

        // Host: a guest wrote to somebody. The host passes it on or takes it itself.
        private bool Relay(ulong from, byte[] data, long now)
        {
            if (data.Length != GripSize || data[PoseSize] < GripOn || data[PoseSize] > LoadYes) return false;
            ulong to = BitConverter.ToUInt64(data, HeaderSize);
            if (data[PoseSize] == PassOn)
            {
                var side = (Side)data[HeaderSize + 9];
                wishes.RemoveAll(w => now - w.At > 4000 || w.Requester == to && w.Hand == side);
                if (to != from) wishes.Add((from, to, side, now));
                return true;
            }
            if (to == from) return true;
            if (to == session.LocalId) { Read(from, data, now); return true; }
            BitConverter.GetBytes(from).CopyTo(data, HeaderSize);
            errands.Enqueue((to, data));
            return true;
        }

        private void Read(ulong from, byte[] data, long now)
        {
            var own = (Side)data[HeaderSize + 8];
            var side = (Side)data[HeaderSize + 9];
            var point = new Vector3(BitConverter.ToSingle(data, HeaderSize + 10), BitConverter.ToSingle(data, HeaderSize + 14), BitConverter.ToSingle(data, HeaderSize + 18));
            if (own is not (Side.Left or Side.Right) || side is not (Side.Left or Side.Right) || !(point.sqrMagnitude < 4)) return;
            switch (data[PoseSize])
            {
                case GripOn: Join(from, own, side, point, now); break;
                case GripOff:
                    foreach (var joint in joints.Where(j => j.Helper == from && j.Side == side).ToArray()) End(joint);
                    helping.RemoveAll(h => h.Owner == from && h.Side == side);
                    break;
                case LoadAsk:
                    if (Takes(HeldGun(own), point, out _)) Send(LoadYes, from, own, side);
                    break;
                case LoadYes: Feed(from, own, side); break;
            }
        }

        private FirearmBase HeldGun(Side side) => HeldGunView.Held(Hand(side)) is { } gun && gun ? gun : HeldGunView.Held(Hand(Other(side)));

        // A closed hand on a gun that somebody else holds.
        private bool Take(HeldSolid solid, Vector3 point, Side side, long now)
        {
            if (!solid || !solid.Gun || solid.Owner == 0 || solid.Owner == session.LocalId) return false;
            var hand = OwnPalm(side);
            if (!hand.IsValid) return false;
            var at = solid.Shown.InverseTransformPoint(point);
            GrabPoint best = null;
            float near = .1f;
            foreach (var spot in solid.Template.GetComponentsInChildren<GrabPoint>(true))
            {
                if (!spot.mainPose) continue;
                float distance = (solid.Template.InverseTransformPoint(spot.transform.position) - at).magnitude;
                if (distance >= near) continue;
                near = distance;
                best = spot;
            }
            var inverse = Quaternion.Inverse(Facing(hand));
            helping.RemoveAll(h => h.Side == side);
            helping.Add(new Reached
            {
                Owner = solid.Owner, From = solid.Side, Side = side, Solid = solid, Point = best, Spot = at, Since = now,
                Grip = inverse * (solid.Shown.TransformPoint(at) - At(hand)), Turn = inverse * solid.Shown.rotation
            });
            spots[side] = (at, now);
            Send(GripOn, solid.Owner, solid.Side, side, at);
            Debug.Log($"[Grip] Put the {side} hand on player={solid.Owner}'s {solid.Gun.name} at {(best ? best.name : "the gun")}.");
            return true;
        }

        // Here: somebody's hand closed on this player's gun.
        private void Join(ulong helper, Side own, Side side, Vector3 spot, long now)
        {
            foreach (var old in joints.Where(j => j.Helper == helper && j.Side == side).ToArray()) End(old);
            var gun = HeldGun(own);
            var item = gun ? gun.interactable : null;
            var palm = Palm(helper, side);
            if (!item || !item.Root.IsBeingHeld || !palm.IsValid) { Send(GripOff, helper, own, side); return; }
            var world = gun.transform.TransformPoint(spot);
            var root = item.Root;
            var main = root.MainHoldingHand;
            var use = Nearest(gun, world, out float part);
            if (Scripted || TrialSide != Side.None || PoseTrial)
            {
                string Local(Vector3 p) => gun.transform.InverseTransformPoint(p).ToString("F3");
                var loaded = gun.GetMagazineWell(0) ? gun.GetMagazineWell(0).CurrentMagazine : null;
                Debug.Log($"[Grip] Spot={spot:F3} use={use} at={part:F3} hands={string.Join(" ", root.holdingHands.Select(h => Local(h.InteractableGrabPosition(root, h.grabInfo.grabPoint)) + "/" + (h.grabInfo.grabPoint ? h.grabInfo.grabPoint.name : "none")))} " +
                    $"main={Local(gun.mainGrip.transform.position)} magazine={(loaded ? string.Join(" ", loaded.GrabPoints.Where(g => g != null && g.grabPoint).Select(g => Local(g.grabPoint.transform.position))) : "none")} " +
                    $"well={(gun.GetMagazineWell(0) ? Local(gun.GetMagazineWell(0).transform.position) : "none")}");
            }
            // The nearest thing under the hand counts, as in the game itself.
            float spotSize = use == Use.Hold ? SameSpot : Mathf.Min(SameSpot, part);
            foreach (var hand in root.holdingHands.ToArray())
            {
                var place = Place(hand, root, gun);
                if ((place - world).magnitude > spotSize) continue;
                if (hand == main && (hand.grabInfo.grabPoint == gun.mainGrip || root.holdingHands.Count == 1)) { Yield(gun, helper, side, now); return; }
                hand.ForceDrop();
                shared.OpenHand(hand == player.LeftInteractionHand ? Side.Left : Side.Right);
                Debug.Log("[Grip] Another player took this hand's place.");
                break;
            }
            // The firing grip was free, so its new holder gets the gun.
            if (gun.mainGrip && (gun.mainGrip.transform.position - world).magnitude < spotSize) { Yield(gun, helper, side, now); return; }
            if (!root.IsBeingHeld) { Yield(gun, helper, side, now); return; }
            var joint = new Joint
            {
                Helper = helper, Side = side, Own = own, Gun = gun, Item = item, Spot = spot,
                Grip = Quaternion.Inverse(Facing(palm)) * (world - At(palm)), LastHelper = At(palm)
            };
            joint.Start = spot;
            joint.Use = use;
            Prepare(joint);
            if (joint.Use == Use.Hold)
            {
                joint.Bent = item.throwable;
                joint.Mod = new Throwable.PoseModifier((Interactable held, ref Vector3 p, ref Quaternion q) => Bend(joint, held, ref p, ref q), 3, true);
                joint.Bent.AddTargetPoseMod(joint.Mod);
            }
            joints.Add(joint);
            Debug.Log($"[Grip] Player={helper} has the {side} hand on {gun.name}. use={joint.Use}");
        }

        private static Use Nearest(FirearmBase gun, Vector3 world, out float best)
        {
            float near = .1f;
            var found = Use.Hold;
            void Try(Vector3 place, Use use)
            {
                float distance = (place - world).magnitude;
                if (distance >= near) return;
                near = distance;
                found = use;
            }
            foreach (var point in gun.GetComponentsInChildren<Footlong.Grip>())
                if (point.grabPoint && point.grabPoint != gun.mainGrip) Try(point.grabPoint.transform.position, Use.Hold);
            var well = gun.GetMagazineWell(0);
            if (well && well.CurrentMagazine)
            {
                // Anywhere on a rifle's magazine, and the foot of one inside a pistol's grip.
                var magazine = well.CurrentMagazine.transform;
                float distance = gun.mainGrip && HeldSolid.Distance(magazine, gun.mainGrip.transform.position) < .03f ?
                    (Foot(gun, magazine) - world).magnitude : HeldSolid.Distance(magazine, world);
                if (distance < near && distance < .06f) { near = distance; found = Use.Magazine; }
            }
            if (gun is SelfLoadingFirearm auto)
            {
                if (auto.GetCyclicBolt(0)?.AnimTransform.Transform)
                    foreach (var handle in SharedSlide.Handles(auto)) Try(handle.transform.position, Use.Action);
            }
            else if (ManualGun.Supports(gun)) Try(gun.transform.TransformPoint(ManualGun.Anchor(gun)), Use.Action);
            best = near;
            return found;
        }

        private static Vector3 Foot(FirearmBase gun, Transform magazine)
        {
            var low = magazine.position;
            float depth = float.MaxValue;
            foreach (var mesh in magazine.GetComponentsInChildren<MeshFilter>())
            {
                if (!mesh.sharedMesh) continue;
                var bounds = mesh.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = Vector3.Scale(bounds.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1));
                    float y = gun.transform.InverseTransformPoint(mesh.transform.TransformPoint(bounds.center + corner)).y;
                    if (y >= depth) continue;
                    depth = y;
                    low = mesh.transform.TransformPoint(bounds.center);
                }
            }
            return depth == float.MaxValue ? low : low + gun.transform.up * (depth - gun.transform.InverseTransformPoint(low).y);
        }

        // Where the hand took hold of somebody else's gun, for when it becomes this player's.
        private readonly Dictionary<Side, (Vector3 Spot, long At)> spots = new Dictionary<Side, (Vector3, long)>();

        private void Grasp(InteractionHand hand, Interactable item, Side side, long now)
        {
            GrabPoint point = null;
            if (item.TryGetComponent<FirearmBase>(out var gun) && spots.TryGetValue(side, out var spot) && now - spot.At < 4000)
            {
                float best = .1f;
                foreach (var candidate in gun.GetComponentsInChildren<GrabPoint>())
                {
                    if (!candidate.mainPose || !candidate.enabled) continue;
                    float distance = (gun.transform.InverseTransformPoint(candidate.transform.position) - spot.Spot).magnitude;
                    if (candidate == gun.mainGrip) distance -= .02f;
                    if (distance >= best) continue;
                    best = distance;
                    point = candidate;
                }
                if (point) item.Root.transform.position += hand.HoverPosition - point.transform.position;
            }
            spots.Remove(side);
            hand.ForceGrab(item.Root, point, InteractionHand.GrabInput.Grip);
        }

        private static Vector3 Place(InteractionHand hand, Interactable root, FirearmBase gun) =>
            hand.grabInfo.grabPoint && hand.grabInfo.grabPoint == gun.mainGrip ? gun.mainGrip.transform.position :
            hand.InteractableGrabPosition(root, hand.grabInfo.grabPoint);

        private static void Prepare(Joint joint)
        {
            var gun = joint.Gun;
            if (joint.Use == Use.Magazine) joint.Magazine = gun.GetMagazineWell(0).CurrentMagazine;
            if (joint.Use != Use.Action) return;
            if (gun is SelfLoadingFirearm auto)
            {
                joint.Slide = new SharedSlide();
                joint.Action = gun.transform.InverseTransformPoint(auto.GetCyclicBolt(0).AnimTransform.Transform.position);
                joint.Slide.Pull(auto, false, true, joint.Action);
                return;
            }
            joint.Manual = ManualGun.For(gun);
            joint.Action = ManualGun.Anchor(gun);
        }

        // As a second hand of the same player does: it turns the gun about the first,
        // and what the two pull apart is shared out by who pulls harder.
        private void Bend(Joint joint, Interactable held, ref Vector3 position, ref Quaternion rotation)
        {
            if (!joint.Gun || !held || !held.IsBeingHeld) return;
            var palm = Palm(joint.Helper, joint.Side);
            if (!palm.IsValid) return;
            var hand = held.MainHoldingHand;
            var frame = held.transform;
            var rear = frame.InverseTransformPoint(hand.InteractableGrabPosition(held, hand.grabInfo.grabPoint));
            var front = frame.InverseTransformPoint(joint.Gun.transform.TransformPoint(joint.Spot));
            var goal = At(palm) + Facing(palm) * joint.Grip;
            var pivot = position + rotation * rear;
            Vector3 axis = rotation * (front - rear), aim = goal - pivot;
            float weight = Mathf.InverseLerp(.05f, .13f, axis.magnitude) * (held.holdingHands.Count > 1 ? .5f : 1);
            if (weight > 0 && aim.sqrMagnitude > .05f * .05f)
            {
                rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(axis, aim), weight) * rotation;
                if (Vector3.Angle(axis, aim) > .5f) Steered++;
            }
            position = pivot - rotation * rear;
            var apart = goal - (position + rotation * front);
            float gap = apart.magnitude, over = Mathf.Max(0, gap - Slack);
            joint.Away = gap > .001f ? apart / gap : Vector3.zero;
            joint.OwnGap = over * joint.Share;
            joint.HelperGap = over * (1 - joint.Share);
            position += joint.Away * joint.OwnGap;
        }

        private void UpdateGrip(long now)
        {
            if (!wide) return;
            while (errands.Count != 0)
            {
                var (to, data) = errands.Peek();
                var id = Guid.NewGuid();
                if (session.Tracks.ContainsKey(to) && !session.Give(to, id, data)) break;
                errands.Dequeue();
                questions[id] = now;
            }
            foreach (var joint in joints.ToArray()) Work(joint, now);
            foreach (var help in helping.ToArray()) Follow(help, now);
            for (int i = pulled.Count - 1; i >= 0; i--)
            {
                var (magazine, owner, side, at) = pulled[i];
                var item = magazine ? magazine.GetComponent<Interactable>() : null;
                if (item && now - at < 1500 && (magazine.IsInserted || !Loose(item))) continue;
                pulled.RemoveAt(i);
                if (!item || magazine.IsInserted) continue;
                Unloaded++;
                HandOver(item, owner, side, now);
            }
            Rejoin(now);
            AskToLoad(player.LeftInteractionHand, Side.Left, now);
            AskToLoad(player.RightInteractionHand, Side.Right, now);
        }

        private void Work(Joint joint, long now)
        {
            var palm = Palm(joint.Helper, joint.Side);
            if (!joint.Gun || !palm.IsValid || !session.Tracks.TryGetValue(joint.Helper, out var track) || now - track.ReceivedAt > 1500) { End(joint); return; }
            var root = joint.Item.Root;
            if (!root.IsBeingHeld)
            {
                // The first hand let go. The second still has it, unless it was put away.
                bool there = joint.Item.gameObject.activeInHierarchy && !(root.throwable && root.throwable.Storable && root.throwable.Storable.IsInStorage);
                End(joint);
                if (there && joint.Use == Use.Hold) Yield(joint.Gun, joint.Helper, joint.Side, now);
                return;
            }
            var reach = At(palm) + Facing(palm) * joint.Grip;
            var local = joint.Gun.transform.InverseTransformPoint(reach);
            float dt = Mathf.Max(.001f, Time.unscaledDeltaTime);
            switch (joint.Use)
            {
                case Use.Action:
                    if (joint.Manual != null && !joint.Begun)
                    {
                        // Only a hand that moves works the action. One that rests there leaves it alone.
                        if ((local - joint.Start).sqrMagnitude < .025f * .025f) return;
                        joint.Begun = true;
                        joint.Manual.Begin();
                        joint.Manual.Work(false, true, joint.Action, 0);
                    }
                    bool working = joint.Slide != null ? joint.Slide.Pull((SelfLoadingFirearm)joint.Gun, true, true, joint.Action + local - joint.Start) :
                        joint.Manual.Work(true, true, joint.Action + local - joint.Start, dt);
                    if (working && !joint.Moved && (local - joint.Start).sqrMagnitude > .02f * .02f) { joint.Moved = true; Worked++; }
                    if (!working || (local - joint.Start).sqrMagnitude > .35f * .35f) Leave(joint);
                    return;
                case Use.Magazine:
                    if ((local - joint.Start).sqrMagnitude < PullOut * PullOut) return;
                    var well = joint.Gun.GetMagazineWell(0);
                    if (well && well.CurrentMagazine == joint.Magazine && joint.Magazine && well.RemoveMagazine(false))
                        pulled.Add((joint.Magazine, joint.Helper, joint.Side, now));
                    Leave(joint);
                    return;
            }
            var hand = At(PresencePlugin.Capture(root.MainHoldingHand.ControllerRefTransform()));
            var theirs = At(palm);
            if (joint.LastOwn != Vector3.zero)
            {
                // Poses arrive in steps, so both are smoothed alike.
                float blend = 1 - Mathf.Exp(-dt / .15f);
                joint.OwnPull = Mathf.Lerp(joint.OwnPull, -Vector3.Dot(hand - joint.LastOwn, joint.Away) / dt, blend);
                joint.HelperPull = Mathf.Lerp(joint.HelperPull, Vector3.Dot(theirs - joint.LastHelper, joint.Away) / dt, blend);
            }
            joint.LastOwn = hand;
            joint.LastHelper = theirs;
            float mine = Mathf.Max(0, joint.OwnPull), other = Mathf.Max(0, joint.HelperPull);
            if (mine + other > .1f && joint.OwnGap + joint.HelperGap > .01f)
                joint.Share = Mathf.MoveTowards(joint.Share, Mathf.Clamp(other / (mine + other), .1f, .9f), dt * 4);
            else if (joint.OwnGap + joint.HelperGap < .1f) joint.Share = Mathf.MoveTowards(joint.Share, .5f, dt);
            joint.OwnLost = joint.OwnGap < Slip ? 0 : joint.OwnLost == 0 ? now : joint.OwnLost;
            joint.HelperLost = joint.HelperGap < Slip ? 0 : joint.HelperLost == 0 ? now : joint.HelperLost;
            // A moment's grace, because the other hand is always seen a little late.
            if (joint.OwnLost != 0 && now - joint.OwnLost > 120)
            {
                Slipped++;
                Debug.Log($"[Grip] Player={joint.Helper} pulled {joint.Gun.name} away. share={joint.Share:F2}");
                Yield(joint.Gun, joint.Helper, joint.Side, now, false);
            }
            else if (joint.HelperLost != 0 && now - joint.HelperLost > 120)
            {
                Slipped++;
                Debug.Log($"[Grip] {joint.Gun.name} slipped out of player={joint.Helper}'s hand. share={joint.Share:F2}");
                Leave(joint);
            }
        }

        private void Leave(Joint joint)
        {
            Send(GripOff, joint.Helper, joint.Own, joint.Side);
            End(joint);
        }

        private void End(Joint joint)
        {
            joints.Remove(joint);
            if (joint.Bent) joint.Bent.RemoveTargetPoseMod(joint.Mod);
            // The game's own spring closes a slide.
            joint.Slide?.Release();
            if (joint.Begun && joint.Gun) joint.Manual.Release();
        }

        private void Yield(FirearmBase gun, ulong to, Side side, long now, bool stay = true)
        {
            var item = gun ? gun.interactable : null;
            if (!item) return;
            foreach (var joint in joints.Where(j => j.Gun == gun).ToArray()) End(joint);
            // A hand elsewhere on the gun stays there once the gun has changed owner.
            if (stay)
                foreach (var hand in item.Root.holdingHands)
                    if (hand != item.Root.MainHoldingHand || hand.grabInfo.grabPoint != gun.mainGrip && item.Root.holdingHands.Count == 1)
                        rejoin.Add((hand == player.LeftInteractionHand ? Side.Left : Side.Right, to, now + 2500));
            HandOver(item, to, side, now);
        }

        // Gives something out of this player's hands to another player's hand.
        private void HandOver(Interactable item, ulong to, Side side, long now, bool given = false)
        {
            item = SharedItems.Primary(item) ?? item;
            if (!given && hub && (guest ? Keeps(to) && IsOwn(item.gameObject) : !loans.MayTake(item, to))) return; // They hold on to it.
            SharedItems.DropWhole(player, item);
            foreach (var hand in new[] { Side.Left, Side.Right }) if (!Hand(hand).IsHoldingSomething) shared.OpenHand(hand);
            if (guest)
            {
                receipts.Enqueue((Guid.NewGuid(), Note(PassOn, to, Side.None, side, Vector3.zero)));
                if (hub && !mine.ContainsKey(item)) { loans.Rush(item); return; }
                if (!mine.TryGetValue(item, out var entry)) { mine.Add(item, entry = new Mine()); Bring(item); }
                entry.TakenAt = Environment.TickCount;
                entry.LooseSince = 0;
                entry.Declined = false;
                return;
            }
            if (!shared.LetGo(item)) { Debug.LogWarning($"[Grip] {item.name} cannot be handed over."); return; }
            Offer(item, to, (byte)side, now);
            Passed++;
        }

        // Here: this player's hand rests on somebody else's gun.
        private void Follow(Reached help, long now)
        {
            var hand = Hand(help.Side);
            bool closed = hand && (hand.GripInput || TrialGrip == help.Side || TrialSide == help.Side);
            if (hand && hand.IsHoldingSomething) { helping.Remove(help); return; } // The gun arrived.
            var palm = OwnPalm(help.Side);
            spots[help.Side] = (help.Spot, now);
            if (!help.Solid) help.Solid = HeldSolid.All.FirstOrDefault(s => s.Gun && s.Owner == help.Owner);
            bool gone = !help.Solid && now - help.Since > 1500;
            if (!closed || gone || !palm.IsValid) { helping.Remove(help); Send(GripOff, help.Owner, help.From, help.Side); return; }
            if (!help.Solid) return;
            var shown = help.Solid.Shown;
            float gap = (At(palm) + Facing(palm) * help.Grip - shown.TransformPoint(help.Spot)).magnitude;
            // The holder decides who loses the gun. This is for one that is far away already.
            help.Lost = gap < .6f ? 0 : help.Lost == 0 ? now : help.Lost;
            if (help.Lost != 0 && now - help.Lost > 300) { helping.Remove(help); Send(GripOff, help.Owner, help.From, help.Side); return; }
            if (!help.Point) return;
            var inverse = Quaternion.Inverse(Facing(palm));
            shared.RestHand(help.Side, help.Point, help.Solid.Template, inverse * (shown.position - At(palm)), inverse * shown.rotation);
        }

        private void Rejoin(long now)
        {
            for (int i = rejoin.Count - 1; i >= 0; i--)
            {
                var (side, owner, until) = rejoin[i];
                var hand = Hand(side);
                if (now > until || !hand.GripInput && TrialSide != side || hand.IsHoldingSomething) { rejoin.RemoveAt(i); continue; }
                var solid = HeldSolid.All.FirstOrDefault(s => s.Gun && s.Owner == owner && HeldSolid.Distance(s.Shown, hand.HoverPosition) < .2f);
                if (!solid) continue;
                rejoin.RemoveAt(i);
                Take(solid, hand.HoverPosition, side, now);
            }
        }

        // A magazine or a round held against another player's gun.
        private void AskToLoad(InteractionHand hand, Side side, long now)
        {
            if (now < nextAsk || !hand || !hand.IsHoldingSomething) return;
            var item = SharedItems.Primary(hand.HoldingInteractable);
            if (!Loads(item)) return;
            foreach (var solid in HeldSolid.All)
            {
                if (!solid.Gun || !solid.Shown || solid.Owner == 0 || HeldSolid.Distance(solid.Shown, item.transform.position) > .15f) continue;
                nextAsk = now + 250;
                Send(LoadAsk, solid.Owner, solid.Side, side, solid.Shown.InverseTransformPoint(item.transform.position));
                return;
            }
        }

        private static bool Loads(Interactable item) => item && (item.TryGetComponent<Magazine>(out var magazine) ? !magazine.IsInserted :
            item.GetComponent<Round>() || item.GetComponent<StripperClip>() || item.GetComponent<RevolverSpeedloader>());

        private static bool Takes(FirearmBase gun, Vector3 point, out MagazineWell well)
        {
            well = null;
            if (!gun) return false;
            var world = gun.transform.TransformPoint(point);
            well = gun.GetMagazineWells().Length == 1 ? gun.GetMagazineWell(0) : null;
            if (well) return !well.CurrentMagazine && (well.transform.position - world).sqrMagnitude < .1f * .1f;
            return SharedItems.Chambers(gun).Any(c => (c.transform.position - world).sqrMagnitude < .12f * .12f);
        }

        private void Feed(ulong owner, Side gunSide, Side side)
        {
            var item = SharedItems.Primary(Hand(side).HoldingInteractable);
            if (!Loads(item)) return;
            var solid = HeldSolid.All.FirstOrDefault(s => s.Gun && s.Owner == owner);
            if (!solid || item.TryGetComponent<Magazine>(out var magazine) &&
                !(solid.Template.GetComponentInChildren<MagazineWell>(true) is { } well && well.CompatibleType(magazine.ContainerType))) return;
            HandOver(item, owner, (Side)((byte)gunSide | Load), Environment.TickCount, true);
        }

        // Here: somebody pushed this into the gun this player holds.
        private bool Insert(Interactable item, Side side)
        {
            var gun = HeldGun((Side)((byte)side & ~Load));
            if (!gun || !item) return false;
            bool done;
            if (item.TryGetComponent<Magazine>(out var magazine))
            {
                var well = gun.GetMagazineWell(0);
                done = well && !well.CurrentMagazine && well.CompatibleType(magazine.ContainerType) && well.TryInsertMagazine(magazine, 1);
            }
            else done = shared.LoadInto(gun, item, part =>
            {
                if (!guest) { shared.Consume(part); return; }
                mine.Remove(part);
                Remove(Everything(part));
            }) != 0;
            if (done) Loaded++;
            Debug.Log($"[Grip] Another player loaded {(item ? item.name : "rounds")} into {gun.name}. done={done}");
            return done;
        }

        private void CloseGrip()
        {
            foreach (var joint in joints.ToArray()) End(joint);
            helping.Clear();
        }
    }
}
