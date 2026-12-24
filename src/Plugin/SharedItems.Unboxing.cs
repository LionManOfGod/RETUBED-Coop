using System;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        // The tear strip on a guest's copy of a sold box. The game's own strip
        // belongs to the host's box, so this repeats its look and feel.
        internal sealed class PullStrip : IDisposable
        {
            private static readonly int[] Corners = { 2, 1, 3, 0 };
            private readonly Transform root, group, handle, rip;
            private readonly LineRenderer line;
            private readonly Material tape;
            private readonly Vector3 size;
            private readonly FMODUnity.EventReference tear;
            private IPlayingSound sound;
            private float progress, felt;
            private Side held;

            private static T Field<T>(StoreBox box,string name) => (T)AccessTools.Field(typeof(StoreBox),name).GetValue(box);

            internal PullStrip(Transform view,StoreBox box)
            {
                root = view;
                size = box.BoxSize;
                tear = Field<FMODUnity.EventReference>(box,"tearSound");
                var source = Field<GameObject>(box,"tagGroup").transform;
                var tag = Field<Interactable>(box,"tagInteractable").transform;
                var ripped = Field<Renderer>(box,"ripRenderer");
                group = new GameObject("Pull strip").transform;
                group.SetParent(view,false);
                group.gameObject.SetActive(false);
                handle = new GameObject("Tag").transform;
                handle.SetParent(group,false);
                foreach (var mesh in source.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!mesh.TryGetComponent<MeshFilter>(out var filter)) continue;
                    bool onTag = mesh.transform.IsChildOf(tag);
                    var from = onTag ? tag : source;
                    var part = new GameObject(mesh.name,typeof(MeshFilter),typeof(MeshRenderer)) { layer = mesh.gameObject.layer }.transform;
                    part.SetParent(onTag ? handle : group,false);
                    part.localPosition = from.InverseTransformPoint(mesh.transform.position);
                    part.localRotation = Quaternion.Inverse(from.rotation)*mesh.transform.rotation;
                    var a = mesh.transform.lossyScale;
                    var b = from.lossyScale;
                    part.localScale = new Vector3(a.x/b.x,a.y/b.y,a.z/b.z);
                    part.GetComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    part.GetComponent<MeshRenderer>().sharedMaterials = mesh.sharedMaterials;
                    if (mesh != ripped) continue;
                    rip = part;
                    tape = part.GetComponent<MeshRenderer>().material;
                }
                var cord = Field<LineRenderer>(box,"tagString");
                line = new GameObject("String").AddComponent<LineRenderer>();
                line.transform.SetParent(group,false);
                line.useWorldSpace = false;
                line.positionCount = 2;
                line.sharedMaterials = cord.sharedMaterials;
                line.widthCurve = cord.widthCurve;
                line.widthMultiplier = cord.widthMultiplier;
                line.colorGradient = cord.colorGradient;
                line.enabled = false;
            }

            internal Vector3 Tag => handle.position;
            internal bool Torn => progress >= 1;
            internal bool Shown => group.gameObject.activeSelf;

            // Appears on the corner nearest the free hand, like the game's.
            internal void Show(Side holder,Transform head)
            {
                if (Shown && (holder == held || progress > 0)) return;
                held = holder;
                var from = head.position + head.right*(holder == Side.Left ? 1 : holder == Side.Right ? -1 : 0);
                var near = root.InverseTransformPoint(from);
                bool x = near.x > 0, z = near.z > 0, down = root.up.y < 0;
                group.localPosition = new Vector3(x ? .5f*size.x : -.5f*size.x,down ? -.5f*size.y : .5f*size.y,z ? .5f*size.z : -.5f*size.z);
                group.localRotation = Quaternion.Euler(0,Corners[(z ? 2 : 0) | (x ? 1 : 0)]*90,0)*(down ? Quaternion.Euler(0,90,180) : Quaternion.identity);
                group.gameObject.SetActive(true);
                Rest();
                Stretch();
            }

            private void Stretch()
            {
                if (!rip) return;
                var scale = rip.localScale;
                rip.localScale = new Vector3(Mathf.Max(.0001f,size.y*progress),scale.y,scale.z);
                tape.SetVector("_BaseMap_ST",new Vector4(rip.localScale.x/scale.y,1,0,0));
            }

            internal void Rest()
            {
                handle.localPosition = Vector3.down*(progress*size.y);
                handle.localRotation = Quaternion.identity;
                line.enabled = false;
                Quiet();
            }

            // Same rule as the game: the strip gives way once the hand is
            // further from the tear than the length already pulled free.
            internal void Pull(Vector3 point,Quaternion turn,Player.Handedness hand)
            {
                var start = Vector3.down*(progress*size.y);
                var away = group.InverseTransformPoint(point)-start;
                float distance = away.magnitude, loose = progress*size.y;
                handle.localPosition = start+(distance > loose && distance > 0 ? away*(loose/distance) : away);
                handle.rotation = turn;
                float reach = distance > .00001f ? distance*Mathf.Pow(-away.y/distance*.5f+.5f,.2f) : 0;
                float give = reach-loose-.01f;
                if (give > 0)
                {
                    progress = Mathf.Min(1,progress+give);
                    Stretch();
                    if (progress-felt > .01f/size.y)
                    {
                        felt = progress;
                        if (Singleton<Haptic>.I) Singleton<Haptic>.I.PlayHaptic(.2f,0,hand);
                    }
                    if (sound == null && Singleton<global::Audio>.I) sound = Singleton<global::Audio>.I.PlaySound(tear,handle);
                    float speed = size.y*give/Mathf.Max(.001f,Time.deltaTime);
                    sound?.SetParameterByName("Intensity",Mathf.Clamp01(speed/.1f));
                    sound?.SetParameterByName("Pitch",Mathf.Clamp01(speed/.8f));
                }
                else Quiet();
                line.enabled = true;
                line.SetPosition(0,Vector3.down*(progress*size.y));
                line.SetPosition(1,handle.localPosition);
            }

            private void Quiet()
            {
                sound?.Stop();
                sound = null;
            }

            public void Dispose()
            {
                Quiet();
                if (tape) Object.Destroy(tape);
            }
        }

        private const float TagReach = .1f;
        private uint pulling, openedBox, inside;
        private Side pullHand;
        private bool leftDown, rightDown, holdOff;
        private long nextOpen, insideUntil, unboxNow;

        private bool Opened(uint id) => id != 0 && id == openedBox && unboxNow < insideUntil;
        // Until the contents arrive, the closed hand must not pick up a neighbour.
        private bool Unwrapping(uint content) => inside != 0 && unboxNow < insideUntil && content != inside;

        internal Vector3? ZipperTag(uint id) =>
            views.TryGetValue(id,out var view) && view.Box?.Strip.Shown == true ? view.Box.Strip.Tag : (Vector3?)null;

        // Guests: one hand pulls the strip. The other holds the sold box, or it stands free.
        internal void Unbox(PoseFrame frame,ref bool gripLeft,ref bool gripRight,bool triggerLeft,bool triggerRight,long now)
        {
            unboxNow = now;
            bool pressLeft = gripLeft || triggerLeft, pressRight = gripRight || triggerRight;
            View box = null;
            foreach (var view in views.Values)
            {
                if (view.Box?.Sold != true) continue;
                view.Box.Strip.Show(view.State.Hand,player.Head);
                if (view.State.Owner == session.LocalId && view.State.Hand is Side.Left or Side.Right) box = view;
            }
            if (inside != 0 && (now >= insideUntil || !(pullHand == Side.Left ? pressRight : pressLeft) ||
                views.TryGetValue(pullHand == Side.Left ? right.Id : left.Id,out var got) && got.State.Content == inside)) inside = 0;
            bool loose = false;
            var puller = Side.None;
            if (box == null)
            {
                if (pulling != 0 && views.TryGetValue(pulling,out var held)) { if (held.Box?.Sold == true && held.State.Owner == 0) { box = held; puller = pullHand; } }
                else if (pulling == 0)
                    foreach (var view in views.Values)
                    {
                        if (view.Box?.Sold != true || view.State.Owner != 0 || view.State.Id == openedBox && now < insideUntil) continue;
                        if (pressLeft && !leftDown && !player.LeftInteractionHand.IsHoldingSomething && Vector3.Distance(Position(frame.LeftHand),view.Box.Strip.Tag) < TagReach) puller = Side.Left;
                        else if (pressRight && !rightDown && !player.RightInteractionHand.IsHoldingSomething && Vector3.Distance(Position(frame.RightHand),view.Box.Strip.Tag) < TagReach) puller = Side.Right;
                        else continue;
                        box = view;
                        break;
                    }
                loose = box != null;
            }
            if (box != null)
            {
                var free = loose ? puller : box.State.Hand == Side.Left ? Side.Right : Side.Left;
                bool pressed = free == Side.Left ? pressLeft : pressRight, before = free == Side.Left ? leftDown : rightDown;
                var pose = free == Side.Left ? frame.LeftHand : frame.RightHand;
                var strip = box.Box.Strip;
                if (pulling != 0 && (pulling != box.State.Id || !pressed))
                {
                    if (views.TryGetValue(pulling,out var old)) old.Box?.Strip.Rest();
                    pulling = 0;
                }
                if (pulling == 0 && pressed && !before && Vector3.Distance(Position(pose),strip.Tag) < TagReach)
                {
                    pulling = box.State.Id;
                    pullHand = free;
                    holdOff = true;
                }
                if (pulling != 0)
                {
                    strip.Pull(Position(pose),Rotation(pose),free == Side.Left ? Player.Handedness.Left : Player.Handedness.Right);
                    if (strip.Torn && now >= nextOpen && session.OpenSold(box.State.Id,box.State.Epoch,pose,now))
                    {
                        nextOpen = now+400;
                        openedBox = box.State.Id;
                        // Out of a box that stands free they fall where it stood.
                        inside = loose ? 0 : box.State.Stock.Product;
                        insideUntil = now+1500;
                    }
                }
            }
            else
            {
                if (pulling != 0 && views.TryGetValue(pulling,out var left)) left.Box?.Strip.Rest();
                pulling = 0;
            }
            leftDown = pressLeft;
            rightDown = pressRight;
            // The pulling hand grips the strip, nothing else, until it opens.
            if (!holdOff) return;
            if (!(pullHand == Side.Left ? pressLeft : pressRight)) { holdOff = false; return; }
            if (pullHand == Side.Left) gripLeft = false;
            else gripRight = false;
        }
    }
}