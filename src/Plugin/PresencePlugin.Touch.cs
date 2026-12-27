using System.Collections.Generic;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Empty hands stop at the other player's hands and body. The game steers its hand to
    // a target in every physics step. That target is held back here. Nothing solid is
    // added to the world, where bullets and thrown items would meet it too. Reaching for
    // things goes by the tracked hand and stays as it was.
    public sealed partial class PresencePlugin
    {
        internal static int Claps, Pats;
        internal static float TrialHeldBack;

        // A box around the palm and fingers, flat for an open hand and thick for a fist.
        internal struct Palm
        {
            internal Vector3 Middle, X, Y, Z, Half;
            internal readonly Vector3 Axis(int i) => i == 0 ? X : i == 1 ? Y : Z;
            internal readonly float Along(Vector3 way) => Mathf.Abs(Vector3.Dot(way, X)) * Half.x + Mathf.Abs(Vector3.Dot(way, Y)) * Half.y + Mathf.Abs(Vector3.Dot(way, Z)) * Half.z;

            // The joints are numbered as OpenXR does: 1 is the wrist, 7, 12 and 22 the knuckles.
            internal static bool Around(Transform[] joints, out Palm palm)
            {
                palm = default;
                if (joints == null || joints.Length < 26 || !joints[1] || !joints[7] || !joints[12] || !joints[22]) return false;
                var wrist = joints[1].position;
                palm.Z = (joints[12].position - wrist).normalized;
                palm.Y = Vector3.Cross(palm.Z, joints[7].position - joints[22].position).normalized;
                palm.X = Vector3.Cross(palm.Y, palm.Z);
                if (palm.Z == Vector3.zero || palm.Y == Vector3.zero) return false;
                Vector3 low = Vector3.zero, high = Vector3.zero;
                // The thumb sticks out. It gives way.
                for (int i = 6; i < 26; i++)
                {
                    if (!joints[i]) continue;
                    var from = joints[i].position - wrist;
                    var at = new Vector3(Vector3.Dot(from, palm.X), Vector3.Dot(from, palm.Y), Vector3.Dot(from, palm.Z));
                    low = Vector3.Min(low, at);
                    high = Vector3.Max(high, at);
                }
                var middle = (low + high) / 2;
                palm.Middle = wrist + palm.X * middle.x + palm.Y * middle.y + palm.Z * middle.z;
                palm.Half = (high - low) / 2 + new Vector3(.008f, .01f, .008f);
                return true;
            }

            internal readonly Palm Placed(Transform wrist, Vector3 at, Quaternion turn)
            {
                var back = Quaternion.Inverse(wrist.rotation);
                var full = turn * back;
                return new Palm { Middle = at + full * (Middle - wrist.position), X = full * X, Y = full * Y, Z = full * Z, Half = Half };
            }
        }

        // The side on which two boxes are furthest apart, and how far.
        internal static float Apart(in Palm a, in Palm b, Vector3 between, out Vector3 way)
        {
            float best = float.MinValue;
            way = Vector3.up;
            for (int i = 0; i < 6; i++)
            {
                var axis = i < 3 ? a.Axis(i) : b.Axis(i - 3);
                float along = Vector3.Dot(between, axis), gap = Mathf.Abs(along) - a.Along(axis) - b.Along(axis);
                if (gap <= best) continue;
                best = gap;
                way = along < 0 ? -axis : axis;
            }
            return best;
        }

        private sealed class Contact
        {
            internal bool Seen, On, Near;
            internal Vector3 Mine, Theirs, Way, At;
            internal float Between, Closing, Since;
        }

        // Longer than this and the hand is let through, so nobody's arm gets caught.
        private const float MaxHeld = .4f, Leeway = .002f;
        private readonly Dictionary<(ulong Player, int Hand, int Part), Contact> contacts = new Dictionary<(ulong, int, int), Contact>();

        private Contact For(ulong id, int hand, int part)
        {
            if (!contacts.TryGetValue((id, hand, part), out var contact)) contacts.Add((id, hand, part), contact = new Contact());
            return contact;
        }

        // Moves the hand out of the other hand, on the side it came from.
        internal static Vector3 Meet(in Palm mine, in Palm theirs, Vector3 last, ref Vector3 way, ref bool on)
        {
            var now = mine.Middle - theirs.Middle;
            float gap = Apart(mine, theirs, now, out _);
            if (!on)
            {
                float before = Apart(mine, theirs, last, out var side);
                // Already in each other, as after a level loads. They come apart first.
                if (before < -Leeway) return Vector3.zero;
                float after = Vector3.Dot(now, side) - mine.Along(side) - theirs.Along(side);
                if (after >= 0) return Vector3.zero;
                // Hands are thin and fast. This looks at where they pass, not where they end.
                var meet = Vector3.Lerp(last, now, before <= 0 ? 0 : before / (before - after));
                if (Apart(mine, theirs, meet, out _) > Leeway) return Vector3.zero;
                on = true;
                way = side;
            }
            else
            {
                // Slid off the edge.
                for (int i = 0; i < 6; i++)
                {
                    var axis = i < 3 ? mine.Axis(i) : theirs.Axis(i - 3);
                    if (Mathf.Abs(Vector3.Dot(axis, way)) < .7f && Mathf.Abs(Vector3.Dot(now, axis)) > mine.Along(axis) + theirs.Along(axis) + .01f) { on = false; return Vector3.zero; }
                }
                // The hands turn together.
                float nearest = -1;
                var turned = way;
                for (int i = 0; i < 6; i++)
                {
                    var axis = i < 3 ? mine.Axis(i) : theirs.Axis(i - 3);
                    float same = Vector3.Dot(axis, way);
                    if (Mathf.Abs(same) > nearest) { nearest = Mathf.Abs(same); turned = same < 0 ? -axis : axis; }
                }
                way = turned;
            }
            float left = Vector3.Dot(now, way) - mine.Along(way) - theirs.Along(way);
            if (left >= 0 || left < -MaxHeld) { on = false; return Vector3.zero; }
            return way * -left;
        }

        // The same for an upright pillar or a ball, which has no sides.
        internal static Vector3 Rest(in Palm mine, Vector3 low, Vector3 high, float radius, Vector3 last, ref Vector3 way, ref bool on)
        {
            static Vector3 Nearest(Vector3 low, Vector3 high, Vector3 to)
            {
                var line = high - low;
                return line.sqrMagnitude < .0001f ? low : low + line * Mathf.Clamp01(Vector3.Dot(to - low, line) / line.sqrMagnitude);
            }
            float Gap(Palm hand, Vector3 at, out Vector3 side)
            {
                side = at - Nearest(low, high, at);
                float far = side.magnitude;
                if (far < .001f) { side = Vector3.forward; return -radius; }
                side /= far;
                return far - radius - hand.Along(side);
            }
            var goal = mine.Middle;
            if (!on && Gap(mine, last, out _) < -.01f) return Vector3.zero;
            var from = last;
            bool met = false;
            for (int i = 1; i <= 8 && !met; i++)
            {
                from = Vector3.Lerp(last, goal, i / 8f);
                met = Gap(mine, from, out way) < 0;
            }
            if (!met) { on = false; return Vector3.zero; }
            if (Vector3.Distance(from, goal) > .001f && on) Gap(mine, last, out way);
            var at = goal;
            at += way * Mathf.Max(0, radius + mine.Along(way) - Vector3.Dot(at - Nearest(low, high, at), way));
            float still = Gap(mine, at, out var outward);
            if (still < 0) at -= outward * still;
            way = outward;
            on = (at - goal).sqrMagnitude < MaxHeld * MaxHeld;
            return on ? at - goal : Vector3.zero;
        }

        private static void BeforeSteer(HandCollider __instance, ref Vector3 __0, Quaternion __1)
        {
            if (walker) __0 = walker.HoldBack(__instance, __0, __1);
        }

        // The glove follows the steered hand only while the game thinks something is near.
        private static void AfterSteer(HandCollider __instance)
        {
            if (walker && walker.steered[__instance.hand == Footlong.Input.XRHand.Left ? 0 : 1]) __instance.collidersInRadius = true;
        }

        private readonly bool[] steered = new bool[2];
        private Vector3 HoldBack(HandCollider collider, Vector3 at, Quaternion turn)
        {
            int side = collider.hand == Footlong.Input.XRHand.Left ? 0 : 1;
            steered[side] = false;
            if (session == null || !combat || !player || !player.Head || appliedPhase != Life.Standing || collider.isHoldingObject || collider.isUsingWristMenu) { Forget(side); return at; }
            var hand = side == 0 ? player.LeftInteractionHand : player.RightInteractionHand;
            var gloves = hand && hand.animator ? hand.animator.WearingGloves : null;
            var joints = gloves ? gloves.GetBones(collider.hand) : null;
            bool around = Palm.Around(joints, out var palm);
            if (!around) { Forget(side); return at; }
            var wanted = palm.Placed(joints[1], at, turn);
            var moved = Vector3.zero;
            foreach (var pair in avatars)
            {
                ulong id = pair.Key;
                if (!pair.Value[0] || session.Parked(id) || BodyFor(id) != null || !session.Tracks.TryGetValue(id, out var track) || clock.ElapsedMilliseconds - track.ReceivedAt > 500 ||
                    (pair.Value[0].position - at).sqrMagnitude > 6) { Forget(side, id); continue; }
                session.Looks.TryGetValue(id, out var look);
                viewsByPlayer.TryGetValue(id, out var view);
                var head = pair.Value[0];
                float height = look != null && look.Height > .3f ? look.Height : 1.65f;
                // The eyes sit at the front of the head.
                var skull = head.position - head.forward * .07f;
                moved += Against(id, side, 2, wanted, moved, skull, skull, .1f, hand);
                var neck = new Vector3(skull.x, head.position.y - .33f, skull.z);
                var feet = new Vector3(skull.x, head.position.y - height + .15f, skull.z);
                if (feet.y < neck.y) moved += Against(id, side, 3, wanted, moved, feet, neck, .14f, hand);
                for (int other = 0; other < 2; other++)
                {
                    var contact = For(id, side, other);
                    // A hand with something in it can be helped to hold it.
                    if (hand.HoveringInteractable || view == null || look == null || !view.EmptyHand(other, track.Latest, look, out var bones) || !Palm.Around(bones, out var theirs))
                    { contact.Seen = contact.On = contact.Near = false; continue; }
                    var mine = wanted;
                    mine.Middle += moved;
                    var now = mine.Middle - theirs.Middle;
                    if (contact.Seen && (now - contact.Mine).sqrMagnitude < 1)
                    {
                        float raw = (wanted.Middle - theirs.Middle).magnitude;
                        contact.Closing = Mathf.Lerp(contact.Closing, (contact.Between - raw) / Time.fixedDeltaTime, .4f);
                        contact.Between = raw;
                        var push = Meet(mine, theirs, contact.Mine, ref contact.Way, ref contact.On);
                        moved += push;
                        now += push;
                        // The other game stops its hand right at this one, so close counts.
                        mine.Middle += push;
                        bool near = contact.On || Apart(mine, theirs, now, out _) < .012f;
                        if (near && !contact.Near) Clap(hand, contact, theirs.Middle + now / 2);
                        contact.Near = near;
                    }
                    else { contact.On = contact.Near = false; contact.Between = now.magnitude; contact.Closing = 0; }
                    contact.Seen = true;
                    contact.Mine = now;
                }
            }
            steered[side] = moved != Vector3.zero;
            if (steered[side]) TrialHeldBack = Mathf.Max(TrialHeldBack, moved.magnitude);
            return at + moved;
        }

        private Vector3 Against(ulong id, int side, int part, Palm wanted, Vector3 moved, Vector3 low, Vector3 high, float radius, InteractionHand hand)
        {
            var contact = For(id, side, part);
            wanted.Middle += moved;
            var push = Vector3.zero;
            // Measured from the other player, who may be the one that moves.
            var last = contact.Mine + high;
            if (contact.Seen && (last - wanted.Middle).sqrMagnitude < 1)
            {
                bool before = contact.On;
                push = Rest(wanted, low, high, radius, last, ref contact.Way, ref contact.On);
                contact.At = wanted.Middle + push - contact.Way * wanted.Along(contact.Way);
                if (contact.On && !before && Time.fixedTime - contact.Since > .25f)
                {
                    contact.Since = Time.fixedTime;
                    Pats++;
                    hand.PlayHapticBuzz(.15f, .04f);
                }
                if (contact.On) PressOn(id, hand, contact, push.magnitude, avatars[id][0].position);
            }
            else contact.On = false;
            contact.Seen = true;
            contact.Mine = wanted.Middle + push - high;
            return push;
        }

        private void Clap(InteractionHand hand, Contact contact, Vector3 at)
        {
            if (Time.fixedTime - contact.Since < .25f) return;
            contact.Since = Time.fixedTime;
            float speed = Mathf.Min(contact.Closing, 8);
            hand.PlayHapticBuzz(Mathf.Clamp(speed / 4, .15f, 1), speed > .8f ? .1f : .04f);
            if (speed <= .8f) return;
            Claps++;
            Thud(at, speed * 2, 3);
            Debug.Log($"[Touch] Hands clapped at {speed:F1} m/s.");
        }

        private bool Touched(ulong id, int side, out Contact contact)
        {
            for (int part = 2; part < 4; part++)
                if (contacts.TryGetValue((id, side, part), out contact) && contact.On) return true;
            contact = null;
            return false;
        }

        private void Forget(int side, ulong id = 0)
        {
            foreach (var entry in contacts)
                if (entry.Key.Hand == side && (id == 0 || entry.Key.Player == id)) entry.Value.Seen = entry.Value.On = entry.Value.Near = false;
        }

        private void PatchTouch()
        {
            bumping.Patch(AccessTools.Method(typeof(HandCollider), nameof(HandCollider.MoveTo)), prefix: new HarmonyMethod(typeof(PresencePlugin), nameof(BeforeSteer)));
            bumping.Patch(AccessTools.Method(typeof(HandCollider), nameof(HandCollider.ExecuteFixedUpdate)), postfix: new HarmonyMethod(typeof(PresencePlugin), nameof(AfterSteer)));
        }
    }
}
