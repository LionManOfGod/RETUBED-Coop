using System;
using System.Collections.Generic;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Case and crate lids swing freely on every computer. Whoever moves one past
    // the middle opens or closes it for everybody, so contents are never behind a
    // lid that only one player sees open.
    internal sealed partial class FacilityWorld
    {
        private static readonly AccessTools.FieldRef<ContainerHingedLid,HingeJoint> lidHinge = AccessTools.FieldRefAccess<ContainerHingedLid,HingeJoint>("joint");
        private static readonly AccessTools.FieldRef<ContainerHingedLid,Interactable> lidGrip = AccessTools.FieldRefAccess<ContainerHingedLid,Interactable>("interactable");
        private static readonly System.Reflection.FieldInfo lidLatches = AccessTools.Field(typeof(ContainerHingedLid),"latches");
        private static readonly Type latchType = AccessTools.Inner(typeof(ContainerHingedLid),"Latch");

        private readonly ContainerHingedLid[] lids;
        private readonly bool[] lidOpen;
        private readonly Quaternion[] lidRest;
        private readonly Dictionary<int,Swing> swinging = new Dictionary<int,Swing>();

        private int LidStart => GridStart + grids.Length;
        // Requests past the last flag ask for the same lid to close.
        private int LidClose => LidStart + lids.Length;

        // Unity reports no hinge angle for a sleeping lid, so compare its rotation
        // with the closed one it had when the facility was built.
        private float Angle(int i) => lids[i] && lidHinge(lids[i]) ?
            Quaternion.Angle(lidRest[i],lidHinge(lids[i]).transform.localRotation) : 0;
        private bool Shown(int i) => lids[i] && lidHinge(lids[i]) &&
            Angle(i) > .35f*Mathf.Max(20,lidHinge(lids[i]).limits.max-lidHinge(lids[i]).limits.min);
        private static bool Held(ContainerHingedLid lid) => lidGrip(lid) && lidGrip(lid).IsBeingHeld;

        private void UpdateLids()
        {
            for (int i = 0; i < lids.Length; i++)
            {
                var lid = lids[i];
                if (!lid || !lid.isActiveAndEnabled) continue;
                if (swinging.TryGetValue(i,out var swing))
                {
                    if (swing.Step()) swinging.Remove(i);
                    continue;
                }
                bool open = Shown(i);
                if (open == lidOpen[i]) continue;
                lidOpen[i] = open;
                if (!guest) { nextSend = 0; continue; }
                wanted.Remove(open ? LidClose+i : LidStart+i);
                wanted[open ? LidStart+i : LidClose+i] = now + Patience;
                nextAsk = 0;
            }
        }

        private void SetLid(int i, bool open)
        {
            var lid = lids[i];
            if (!lid || lidOpen[i] == open) return;
            lidOpen[i] = open;
            nextSend = 0;
            if (Held(lid)) lidGrip(lid).ForceDrop();
            if (open) Unlatch(lid);
            swinging[i] = new Swing(lid,open,Angle(i));
        }

        private void ReceiveLids(WorldSnapshot latest)
        {
            for (int i = 0; i < lids.Length; i++)
            {
                bool open = latest[LidStart+i];
                if (wanted.ContainsKey(LidStart+i) || wanted.ContainsKey(LidClose+i))
                {
                    // The host agrees once its own lid has passed the middle.
                    if (open == wanted.ContainsKey(LidStart+i)) { wanted.Remove(LidStart+i); wanted.Remove(LidClose+i); }
                    continue;
                }
                if (lids[i] && !Held(lids[i])) SetLid(i,open);
            }
        }

        private static void Unlatch(ContainerHingedLid lid)
        {
            if (lidLatches.GetValue(lid) is Array latches)
                foreach (var latch in latches)
                {
                    AccessTools.Field(latchType,"isOpen").SetValue(latch,true);
                    if (AccessTools.Field(latchType,"transform").GetValue(latch) is Transform part && part)
                        part.localRotation = (Quaternion)AccessTools.Field(latchType,"openRot").GetValue(latch);
                    if (AccessTools.Field(latchType,"interactable").GetValue(latch) is Interactable grip && grip) grip.enabled = false;
                }
            var handle = lidGrip(lid);
            if (!handle) return;
            handle.enabled = true;
            if (handle.Rigidbody) handle.Rigidbody.isKinematic = false;
        }

        // The hinge's own friction would hold a pushed lid half way, so turn it by hand.
        private sealed class Swing
        {
            private readonly HingeJoint hinge;
            private readonly Rigidbody body;
            private readonly float goal;
            private float angle, settle = .15f;

            internal Swing(ContainerHingedLid lid, bool open, float from)
            {
                hinge = lidHinge(lid);
                if (!hinge) return;
                body = hinge.GetComponent<Rigidbody>();
                angle = hinge.limits.min+from;
                goal = open ? hinge.limits.max : hinge.limits.min;
            }

            internal bool Step()
            {
                if (!hinge || !body || body.isKinematic) return true;
                float next = Mathf.MoveTowards(angle,goal,Time.unscaledDeltaTime*300);
                var turn = Quaternion.AngleAxis(next-angle,hinge.transform.TransformDirection(hinge.axis));
                var pivot = hinge.transform.TransformPoint(hinge.anchor);
                var place = pivot+turn*(hinge.transform.position-pivot);
                var facing = turn*hinge.transform.rotation;
                hinge.transform.SetPositionAndRotation(place,facing);
                body.position = place;
                body.rotation = facing;
                body.linearVelocity = body.angularVelocity = Vector3.zero;
                angle = next;
                // One more physics step lets the lid report its new position.
                return angle == goal && (settle -= Time.unscaledDeltaTime) <= 0;
            }
        }
    }
}
