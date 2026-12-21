using System.Collections.Generic;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        private sealed class ThreadedGrip
        {
            private readonly HandGrenade.ThreadedCap cap;
            private readonly Traverse fields, grenadeFields;
            private readonly Transform moving;
            private readonly Vector3 axis, home;
            private readonly Quaternion rotation;
            private readonly float limit, pitch, deadzone;
            private Quaternion previous;
            private float slack, buttonPosition, resetTarget = -1;
            private readonly bool invert, buttonsEnabled;
            private readonly float leftStep, rightStep, turnTime;
            private Transform pivot;
            private Vector3 pivotHome, viewAxis;
            private Quaternion pivotRotation;

            internal ThreadedGrip(HandGrenade.ThreadedCap cap, Traverse grenadeFields)
            {
                this.cap = cap;
                this.grenadeFields = grenadeFields;
                fields = Traverse.Create(cap);
                moving = fields.Field<Transform>("transform").Value;
                axis = fields.Field<Vector3>("axis").Value.normalized;
                limit = fields.Field<float>("turns").Value;
                pitch = fields.Field<float>("millimetersPerTurn").Value*.001f;
                deadzone = fields.Field<float>("deadzoneTurns").Value*.5f;
                invert = fields.Field<bool>("invertButtonInput").Value;
                leftStep = fields.Field<float>("buttonTurnsLeftHand").Value;
                rightStep = fields.Field<float>("buttonTurnsRightHand").Value;
                turnTime = fields.Field<float>("turnTime").Value;
                buttonsEnabled = fields.Field<bool>("canButtonTurn").Value;
                // The shared body can be registered after a local partial turn.
                bool initialized = moving.gameObject.scene.IsValid();
                home = initialized ? fields.Field<Vector3>("startPos").Value : moving.localPosition;
                rotation = initialized ? fields.Field<Quaternion>("startRot").Value : moving.localRotation;
            }

            internal GrabPoint Handle => cap.GrabPoint;
            internal bool Detached => cap.Detached;
            internal byte State => !cap.Detached ? (byte)8 :
                grenadeFields.Field<bool>("ribbonPinDetached").Value ? (byte)11 : (byte)9;
            internal byte Progress => cap.Detached ? (byte)255 : (byte)Mathf.Clamp(
                Mathf.RoundToInt(255*fields.Field<float>("posTurns").Value/limit),0,254);

            internal void Bind(Transform template, Transform root, Dictionary<Renderer,Renderer> copies,
                List<(Renderer copy,byte mask)> parts)
            {
                pivot = new GameObject("Grenade cap").transform;
                pivot.SetParent(root,false);
                pivot.localPosition = pivotHome = template.InverseTransformPoint(moving.position);
                pivot.localRotation = pivotRotation = Quaternion.Inverse(template.rotation)*moving.rotation;
                viewAxis = template.InverseTransformDirection(moving.parent.TransformDirection(axis));
                var loose = fields.Field<GameObject>("objectDetached").Value;
                var ribbon = grenadeFields.Field<GameObject>("ribbonPinObjectAttached").Value;
                var unwrapped = grenadeFields.Field<GameObject>("ribbonPinObjectDetached").Value;
                foreach (var pair in copies)
                {
                    var t = pair.Key.transform;
                    if ((loose && t.IsChildOf(loose.transform)) || (unwrapped && t.IsChildOf(unwrapped.transform)))
                        pair.Value.enabled = false;
                    else if (ribbon && t.IsChildOf(ribbon.transform)) parts.Add((pair.Value,2));
                    else if (t.IsChildOf(moving)) pair.Value.transform.SetParent(pivot,true);
                }
            }

            internal void Show(byte bits, byte progress)
            {
                pivot.gameObject.SetActive((bits&1)==0);
                float turns = progress*limit/255f;
                pivot.localPosition = pivotHome + viewAxis*(pitch*turns);
                pivot.localRotation = pivotRotation*Quaternion.AngleAxis(turns*360,axis);
            }

            internal bool TrialVisible => pivot && pivot.gameObject.activeSelf &&
                Quaternion.Angle(pivotRotation,pivot.localRotation) > 10 &&
                pivot.GetComponentInChildren<MeshRenderer>() is MeshRenderer mesh && mesh.enabled;

            internal Vector3 TrialAxis(Transform root) => root.TransformDirection(viewAxis)*Mathf.Sign(limit);

            internal void Begin(Quaternion off)
            {
                previous = Quaternion.Inverse(moving.parent.rotation)*off;
                slack = 0;
                buttonPosition = 0;
                resetTarget = -1;
            }

            private float ButtonTurn(byte button, bool left)
            {
                if (!buttonsEnabled || !(turnTime > 0)) return 0;
                float speed = Mathf.Clamp(TimeManager.InteractionDeltaTime,0,.05f)/turnTime;
                // Between quarter turns the fingers reset without moving the cap.
                if (resetTarget >= 0)
                {
                    buttonPosition = Mathf.MoveTowards(buttonPosition,resetTarget,speed);
                    if (buttonPosition == resetTarget) resetTarget = -1;
                    return 0;
                }
                if (button == 0) return 0;
                float step = left ? leftStep : rightStep;
                bool forward = (button == 2) != invert;
                float target = forward ? 1 : 0;
                if (buttonPosition == target)
                {
                    resetTarget = 1-target;
                    return 0;
                }
                float next = Mathf.MoveTowards(buttonPosition,target,speed);
                float turns = step*(next-buttonPosition);
                buttonPosition = next;
                return turns;
            }

            internal bool Turn(Quaternion off, byte button, bool left)
            {
                var current = Quaternion.Inverse(moving.parent.rotation)*off;
                var delta = current*Quaternion.Inverse(previous);
                previous = current;
                // Only the twist about the thread contributes. Ignore tracking jumps.
                if (Mathf.Abs(delta.w) < .7071f) return false;
                float projected = Vector3.Dot(new Vector3(delta.x,delta.y,delta.z),axis);
                float turn = Mathf.Atan(projected/delta.w)/Mathf.PI;
                float next = Mathf.Clamp(slack+turn,-deadzone,deadzone);
                turn += slack-next;
                slack = next;
                turn += ButtonTurn(button,left);
                if (Mathf.Abs(turn) < .00001f) return false;
                float position = Mathf.Clamp(fields.Field<float>("posTurns").Value+turn,Mathf.Min(0,limit),Mathf.Max(0,limit));
                fields.Field("posTurns").SetValue(position);
                moving.localPosition = home + axis*(position*pitch);
                moving.localRotation = rotation*Quaternion.AngleAxis(360*position,axis);
                if (position != limit) return false;
                fields.Field("detached").SetValue(true);
                Handle.enabled = false;
                fields.Field<GameObject>("objectAttached").Value.SetActive(false);
                return true;
            }
        }
    }
}
