using System.Collections.Generic;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        private sealed class GrenadeGrip
        {
            private readonly HandGrenade grenade;
            private readonly HandGrenade.Pin safety, ring;
            private readonly Transform lever;
            private readonly List<(Renderer copy,byte mask)> parts = new();
            private bool heldLever, squeezing, tracking;
            private Vector3 start;

            private GrenadeGrip(HandGrenade g, HandGrenade.Pin first, HandGrenade.Pin second, Transform spoon)
            {
                grenade = g;
                safety = first;
                ring = second;
                lever = spoon;
            }

            internal static GrenadeGrip For(GameObject root)
            {
                if (!root || !root.TryGetComponent<HandGrenade>(out var g)) return null;
                var fields = Traverse.Create(g);
                if (!fields.Field<bool>("hasSpoonPin").Value || !fields.Field<bool>("hasSpoon").Value ||
                    fields.Field<bool>("hasRibbonPin").Value || fields.Field<bool>("hasCap").Value) return null;
                var first = fields.Field<bool>("hasSafetyPin").Value ? fields.Field<HandGrenade.Pin>("safetyPin").Value : null;
                var second = fields.Field<HandGrenade.Pin>("spoonPin").Value;
                if (second == null || !second.GrabPoint || (first != null && !first.GrabPoint)) return null;
                return new GrenadeGrip(g,first,second,fields.Field<Transform>("spoonTransform").Value);
            }

            internal bool Pulled => ring.Pulled || safety?.Pulled == true;
            internal byte State => (byte)((safety?.Pulled == true ? 1 : 0) | (ring.Pulled ? 2 : 0) |
                (ring.Pulled && (!lever || !lever.IsChildOf(grenade.transform)) ? 4 : 0));
            private HandGrenade.Pin Next(byte state) => safety != null && (state&1)==0 ? safety : (state&2)==0 ? ring : null;

            private static GameObject Attached(HandGrenade.Pin pin) =>
                Traverse.Create(pin).Field<GameObject>("objectUnpulled").Value;

            internal void Bind(Dictionary<Renderer,Renderer> copies)
            {
                void PinMeshes(HandGrenade.Pin pin, byte mask)
                {
                    if (pin == null) return;
                    var attached = Attached(pin);
                    var loose = Traverse.Create(pin).Field<GameObject>("objectPulled").Value;
                    foreach (var pair in copies)
                    {
                        if (loose && pair.Key.transform.IsChildOf(loose.transform)) pair.Value.enabled = false;
                        else if (attached && pair.Key.transform.IsChildOf(attached.transform)) parts.Add((pair.Value,mask));
                    }
                }
                PinMeshes(safety,1);
                PinMeshes(ring,2);
                foreach (var pair in copies)
                    if (lever && pair.Key.transform.IsChildOf(lever)) parts.Add((pair.Value,4));
            }

            internal void Show(byte bits)
            {
                foreach (var part in parts) part.copy.enabled = (bits & part.mask) == 0;
            }

            internal Vector3 Anchor(Transform root, byte state) =>
                root.TransformPoint(grenade.transform.InverseTransformPoint(Next(state).GrabPoint.transform.position));

            internal bool Near(Transform root, Vector3 hand, byte state) =>
                Next(state) != null && (Anchor(root,state)-hand).sqrMagnitude <= .12f*.12f;

            internal void Track(PoseFrame frame, Side main, long age, RemoteTarget target, Player player)
            {
                bool grip = main == Side.Left ? frame.RightSqueeze : frame.LeftSqueeze;
                if (!grip) { tracking = squeezing = false; return; }
                var pin = Next(State);
                if (age > 150 || pin == null) { tracking = false; squeezing = true; return; }
                var hand = main == Side.Left ? frame.RightHand : frame.LeftHand;
                var point = Position(hand);
                var anchor = pin.GrabPoint.transform.position;
                var delta = grenade.transform.InverseTransformDirection(point-anchor);
                if (!squeezing)
                {
                    squeezing = true;
                    tracking = delta.sqrMagnitude <= .16f*.16f;
                    start = delta;
                }
                if (!tracking) return;
                if (delta.sqrMagnitude > .45f*.45f || ItemLease.DistanceSquared(frame.Head,hand) > 2.25f ||
                    !Clear(hand,PresencePlugin.Capture(pin.GrabPoint.transform)))
                {
                    tracking = false;
                    return;
                }
                if ((delta-start).sqrMagnitude < .10f*.10f || delta.sqrMagnitude < .12f*.12f) return;
                tracking = false;
                var source = player.GetDamageSource();
                source.entity = target.Id;
                grenade.SetDamageSource(source);
                // Native Update sees no local holding hand for a guest. Hold the lever
                // until the lease ends, then let the native spring and fuze run.
                if (pin == ring)
                {
                    heldLever = true;
                    Traverse.Create(grenade).Field("hasSpoon").SetValue(false);
                }
                var fields = Traverse.Create(pin);
                fields.Field("_posNrm").SetValue(1f);
                fields.Field("_pulled").SetValue(true);
                pin.GrabPoint.enabled = false;
                var attached = Attached(pin);
                if (attached) attached.SetActive(false);
                if (fields.Field<bool>("pullingPinEngagesFuze").Value) grenade.EngageFuze();
            }

            internal void Release()
            {
                tracking = squeezing = false;
                if (heldLever && grenade) Traverse.Create(grenade).Field("hasSpoon").SetValue(true);
                heldLever = false;
            }
        }

        internal Vector3 TrialPin(ItemState state)
        {
            var view = views[state.Id];
            return view.Grenade.Anchor(view.Root,state.Grenade);
        }
    }
}
