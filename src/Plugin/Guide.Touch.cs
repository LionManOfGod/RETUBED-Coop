using System.Collections.Generic;
using Footlong;
using UnityEngine;
using Palm = RetubedCoop.PresencePlugin.Palm;

namespace RetubedCoop
{
    // His hands give way when a player's hand pushes them, clap when they are slapped, and can be
    // held by closing a hand on them. They then follow that hand as far as his arm reaches, and he
    // is pulled along. Every game sees all hands and works this out alone, so nothing is sent.
    internal sealed partial class Guide
    {
        // An empty hand of any player.
        internal struct Grasp
        {
            internal ulong Who;
            internal int Side;
            internal Palm Palm;
            internal Pose Wrist;
            internal bool Closed;
            // Only for this player.
            internal InteractionHand Own;
        }

        private sealed class Held { internal ulong Who; internal int Side; internal Vector3 Offset; internal Quaternion Turn; }
        private sealed class Touching { internal float Between, Closing; internal bool Near, Seen; }

        // How close a hand has to close, how far his arm reaches, how much further until the hand slips off,
        // how far he lets his hand be pushed, and how hard he is pulled at the end of his arm, in m/s².
        private const float Grab = .05f, Arm = .62f, Slips = .3f, Pushed = .35f, Pull = 14;
        internal readonly List<Grasp> Grasps = new List<Grasp>();
        private readonly Held[] held = new Held[2];
        private readonly Dictionary<(ulong, int, int), Touching> touching = new Dictionary<(ulong, int, int), Touching>();
        // What each hand did in the last frame. A fist that arrives closed is a punch.
        private readonly HashSet<(ulong, int)> open = new HashSet<(ulong, int)>();
        internal static int Slaps, Grabs, SlippedOff;
        internal bool HandHeld(int side) => held[side] != null;

        // He needs them himself: a punch, his shirt, or running away.
        private bool Occupied(int side, float now) => state.Flight != GuideFlight.None || Acting(side, now) != null;

        // Moves one hand from where he wants it to where the players' hands allow.
        private void Touch(int side, Transform[] joints, Transform chest, float now)
        {
            if (Occupied(side, now)) { held[side] = null; return; }
            var wrist = joints[1];
            if (held[side] is { } hold && !Follow(side, hold, wrist, chest)) held[side] = null;
            if (held[side] == null)
            {
                var from = wrist.position;
                foreach (var grasp in Grasps)
                {
                    if (!Palm.Around(joints, out var mine)) break;
                    float gap = PresencePlugin.Apart(mine, grasp.Palm, mine.Middle - grasp.Palm.Middle, out var way);
                    if (grasp.Closed && gap < Grab && open.Contains((grasp.Who, grasp.Side)) && !Holds(grasp))
                    {
                        // The two hands close up to each other.
                        var at = wrist.position - way * Mathf.Max(0, gap);
                        var back = Quaternion.Inverse(grasp.Wrist.rotation);
                        held[side] = new Held { Who = grasp.Who, Side = grasp.Side, Offset = back * (at - grasp.Wrist.position), Turn = back * wrist.rotation };
                        Grabs++;
                        if (grasp.Own) grasp.Own.PlayHapticBuzz(.4f, .06f);
                        Debug.Log($"[Guide] Player {grasp.Who} took his {(side == 0 ? "left" : "right")} hand.");
                        Follow(side, held[side], wrist, chest);
                        break;
                    }
                    Slap(side, grasp, mine, gap);
                    if (gap < 0 && (wrist.position - way * gap - from).sqrMagnitude < Pushed * Pushed) wrist.position -= way * gap;
                }
            }
            // From here he moves it back by himself.
            wrists[side] = new Pose(chest.InverseTransformPoint(wrist.position), Quaternion.Inverse(chest.rotation) * wrist.rotation);
        }

        private bool Holds(Grasp grasp)
        {
            foreach (var hold in held) if (hold != null && hold.Who == grasp.Who && hold.Side == grasp.Side) return true;
            return false;
        }

