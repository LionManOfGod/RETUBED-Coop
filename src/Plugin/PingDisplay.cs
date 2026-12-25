using System;
using System.Collections.Generic;
using Footlong;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed class PingDisplay : IDisposable
    {
        private readonly PoseSession session;
        private readonly DoubleTap left = new DoubleTap(), right = new DoubleTap();
        private readonly Dictionary<ulong, MeshRenderer> markers = new Dictionary<ulong, MeshRenderer>();
        private readonly List<ulong> removed = new List<ulong>();
        private readonly Mesh[] shapes = { Shape(false), Shape(true) };
        private readonly Material[] colors;
        public IReadOnlyDictionary<ulong, MeshRenderer> Markers => markers;

        public PingDisplay(PoseSession session, Material template)
        {
            this.session = session;
            colors = new[] { new Material(template), new Material(template) };
            colors[0].SetColor("_BaseColor", new Color(.12f, 1f, .66f));
            colors[1].SetColor("_BaseColor", new Color(1f, .25f, .05f));
        }

        // A diamond with a center dot or a warning triangle. The tip is the hit point.
        private static Mesh Shape(bool danger)
        {
            var points = new List<Vector3>();
            var indices = new List<int>();
            void Stroke(float x, float y, float u, float v, float width)
            {
                var a = new Vector3(x,y,0);
                var b = new Vector3(u,v,0);
                var side = Vector3.Cross(Vector3.forward, (b-a).normalized) * width * .5f;
                int i = points.Count;
                points.Add(a + side); points.Add(b + side);
                points.Add(b - side); points.Add(a - side);
                indices.AddRange(new[] { i,i+1,i+2, i,i+2,i+3 });
            }
            Stroke(0,0,0,.23f,.05f);
            if (danger)
            {
                Stroke(-.46f,.25f,.46f,.25f,.08f);
                Stroke(-.44f,.23f,.01f,1,.08f);
                Stroke(.44f,.23f,-.01f,1,.08f);
                Stroke(0,.48f,0,.71f,.08f);
                Stroke(0,.35f,0,.42f,.08f);
            }
            else
            {
                Stroke(-.38f,.6f,0,1,.08f);
                Stroke(0,1,.38f,.6f,.08f);
                Stroke(.38f,.6f,0,.2f,.08f);
                Stroke(0,.2f,-.38f,.6f,.08f);
                Stroke(0,.53f,0,.67f,.14f);
            }
            var mesh = new Mesh { name = danger ? "Danger" : "Location" };
            mesh.SetVertices(points);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        public void Input(Player player, long now)
        {
            Read(player.LeftInteractionHand, left, PingKind.Danger, now);
            Read(player.RightInteractionHand, right, PingKind.Location, now);
        }

        private void Read(InteractionHand hand, DoubleTap button, PingKind kind, long now)
        {
            if (!hand || !button.Update(hand.TriggerInputRaw,
                !ScreenPointer.Busy && !hand.GripInput && !hand.IsHoldingSomething && !hand.HoveringInteractable, now)) return;
            var tip = hand.ControllerRefTransform(InteractionHand.ReferenceTransform.Tip);
            if (tip) Cast(kind, tip.position, tip.forward, now);
        }

        public bool Cast(PingKind kind, Vector3 origin, Vector3 direction, long now)
        {
            Vector3 point = Physics.Raycast(origin, direction, out var hit, 60f,
                Singleton<AIManager>.I.environmentLayerMask & ~(1 << 11), QueryTriggerInteraction.Ignore)
                ? hit.point + hit.normal * .035f : origin + direction * 12;
            return session.Ping(kind, point.x, point.y, point.z, now);
        }

        public void Render(Vector3 eye, Vector3 up, long now)
        {
            removed.Clear();
            foreach (var pair in markers)
                if (!session.Pings.ContainsKey(pair.Key)) removed.Add(pair.Key);
            foreach (var id in removed)
            {
                Object.Destroy(markers[id].gameObject);
                markers.Remove(id);
            }
            foreach (var pair in session.Pings)
            {
                var ping = pair.Value.Ping;
                if (!markers.TryGetValue(pair.Key, out var renderer))
                {
                    var obj = new GameObject("Co-op ping");
                    obj.AddComponent<MeshFilter>();
                    renderer = obj.AddComponent<MeshRenderer>();
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    markers.Add(pair.Key, renderer);
                }
                int kind = (int)ping.Kind;
                renderer.sharedMaterial = colors[kind];
                renderer.GetComponent<MeshFilter>().sharedMesh = shapes[kind];
                var root = renderer.transform;
                var offset = new Vector3(ping.X, ping.Y, ping.Z) - eye;
                renderer.enabled = offset.sqrMagnitude > .04f;
                if (!renderer.enabled) continue;
                long age = now - pair.Value.ReceivedAt;
                float scale = Mathf.Clamp(offset.magnitude * .046f, .1f, 2.5f);
                scale *= 1 + .35f * Mathf.Clamp01(1 - age / 350f);
                scale *= Mathf.Clamp01((WorldPing.Lifetime - age) / 350f);
                root.localScale = Vector3.one * scale;
                Vector3 vertical = Mathf.Abs(Vector3.Dot(offset.normalized, up)) < .999f
                    ? up : (Mathf.Abs(offset.normalized.y) < .99f ? Vector3.up : Vector3.forward);
                root.SetPositionAndRotation(eye + offset * .985f, Quaternion.LookRotation(offset, vertical));
            }
        }

        public void Dispose()
        {
            foreach (var view in markers.Values) if (view) Object.Destroy(view.gameObject);
            markers.Clear();
            foreach (var mesh in shapes) Object.Destroy(mesh);
            foreach (var material in colors) Object.Destroy(material);
        }
    }
}
