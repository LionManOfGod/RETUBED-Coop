using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace RetubedCoop
{
    // One wing of a door cut into even triangles: larger ones of metal, smaller ones of glass. Cut out of the game's own
    // mesh, so every piece looks like the place it came from. Doors of one kind share it.
    internal sealed class DoorShape
    {
        internal const float Metal = .26f, Glass = .14f;

        internal sealed class Cut
        {
            internal bool Glass, Rim;
            // Along the door, up, and through it.
            internal Vector2 A, B, C, Middle;
            internal float Low, High, Area;
            internal readonly List<int> Near = new List<int>();
            // For each side, the piece on the other side of it, or -1.
            internal readonly List<int>[] Sides = { new List<int>(), new List<int>(), new List<int>() };
            internal Mesh Solid;
            internal bool Cooked;
            internal List<Vert>[] Faces;
            internal List<Vert>[] Edges;
            internal Vector2 Corner(int i) => i == 0 ? A : i == 1 ? B : C;
        }

        internal struct Vert { internal Vector3 At, Normal; internal Vector2 Uv, Uv2; internal Color32 Color; }

        internal readonly Cut[] Cuts;
        internal readonly Rect? Window;
        internal readonly Mesh LinedFrame;
        internal readonly Rect Whole;
        internal readonly int MetalParts, GlassParts;
        // From the wing's own space to along, up and through, and back.
        internal readonly Matrix4x4 In, Out;
        private readonly Matrix4x4 frameOut, paneOut;
        private int cooked;
        internal bool Ready => cooked >= Cuts.Length;
        internal readonly float Low, High, PaneLow, PaneHigh;

        internal DoorShape(Transform wing, MeshFilter frame, MeshFilter pane, Bounds box)
        {
            var up = Snap(wing.InverseTransformDirection(Vector3.up));
            var through = box.size.x < box.size.y && box.size.x < box.size.z ? Vector3.right : box.size.y < box.size.z ? Vector3.up : Vector3.forward;
            if (Mathf.Abs(Vector3.Dot(up, through)) > .5f) throw new InvalidOperationException("A door that lies flat.");
            var along = Vector3.Cross(up, through);
            Out = new Matrix4x4(along, up, through, new Vector4(0, 0, 0, 1));
            In = Out.inverse;
            var a = In.MultiplyPoint3x4(box.min); var b = In.MultiplyPoint3x4(box.max);
            Whole = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
            Low = Mathf.Min(a.z, b.z); High = Mathf.Max(a.z, b.z);
            var toFrame = In * wing.worldToLocalMatrix * frame.transform.localToWorldMatrix;
            frameOut = toFrame.inverse;
            var metal = Read(frame.sharedMesh, toFrame);
            List<Vert>[] glass = null;
            if (pane)
            {
                var toPane = In * wing.worldToLocalMatrix * pane.transform.localToWorldMatrix;
                paneOut = toPane.inverse;
                glass = Read(pane.sharedMesh, toPane);
                var all = glass.SelectMany(g => g).Select(v => v.At).ToArray();
                float left = all.Min(v => v.x), right = all.Max(v => v.x), low = all.Min(v => v.y), high = all.Max(v => v.y);
                PaneLow = all.Min(v => v.z); PaneHigh = all.Max(v => v.z);
                if (PaneHigh - PaneLow < .01f) { PaneLow -= .005f; PaneHigh += .005f; }
                // The pane reaches a little under the metal. What counts is the hole.
                float Hole(float edge, float sign, bool side, float from, float to)
                {
                    float best = edge;
                    foreach (var v in metal.SelectMany(m => m))
                    {
                        float at = side ? v.At.x : v.At.y, other = side ? v.At.y : v.At.x;
                        if (other > from - .02f && other < to + .02f && (at - edge) * sign > -.001f && (at - edge) * sign < .08f && (at - best) * sign > 0) best = at;
                    }
                    return best;
                }
                Window = Rect.MinMaxRect(Hole(left, 1, true, low, high), Hole(low, 1, false, left, right), Hole(right, -1, true, low, high), Hole(high, -1, false, left, right));
            }
            var cuts = new List<Cut>();
            if (Window is { } hole)
            {
                float[] xs = { Whole.xMin, hole.xMin, hole.xMax, Whole.xMax }, ys = { Whole.yMin, hole.yMin, hole.yMax, Whole.yMax };
                for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) if (i != 1 || j != 1) Slice(cuts, Rect.MinMaxRect(xs[i], ys[j], xs[i + 1], ys[j + 1]), Metal, false);
                MetalParts = cuts.Count;
                Slice(cuts, hole, Glass, true);
            }
            else { Slice(cuts, Whole, Metal, false); MetalParts = cuts.Count; }
            GlassParts = cuts.Count - MetalParts;
            if (cuts.Count > 255) throw new InvalidOperationException("Too many pieces in a door.");
            Cuts = cuts.ToArray();
            foreach (var cut in Cuts)
            {
                cut.Middle = (cut.A + cut.B + cut.C) / 3;
                cut.Area = Mathf.Abs(Cross(cut.B - cut.A, cut.C - cut.A)) / 2;
                cut.Low = cut.Glass ? PaneLow : Low;
                cut.High = cut.Glass ? PaneHigh : High;
                cut.Rim = !cut.Glass && new[] { cut.A, cut.B, cut.C }.Any(p => p.y < Whole.yMin + .01f || p.y > Whole.yMax - .01f);
                cut.Faces = (cut.Glass ? glass : metal).Select(m => Clip(m, cut)).ToArray();
            }
            for (int i = 0; i < Cuts.Length; i++)
                for (int j = 0; j < Cuts.Length; j++)
                {
                    if (i == j) continue;
                    for (int s = 0; s < 3; s++)
                        for (int t = 0; t < 3; t++)
                            if (Touch(Cuts[i].Corner(s), Cuts[i].Corner((s + 1) % 3), Cuts[j].Corner(t), Cuts[j].Corner((t + 1) % 3)))
                            {
                                Cuts[i].Sides[s].Add(j);
                                if (!Cuts[i].Near.Contains(j)) Cuts[i].Near.Add(j);
                            }
                }
            foreach (var cut in Cuts) Rims(cut);
            if (Window is { } opening) LinedFrame = LineWindow(metal, opening);
        }

        // Frost used to hide the open space between the two metal faces. Close
        // the reveal with the same opaque material, even when all the glass is gone.
        // Bake it into the shared frame once, without extra renderers or colliders.
        private Mesh LineWindow(List<Vert>[] metal, Rect hole)
        {
            Vector2[] corners = { hole.min, new(hole.xMax, hole.yMin), hole.max, new(hole.xMin, hole.yMax) };
            var rim = new List<Vert>();
            var vertices = metal.SelectMany(s => s).ToArray();
            for (int side = 0; side < 4; side++)
            {
                var a = corners[side];
                var b = corners[(side + 1) % 4];
                var edge = (b - a).normalized;
                var inward = new Vector2(-edge.y, edge.x);
                var center = (a + b) / 2;
                var nearest = vertices.OrderBy(v => ((Vector2)v.At - center).sqrMagnitude).First();
                var around = vertices.Where(v => Mathf.Abs(Vector2.Dot((Vector2)v.At - center, inward)) < .025f &&
                    Mathf.Abs(Vector2.Dot((Vector2)v.At - center, edge)) <= (b - a).magnitude * .5f + .005f).ToArray();
                float low = around.Length > 0 ? Mathf.Min(PaneLow, around.Min(v => v.At.z)) : Low;
                float high = around.Length > 0 ? Mathf.Max(PaneHigh, around.Max(v => v.At.z)) : High;
                Vert Point(Vector2 p, float depth, Vector3 normal)
                {
                    var v = nearest;
                    v.At = new Vector3(p.x, p.y, depth);
                    v.Normal = normal;
                    v.Uv += new Vector2(Vector2.Dot(p - center, edge), depth) * .003f;
                    return v;
                }
                void Quad(Vert p, Vert q, Vert r, Vert t)
                {
                    if (Vector3.Dot(Vector3.Cross(q.At - p.At, r.At - p.At), p.Normal) < 0) (q,t) = (t,q);
                    rim.AddRange(new[] { p,q,r,p,r,t });
                }
                // Recess the lip under the riveted face, avoiding coplanar flicker.
                low = Mathf.Min(PaneLow, low + .002f);
                high = Mathf.Max(PaneHigh, high - .002f);
                var lip = inward * .002f;
                var recess = inward * .008f;
                Quad(Point(a + lip, low, inward), Point(b + lip, low, inward),
                     Point(b + lip, high, inward), Point(a + lip, high, inward));
                foreach (var normal in new[] { Vector3.forward, Vector3.back })
                {
                    float z = normal.z > 0 ? high : low;
                    Quad(Point(a + lip, z, normal), Point(b + lip, z, normal),
                         Point(b - recess, z, normal), Point(a - recess, z, normal));
                }
            }
            metal[0].AddRange(rim);
            return Build(metal.ToList(), frameOut);
        }

        private static Vector3 Snap(Vector3 v)
        {
            float x = Mathf.Abs(v.x), y = Mathf.Abs(v.y), z = Mathf.Abs(v.z);
            return x > y && x > z ? new Vector3(Mathf.Sign(v.x), 0, 0) : y > z ? new Vector3(0, Mathf.Sign(v.y), 0) : new Vector3(0, 0, Mathf.Sign(v.z));
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        private static void Slice(List<Cut> into, Rect area, float size, bool glass)
        {
            if (area.width < .01f || area.height < .01f) return;
            int across = Mathf.Max(1, Mathf.RoundToInt(area.width / size)), up = Mathf.Max(1, Mathf.RoundToInt(area.height / size));
            for (int j = 0; j < up; j++)
                for (int i = 0; i < across; i++)
                {
                    float a = area.xMin + area.width * i / across, b = area.xMin + area.width * (i + 1) / across;
                    float c = area.yMin + area.height * j / up, d = area.yMin + area.height * (j + 1) / up;
                    Vector2 one = new Vector2(a, c), two = new Vector2(b, c), three = new Vector2(b, d), four = new Vector2(a, d);
                    if ((i + j) % 2 != 0) { into.Add(new Cut { A = one, B = two, C = three, Glass = glass }); into.Add(new Cut { A = one, B = three, C = four, Glass = glass }); }
                    else { into.Add(new Cut { A = one, B = two, C = four, Glass = glass }); into.Add(new Cut { A = two, B = three, C = four, Glass = glass }); }
                }
        }

        // Two edges that lie on each other for more than a centimeter.
        private static bool Touch(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            var way = b - a;
            float length = way.magnitude;
            way /= length;
            if (Mathf.Abs(Cross(way, c - a)) > .002f || Mathf.Abs(Cross(way, d - a)) > .002f) return false;
            float from = Vector2.Dot(c - a, way), to = Vector2.Dot(d - a, way);
            return Mathf.Min(length, Mathf.Max(from, to)) - Mathf.Max(0, Mathf.Min(from, to)) > .01f;
        }

        private static List<Vert> Clip(List<Vert> source, Cut cut)
        {
            var result = new List<Vert>();
            var shape = new List<Vert>(8);
            var next = new List<Vert>(8);
            for (int t = 0; t < source.Count; t += 3)
            {
                shape.Clear();
                shape.Add(source[t]); shape.Add(source[t + 1]); shape.Add(source[t + 2]);
                for (int side = 0; side < 3 && shape.Count > 2; side++)
                {
                    Vector2 from = cut.Corner(side), way = (cut.Corner((side + 1) % 3) - from).normalized;
                    next.Clear();
                    for (int i = 0; i < shape.Count; i++)
                    {
                        Vert a = shape[i], b = shape[(i + 1) % shape.Count];
                        float da = Cross(way, (Vector2)a.At - from) + .00005f, db = Cross(way, (Vector2)b.At - from) + .00005f;
                        if (da >= 0) next.Add(a);
                        if (da >= 0 != db >= 0) next.Add(Between(a, b, da / (da - db)));
                    }
                    (shape, next) = (next, shape);
                }
                for (int i = 2; i < shape.Count; i++)
                {
                    if (Vector3.Cross(shape[i - 1].At - shape[0].At, shape[i].At - shape[0].At).sqrMagnitude < 1e-12f) continue;
                    result.Add(shape[0]); result.Add(shape[i - 1]); result.Add(shape[i]);
                }
            }
            return result;
        }

        private static Vert Between(Vert a, Vert b, float t) => new Vert
        {
            At = Vector3.Lerp(a.At, b.At, t), Normal = Vector3.Lerp(a.Normal, b.Normal, t), Uv = Vector2.Lerp(a.Uv, b.Uv, t),
            Uv2 = Vector2.Lerp(a.Uv2, b.Uv2, t), Color = Color32.Lerp(a.Color, b.Color, t)
        };

        // The broken edges, only seen where the next piece is gone.
        private static void Rims(Cut cut)
        {
            cut.Edges = new List<Vert>[3];
            var paint = cut.Faces.FirstOrDefault(f => f.Count > 0)?[0] ?? new Vert { Color = new Color32(255, 255, 255, 255) };
            for (int s = 0; s < 3; s++)
            {
                Vector2 a = cut.Corner(s), b = cut.Corner((s + 1) % 3), way = (b - a).normalized;
                paint.Normal = new Vector3(way.y, -way.x, 0);
                Vert At(Vector2 p, float z) { var v = paint; v.At = new Vector3(p.x, p.y, z); v.Uv += new Vector2((p - a).magnitude, z) * .05f; return v; }
                Vert one = At(a, cut.Low), two = At(b, cut.Low), three = At(b, cut.High), four = At(a, cut.High);
                var quad = new List<Vert> { one, two, three, one, three, four };
                if (Vector3.Dot(Vector3.Cross(two.At - one.At, three.At - one.At), paint.Normal) < 0) quad = new List<Vert> { one, three, two, one, four, three };
                cut.Edges[s] = quad;
            }
        }

        // A few at a time: shapes that things bump into take the longest.
        internal void Cook(int count)
        {
            for (; count > 0 && cooked < Cuts.Length; count--, cooked++) if (Cuts[cooked].Glass) Solid(Cuts[cooked]);
        }

        internal void Drop() { if (LinedFrame) UnityEngine.Object.Destroy(LinedFrame); foreach (var cut in Cuts) if (cut.Solid) UnityEngine.Object.Destroy(cut.Solid); }

        // In the space of the wing.
        internal Mesh Solid(Cut cut)
        {
            if (cut.Cooked) return cut.Solid;
            cut.Cooked = true;
            var corners = new Vector3[6];
            for (int i = 0; i < 3; i++)
            {
                corners[i] = Out.MultiplyPoint3x4(new Vector3(cut.Corner(i).x, cut.Corner(i).y, cut.Low));
                corners[i + 3] = Out.MultiplyPoint3x4(new Vector3(cut.Corner(i).x, cut.Corner(i).y, cut.High));
            }
            cut.Solid = new Mesh { name = "Co-op door piece", vertices = corners, triangles = new[] { 0, 2, 1, 3, 4, 5, 0, 1, 4, 0, 4, 3, 1, 2, 5, 1, 5, 4, 2, 0, 3, 2, 3, 5 } };
            Physics.BakeMesh(cut.Solid.GetInstanceID(), true);
            return cut.Solid;
        }

        // The look of some pieces together, for the metal's or the glass's own renderer.
        internal Mesh Look(IEnumerable<int> pieces, Func<int, bool> there, bool glass)
        {
            int subs = 1;
            var lists = new List<List<Vert>>();
            foreach (int i in pieces)
            {
                var cut = Cuts[i];
                if (cut.Glass != glass) continue;
                subs = cut.Faces.Length;
                while (lists.Count < subs) lists.Add(new List<Vert>());
                bool Bare(int s) => cut.Sides[s].Any(n => !there(n));
                for (int m = 0; m < subs; m++) lists[m].AddRange(cut.Faces[m]);
                for (int s = 0; s < 3; s++) if (Bare(s)) lists[0].AddRange(cut.Edges[s]);
            }
            while (lists.Count < subs) lists.Add(new List<Vert>());
            return Build(lists, glass ? paneOut : frameOut);
        }

        // Pieces that fly, with all their edges, in the space of the wing.
        internal Mesh Look(IReadOnlyList<Cut> cuts)
        {
            var lists = cuts[0].Faces.Select(_ => new List<Vert>()).ToList();
            foreach (var cut in cuts)
            {
                for (int m = 0; m < lists.Count; m++) lists[m].AddRange(cut.Faces[m]);
                foreach (var edge in cut.Edges) lists[0].AddRange(edge);
            }
            return Build(lists, Out);
        }

        private static Mesh Build(List<List<Vert>> lists, Matrix4x4 to)
        {
            int total = lists.Sum(l => l.Count);
            var at = new Vector3[total]; var normals = new Vector3[total]; var uv = new Vector2[total]; var uv2 = new Vector2[total]; var colors = new Color32[total];
            var mesh = new Mesh { name = "Co-op door", indexFormat = total > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            int n0 = 0;
            foreach (var list in lists)
                foreach (var v in list)
                {
                    at[n0] = to.MultiplyPoint3x4(v.At);
                    normals[n0] = to.MultiplyVector(v.Normal).normalized;
                    uv[n0] = v.Uv; uv2[n0] = v.Uv2; colors[n0++] = v.Color;
                }
            mesh.vertices = at; mesh.normals = normals; mesh.uv = uv; mesh.uv2 = uv2; mesh.colors32 = colors;
            mesh.subMeshCount = lists.Count;
            // A mirrored space turns the triangles inside out.
            bool turned = to.determinant < 0;
            int from = 0;
            for (int m = 0; m < lists.Count; m++)
            {
                var order = new int[lists[m].Count];
                for (int i = 0; i < order.Length; i++) order[i] = from + (turned ? i - i % 3 + 2 - i % 3 : i);
                mesh.SetTriangles(order, m);
                from += order.Length;
            }
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        // The piece at a place, or the nearest one that is still there.
        internal int At(Vector2 at, Func<int, bool> there, bool? glass = null)
        {
            int best = -1;
            float near = float.MaxValue;
            for (int i = 0; i < Cuts.Length; i++)
            {
                if (!there(i) || glass is { } only && Cuts[i].Glass != only) continue;
                float far = Away(Cuts[i], at);
                if (far < near) { near = far; best = i; }
            }
            return best;
        }

        internal static float Away(Cut cut, Vector2 at)
        {
            bool inside = true;
            float near = float.MaxValue;
            for (int s = 0; s < 3; s++)
            {
                Vector2 a = cut.Corner(s), way = cut.Corner((s + 1) % 3) - a;
                if (Cross(way, at - a) < 0) inside = false;
                near = Mathf.Min(near, (a + way * Mathf.Clamp01(Vector2.Dot(at - a, way) / way.sqrMagnitude) - at).magnitude);
            }
            return inside ? 0 : near;
        }

        // What nothing holds any more: metal hangs from the top or stands on the bottom, glass sits in metal or in other glass.
        internal List<int> Loose(bool[] gone)
        {
            var held = new bool[Cuts.Length];
            var open = new Stack<int>();
            for (int i = 0; i < Cuts.Length; i++) if (Cuts[i].Rim && !gone[i]) { held[i] = true; open.Push(i); }
            while (open.Count > 0)
            {
                int i = open.Pop();
                foreach (int n in Cuts[i].Near)
                    if (!held[n] && !gone[n] && (!Cuts[i].Glass || Cuts[n].Glass)) { held[n] = true; open.Push(n); }
            }
            var loose = new List<int>();
            for (int i = 0; i < Cuts.Length; i++) if (!held[i] && !gone[i]) loose.Add(i);
            return loose;
        }

        // The game's meshes are only on the graphics card. One list of corners for each material.
        private static List<Vert>[] Read(Mesh mesh, Matrix4x4 to)
        {
            int count = mesh.vertexCount;
            var streams = new Dictionary<int, byte[]>();
            float[] Values(VertexAttribute what)
            {
                if (!mesh.HasVertexAttribute(what)) return null;
                int stream = mesh.GetVertexAttributeStream(what), stride = mesh.GetVertexBufferStride(stream), size = mesh.GetVertexAttributeDimension(what);
                if (!streams.TryGetValue(stream, out var data))
                {
                    using var buffer = mesh.GetVertexBuffer(stream);
                    streams[stream] = data = new byte[count * stride];
                    buffer.GetData(data);
                }
                var form = mesh.GetVertexAttributeFormat(what);
                int offset = mesh.GetVertexAttributeOffset(what);
                var values = new float[count * 4];
                for (int v = 0; v < count; v++)
                    for (int i = 0; i < size && i < 4; i++)
                    {
                        int from = v * stride + offset;
                        values[v * 4 + i] = form switch
                        {
                            VertexAttributeFormat.Float32 => BitConverter.ToSingle(data, from + i * 4),
                            VertexAttributeFormat.Float16 => Mathf.HalfToFloat(BitConverter.ToUInt16(data, from + i * 2)),
                            VertexAttributeFormat.UNorm8 => data[from + i] / 255f,
                            VertexAttributeFormat.SNorm8 => Mathf.Max(-1, (sbyte)data[from + i] / 127f),
                            VertexAttributeFormat.UNorm16 => BitConverter.ToUInt16(data, from + i * 2) / 65535f,
                            VertexAttributeFormat.SNorm16 => Mathf.Max(-1, BitConverter.ToInt16(data, from + i * 2) / 32767f),
                            _ => throw new NotSupportedException($"{what} is {form}")
                        };
                    }
                return values;
            }
            var at = Values(VertexAttribute.Position);
            var normal = Values(VertexAttribute.Normal);
            var uv = Values(VertexAttribute.TexCoord0);
            var uv2 = Values(VertexAttribute.TexCoord1);
            var color = Values(VertexAttribute.Color);
            var verts = new Vert[count];
            for (int i = 0; i < count; i++)
                verts[i] = new Vert
                {
                    At = to.MultiplyPoint3x4(new Vector3(at[i * 4], at[i * 4 + 1], at[i * 4 + 2])),
                    Normal = normal == null ? Vector3.forward : to.MultiplyVector(new Vector3(normal[i * 4], normal[i * 4 + 1], normal[i * 4 + 2])).normalized,
                    Uv = uv == null ? default : new Vector2(uv[i * 4], uv[i * 4 + 1]),
                    Uv2 = uv2 == null ? default : new Vector2(uv2[i * 4], uv2[i * 4 + 1]),
                    Color = color == null ? new Color32(255, 255, 255, 255) : (Color32)new Color(color[i * 4], color[i * 4 + 1], color[i * 4 + 2], color[i * 4 + 3])
                };
            using var indices = mesh.GetIndexBuffer();
            var order = new int[indices.count];
            if (indices.stride == 4) indices.GetData(order);
            else
            {
                var small = new ushort[indices.count];
                indices.GetData(small);
                for (int i = 0; i < small.Length; i++) order[i] = small[i];
            }
            var parts = new List<Vert>[mesh.subMeshCount];
            bool turned = to.determinant < 0;
            for (int m = 0; m < parts.Length; m++)
            {
                var sub = mesh.GetSubMesh(m);
                parts[m] = new List<Vert>(sub.indexCount);
                for (int i = 0; i + 2 < sub.indexCount; i += 3)
                {
                    int a = order[sub.indexStart + i] + sub.baseVertex, b = order[sub.indexStart + i + 1] + sub.baseVertex, c = order[sub.indexStart + i + 2] + sub.baseVertex;
                    parts[m].Add(verts[a]); parts[m].Add(verts[turned ? c : b]); parts[m].Add(verts[turned ? b : c]);
                }
            }
            return parts;
        }
    }
}