        private bool Follow(int side, Held hold, Transform wrist, Transform chest)
        {
            int found = Grasps.FindIndex(g => g.Who == hold.Who && g.Side == hold.Side);
            if (found < 0 || !Grasps[found].Closed) return false;
            var hand = Grasps[found].Wrist;
            var at = hand.position + hand.rotation * hold.Offset;
            var shoulder = chest.TransformPoint(side == 0 ? -.2f : .2f, .12f, 0);
            var arm = at - shoulder;
            float beyond = arm.magnitude - Arm;
            if (beyond > Slips)
            {
                SlippedOff++;
                Debug.Log("[Guide] His hand slipped off.");
                if (Grasps[found].Own) Grasps[found].Own.PlayHapticBuzz(.6f, .05f);
                if (!Echoes) Complain();
                return false;
            }
            if (beyond > 0)
            {
                at = shoulder + arm.normalized * Arm;
                var body = actor.body.links[2].rigidbody;
                if (body && !body.isKinematic) body.AddForce(arm.normalized * (Pull * Mathf.Clamp01(beyond / Slips * 2) * Time.deltaTime), ForceMode.VelocityChange);
            }
            wrist.SetPositionAndRotation(at, hand.rotation * hold.Turn);
            return true;
        }

        private void Slap(int side, Grasp grasp, Palm mine, float gap)
        {
            var key = (grasp.Who, grasp.Side, side);
            if (!touching.TryGetValue(key, out var touch)) touching.Add(key, touch = new Touching());
            float between = (mine.Middle - grasp.Palm.Middle).magnitude;
            if (touch.Seen && Time.unscaledDeltaTime > 0) touch.Closing = Mathf.Lerp(touch.Closing, (touch.Between - between) / Time.unscaledDeltaTime, .5f);
            touch.Between = between;
            bool near = gap < (touch.Near ? .03f : .005f);
            if (near && !touch.Near && touch.Seen)
            {
                float speed = Mathf.Min(touch.Closing, 8);
                if (grasp.Own) grasp.Own.PlayHapticBuzz(Mathf.Clamp(speed / 4, .15f, 1), speed > .8f ? .1f : .04f);
                if (speed > .8f) { Slaps++; PresencePlugin.Thud((mine.Middle + grasp.Palm.Middle) / 2, speed * 2, 3); }
            }
            touch.Near = near;
            touch.Seen = true;
        }

        private void Remember()
        {
            open.Clear();
            foreach (var grasp in Grasps) if (!grasp.Closed) open.Add((grasp.Who, grasp.Side));
            foreach (var pair in touching)
                if (!Grasps.Exists(g => g.Who == pair.Key.Item1 && g.Side == pair.Key.Item2)) pair.Value.Seen = pair.Value.Near = false;
        }

        // A made-up hand pushes his right hand, takes it, moves it, pulls too far and lets go.
        internal void TouchTrial()
        {
            var real = Grasps.ToArray();
            float now = Time.unscaledTime;
            var joints = fingers[1];
            void Need(bool fine, string what) { if (!fine) throw new System.InvalidOperationException("The guide's hand " + what); }
            Palm.Around(joints, out var palm);
            // Straight off the back of the hand. He says nothing about it here.
            var away = palm.Y;
            nextOw = now + 4;
            void Step(Vector3 by, bool closed)
            {
                var hand = palm;
                hand.Middle += by;
                Grasps.Clear();
                Grasps.Add(new Grasp { Who = ulong.MaxValue, Side = 0, Palm = hand, Wrist = new Pose(hand.Middle, Quaternion.identity), Closed = closed });
                MoveHands(now);
            }
            var start = joints[1].position;
            float thick = palm.Along(away) * 2;
            Step(away * (thick - .03f), false);
            float pushed = Vector3.Distance(joints[1].position, start);
            Need(pushed > .01f && pushed < .2f, $"was pushed {pushed:F3} m");
            Step(away * (thick + 1), true);
            Step(away * (thick - .03f), true);
            Need(!HandHeld(1), "was taken by a fist");
            Step(away * (thick - .02f), false);
            Step(away * (thick - .02f), true);
            Need(HandHeld(1), "cannot be taken");
            var taken = joints[1].position;
            var toward = bones[2].forward * .12f;
            Step(away * (thick - .02f) + toward, true);
            Need(Vector3.Distance(joints[1].position, taken + toward) < .02f, "does not follow");
            Step(away * (thick - .02f) + bones[2].forward * 1.6f, true);
            Need(!HandHeld(1), "stretches without end");
            Grasps.Clear();
            Grasps.AddRange(real);
            open.Clear();
            Debug.Log($"[OwnTrial] PASS the guide's hand gives way {pushed:F3} m, can be held and slips off");
        }
    }
}
