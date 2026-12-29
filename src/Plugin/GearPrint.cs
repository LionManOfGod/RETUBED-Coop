using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Prints a picture on the front of a rig or the back of a pack, whichever one a player wears.
    // The surfaces that face that way become a mesh of their own. Its texture is what they
    // looked like, seen from that side, with the picture on top.
    internal static class GearPrint
    {
        private const int Size = 512;
        private const float Facing = .3f;

        private sealed class Piece
        {
            internal Renderer Source;
            internal Mesh Mesh;
            internal int[] Triangles, Part;
            internal Vector3[] At;
            internal Vector2[] Uv;
            internal readonly List<int> Facing = new List<int>();
            internal Dictionary<int, byte[]> Streams;
        }

        internal static int Printed;

        // How far each spot stands out toward the viewer, as seen from that side. Nothing there is minus infinity.
        internal const int Fine = 64;
        internal static (float[] Out, Vector2 Span)? TrialSeen;
        internal static bool TrialWanted;
        private static float[] Relief(List<Piece> pieces, bool back, Func<Vector3, Vector2> seen)
        {
            var relief = Enumerable.Repeat(float.NegativeInfinity, Fine * Fine).ToArray();
            foreach (var piece in pieces)
                foreach (int i in piece.Facing)
                {
                    Vector3 a = piece.At[piece.Triangles[i]], b = piece.At[piece.Triangles[i + 1]], c = piece.At[piece.Triangles[i + 2]];
                    Vector2 p = seen(a) * Fine, q = seen(b) * Fine, r = seen(c) * Fine;
                    float area = (q.x - p.x) * (r.y - p.y) - (r.x - p.x) * (q.y - p.y);
                    if (Mathf.Abs(area) < 1e-6f) continue;
                    int left = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(p.x, q.x, r.x))), right = Mathf.Min(Fine - 1, Mathf.CeilToInt(Mathf.Max(p.x, q.x, r.x)));
                    int low = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(p.y, q.y, r.y))), high = Mathf.Min(Fine - 1, Mathf.CeilToInt(Mathf.Max(p.y, q.y, r.y)));
                    for (int y = low; y <= high; y++)
                        for (int x = left; x <= right; x++)
                        {
                            float u = x + .5f, v = y + .5f;
                            float second = ((u - p.x) * (r.y - p.y) - (r.x - p.x) * (v - p.y)) / area, third = ((q.x - p.x) * (v - p.y) - (u - p.x) * (q.y - p.y)) / area;
                            if (second < 0 || third < 0 || second + third > 1) continue;
                            float z = (a.z + (b.z - a.z) * second + (c.z - a.z) * third) * (back ? -1 : 1);
                            if (z > relief[y * Fine + x]) relief[y * Fine + x] = z;
                        }
                }
            return relief;
        }

        // A pack such as the food bag has a part that stands out from the rest. A picture across that step
        // looks broken, so it goes to the largest place without one.
        private const float Step = .025f;
        private static Rect Level(float[] relief, Rect usual)
        {
            bool Jumps(float a, float b) => Mathf.Abs(a - b) > Step;
            int left = Mathf.RoundToInt(usual.x * Fine), low = Mathf.RoundToInt(usual.y * Fine), wide = Mathf.RoundToInt(usual.width * Fine), high = Mathf.RoundToInt(usual.height * Fine);
            bool broken = false;
            for (int y = low; y < low + high - 1 && !broken; y++)
            {
                int steps = 0;
                for (int x = left; x < left + wide; x++)
                {
                    float a = relief[y * Fine + x], b = relief[(y + 1) * Fine + x];
                    if (!float.IsInfinity(a) && !float.IsInfinity(b) && Jumps(a, b)) steps++;
                }
                broken = steps > wide / 2;
            }
            if (!broken) return usual;
            // How many bad spots there are below and left of each spot.
            var bad = new int[Fine + 1, Fine + 1];
            for (int y = 0; y < Fine; y++)
                for (int x = 0; x < Fine; x++)
                {
                    float here = relief[y * Fine + x];
                    bool wrong = float.IsInfinity(here) || x + 1 < Fine && Jumps(here, relief[y * Fine + x + 1]) || y + 1 < Fine && Jumps(here, relief[(y + 1) * Fine + x]);
                    bad[y + 1, x + 1] = (wrong ? 1 : 0) + bad[y, x + 1] + bad[y + 1, x] - bad[y, x];
                }
            // A picture less than two thirds as large would be too small.
            for (int w = wide; w >= wide * 2 / 3; w--)
            {
                int h = Mathf.Max(1, Mathf.RoundToInt(w * usual.height / usual.width));
                Rect? best = null;
                float near = float.MaxValue;
                for (int y = 0; y + h <= Fine; y++)
                    for (int x = 0; x + w <= Fine; x++)
                    {
                        if ((bad[y + h, x + w] - bad[y, x + w] - bad[y + h, x] + bad[y, x]) * 400 > w * h) continue;
                        float off = Mathf.Abs(x + w / 2f - Fine / 2f) * 2 + Mathf.Abs(y + h / 2f - Fine / 2f);
                        if (off >= near) continue;
                        near = off;
                        best = new Rect(x / (float)Fine, y / (float)Fine, w / (float)Fine, h / (float)Fine);
                    }
                if (best.HasValue) return best.Value;
            }
            return usual;
        }

        // Place gets each changed renderer with what is left of its mesh, the printed part and its material.
        internal enum Fit { Outline, Face, Dome }
        // A picture for the face is a square of this size, with the eyes at this height in it.
        internal const float FaceSize = .36f, EyeLine = .62f;
        internal const float Eyes = .044f;
        internal static Vector2 TrialLow;
        internal static void Apply(IEnumerable<Renderer> gear, Func<Renderer, Matrix4x4> into, Texture2D picture, bool back,
            Action<Renderer, Mesh, Mesh, Material> place, List<Object> made, Fit fit = Fit.Outline)
        {
            var pieces = new List<Piece>();
            Vector2 low = Vector2.one * float.MaxValue, high = Vector2.one * float.MinValue;
            foreach (var r in gear)
            {
                if (!r || !r.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh || !r.sharedMaterial || !r.sharedMaterial.HasProperty("_BaseMap")) continue;
                var piece = Read(r, filter.sharedMesh, into(r));
                if (piece == null) continue;
                for (int i = 0; i < piece.Triangles.Length; i += 3)
                {
                    Vector3 a = piece.At[piece.Triangles[i]], b = piece.At[piece.Triangles[i + 1]], c = piece.At[piece.Triangles[i + 2]];
                    if (Vector3.Cross(b - a, c - a).normalized.z * (back ? -1 : 1) < Facing) continue;
                    // The inside of the back of a helmet.
                    if (fit != Fit.Outline && a.z + b.z + c.z < 0) continue;
                    piece.Facing.Add(i);
                    foreach (var p in new[] { a, b, c }) { low = Vector2.Min(low, p); high = Vector2.Max(high, p); }
                }
                if (piece.Facing.Count != 0) pieces.Add(piece);
            }
            var span = high - low;
            if (pieces.Count == 0 || span.x < .02f || span.y < .02f) return;
            if (fit == Fit.Dome)
            {
                Vector2 Now(Vector3 p) => new Vector2((high.x - p.x) / span.x, (p.y - low.y) / span.y);
                // From the top down to the forehead. Straps, ear covers and a brim stay as they are.
                var relief = Relief(pieces, false, Now);
                float above = float.NegativeInfinity;
                int row = Fine - 1;
                for (; row >= 0; row--)
                {
                    float here = float.NegativeInfinity;
                    for (int x = Fine / 2 - 3; x < Fine / 2 + 3; x++) here = Mathf.Max(here, relief[row * Fine + x]);
                    if (!float.IsInfinity(above) && (float.IsInfinity(here) || here - above > .04f)) break;
                    above = here;
                }
                float brow = low.y + span.y * (row + 1) / Fine;
                foreach (var piece in pieces) piece.Facing.RemoveAll(i => (piece.At[piece.Triangles[i]].y + piece.At[piece.Triangles[i + 1]].y + piece.At[piece.Triangles[i + 2]].y) / 3 < brow - .004f);
                pieces.RemoveAll(piece => piece.Facing.Count == 0);
                low = Vector2.one * float.MaxValue;
                high = Vector2.one * float.MinValue;
                foreach (var piece in pieces)
                    foreach (int i in piece.Facing)
                        for (int k = 0; k < 3; k++) { Vector2 p = piece.At[piece.Triangles[i + k]]; low = Vector2.Min(low, p); high = Vector2.Max(high, p); }
                span = high - low;
                if (pieces.Count == 0 || span.x < .02f || span.y < .02f) return;
            }
            Vector2 Seen(Vector3 p) => new Vector2(back ? (p.x - low.x) / span.x : (high.x - p.x) / span.x, (p.y - low.y) / span.y);

            float shape = picture.width / (float)picture.height / (span.x / span.y), w = Mathf.Min(1, shape), h = Mathf.Min(1, 1 / shape);
            var spot = new Rect((1 - w) / 2, (1 - h) / 2, w, h);
            if (fit == Fit.Face)
            {
                float left = (high.x - FaceSize / 2) / span.x, bottom = (Eyes - FaceSize * EyeLine - low.y) / span.y;
                spot = new Rect(left, bottom, FaceSize / span.x, FaceSize / span.y);
            }
            TrialLow = low;
            if (TrialWanted && !back) TrialSeen = (Relief(pieces, back, Seen), span);
            if (back)
            {
                var relief = Relief(pieces, back, Seen);
                TrialSeen = (relief, span);
                var usual = spot;
                spot = Level(relief, spot);
                if (spot != usual)
                {
                    // What lies behind the part with the picture would show pieces of it through the gaps.
                    float least = float.MaxValue;
                    for (int y = Mathf.RoundToInt(spot.yMin * Fine); y < Mathf.RoundToInt(spot.yMax * Fine); y++)
                        for (int x = Mathf.RoundToInt(spot.xMin * Fine); x < Mathf.RoundToInt(spot.xMax * Fine); x++)
                            if (!float.IsInfinity(relief[y * Fine + x])) least = Mathf.Min(least, relief[y * Fine + x]);
                    foreach (var piece in pieces)
                        piece.Facing.RemoveAll(i => Enumerable.Range(i, 3).All(k => -piece.At[piece.Triangles[k]].z < least - Step));
                    pieces.RemoveAll(piece => piece.Facing.Count == 0);
                }
            }

            // What is nearest to the viewer is drawn last.
            float Depth(Piece piece, int i) => (piece.At[piece.Triangles[i]].z + piece.At[piece.Triangles[i + 1]].z + piece.At[piece.Triangles[i + 2]].z) * (back ? -1 : 1);
            var order = pieces.SelectMany(p => p.Facing.Select(i => (p, i))).OrderBy(t => Depth(t.p, t.i)).ToArray();
            // Bumps, shine and the like move along with the colors. The vertices keep their
            // tangents, so the bumps still point the right way.
            var looks = new Dictionary<string, RenderTexture>();
            var before = RenderTexture.active;
            var copy = GuideShirt.Copier();
            var ink = GuideShirt.Ink();
            GL.PushMatrix();
            try
            {
                GL.LoadOrtho();
                foreach (string name in pieces.SelectMany(p => p.Source.sharedMaterial.GetTexturePropertyNames()).Distinct())
                {
                    var sample = pieces.Select(p => p.Source.sharedMaterial).Where(m => m.HasProperty(name)).Select(m => m.GetTexture(name)).FirstOrDefault(t => t);
                    bool colors = name == "_BaseMap";
                    if (!colors && !(sample is Texture2D)) continue;
                    bool srgb = colors || UnityEngine.Experimental.Rendering.GraphicsFormatUtility.IsSRGBFormat(sample.graphicsFormat);
                    var look = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear) { useMipMap = true, autoGenerateMips = false, anisoLevel = 8 };
                    made.Add(look);
                    looks[name] = look;
                    Graphics.SetRenderTarget(look);
                    GL.Clear(false, true, colors ? new Color(0, 0, 0, .9f) : new Color(1, .5f, 1, .5f));
                    foreach (var (piece, i) in order)
                    {
                        var skins = piece.Source.sharedMaterials;
                        var skin = skins[Mathf.Min(piece.Part[i / 3], skins.Length - 1)];
                        var map = skin && skin.HasProperty(name) ? skin.GetTexture(name) : null;
                        if (!map && !colors) continue;
                        var tint = colors && skin && skin.HasProperty("_BaseColor") ? skin.GetColor("_BaseColor") : Color.white;
                        copy.mainTexture = map ? map : Texture2D.whiteTexture;
                        copy.SetColor("_Color", new Color(tint.r, tint.g, tint.b, 1));
                        copy.SetPass(0);
                        GL.Begin(GL.TRIANGLES);
                        for (int k = 0; k < 3; k++)
                        {
                            int v = piece.Triangles[i + k];
                            GL.TexCoord(piece.Uv[v]);
                            GL.Vertex(Seen(piece.At[v]));
                        }
                        GL.End();
                    }
                    if (colors)
                    {
                        GuideShirt.Draw(ink, picture, spot);
                    }
                    look.GenerateMips();
                }
            }
            finally
            {
                GL.PopMatrix();
                RenderTexture.active = before;
                Object.Destroy(copy);
                Object.Destroy(ink);
            }

            foreach (var piece in pieces)
            {
                var printed = piece.Facing.SelectMany(i => new[] { piece.Triangles[i], piece.Triangles[i + 1], piece.Triangles[i + 2] }).ToArray();
                var facing = new HashSet<int>(piece.Facing);
                var rest = Enumerable.Range(0, piece.Mesh.subMeshCount).Select(part => Enumerable.Range(0, piece.Triangles.Length / 3)
                    .Where(t => piece.Part[t] == part && !facing.Contains(t * 3)).SelectMany(t => new[] { piece.Triangles[t * 3], piece.Triangles[t * 3 + 1], piece.Triangles[t * 3 + 2] }).ToArray()).ToArray();
                var left = Copy(piece, rest, null);
                var top = Copy(piece, new[] { printed }, v => Seen(piece.At[v]));
                var material = new Material(piece.Source.sharedMaterial) { name = "Printed gear" };
                foreach (var look in looks)
                {
                    if (!material.HasProperty(look.Key) || look.Key != "_BaseMap" && !material.GetTexture(look.Key)) continue;
                    material.SetTexture(look.Key, look.Value);
                    material.SetTextureScale(look.Key, Vector2.one);
                    material.SetTextureOffset(look.Key, Vector2.zero);
                }
                if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
                made.Add(left);
                made.Add(top);
                made.Add(material);
                place(piece.Source, left, top, material);
                Printed++;
            }
        }

        private static float Number(byte[] data, int at, VertexAttributeFormat format) =>
            format == VertexAttributeFormat.Float16 ? Mathf.HalfToFloat(BitConverter.ToUInt16(data, at)) : BitConverter.ToSingle(data, at);

        private static Piece Read(Renderer source, Mesh mesh, Matrix4x4 into)
        {
            if (!mesh.HasVertexAttribute(VertexAttribute.TexCoord0) || mesh.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32 ||
                !(mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord0) is VertexAttributeFormat.Float16 or VertexAttributeFormat.Float32)) return null;
            int count = mesh.vertexCount;
            var streams = new Dictionary<int, byte[]>();
            for (int s = 0; s < mesh.vertexBufferCount; s++)
            {
                using var buffer = mesh.GetVertexBuffer(s);
                var data = new byte[count * mesh.GetVertexBufferStride(s)];
                buffer.GetData(data);
                streams[s] = data;
            }
            int[] all;
            using (var indices = mesh.GetIndexBuffer())
            {
                all = new int[indices.count];
                if (indices.stride == 4) indices.GetData(all);
                else
                {
                    var small = new ushort[indices.count];
                    indices.GetData(small);
                    for (int i = 0; i < small.Length; i++) all[i] = small[i];
                }
            }
            var triangles = new List<int>();
            var part = new List<int>();
            for (int p = 0; p < mesh.subMeshCount; p++)
            {
                var range = mesh.GetSubMesh(p);
                if (range.topology != MeshTopology.Triangles) return null;
                for (int i = 0; i < range.indexCount; i++) triangles.Add(all[range.indexStart + i] + range.baseVertex);
                for (int i = 0; i < range.indexCount / 3; i++) part.Add(p);
            }
            var piece = new Piece { Source = source, Mesh = mesh, Streams = streams, Triangles = triangles.ToArray(), Part = part.ToArray(), At = new Vector3[count], Uv = new Vector2[count] };
            int ps = mesh.GetVertexAttributeStream(VertexAttribute.Position), us = mesh.GetVertexAttributeStream(VertexAttribute.TexCoord0);
            int pAt = mesh.GetVertexAttributeOffset(VertexAttribute.Position), uAt = mesh.GetVertexAttributeOffset(VertexAttribute.TexCoord0);
            int pStep = mesh.GetVertexBufferStride(ps), uStep = mesh.GetVertexBufferStride(us);
            var kind = mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord0);
            int width = kind == VertexAttributeFormat.Float16 ? 2 : 4;
            for (int v = 0; v < count; v++)
            {
                int p = v * pStep + pAt, u = v * uStep + uAt;
                piece.At[v] = into.MultiplyPoint3x4(new Vector3(BitConverter.ToSingle(streams[ps], p), BitConverter.ToSingle(streams[ps], p + 4), BitConverter.ToSingle(streams[ps], p + 8)));
                piece.Uv[v] = new Vector2(Number(streams[us], u, kind), Number(streams[us], u + width, kind));
            }
            return piece;
        }

        // The same vertices with other triangles, and new texture coordinates if given.
        private static Mesh Copy(Piece piece, int[][] parts, Func<int, Vector2> uv)
        {
            const MeshUpdateFlags quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
            var from = piece.Mesh;
            var mesh = new Mesh { name = from.name + (uv == null ? " rest" : " printed") };
            mesh.SetVertexBufferParams(from.vertexCount, from.GetVertexAttributes());
            int stream = from.GetVertexAttributeStream(VertexAttribute.TexCoord0);
            foreach (var entry in piece.Streams)
            {
                var data = entry.Value;
                if (uv != null && entry.Key == stream)
                {
                    data = (byte[])data.Clone();
                    int step = from.GetVertexBufferStride(stream), at = from.GetVertexAttributeOffset(VertexAttribute.TexCoord0);
                    bool half = from.GetVertexAttributeFormat(VertexAttribute.TexCoord0) == VertexAttributeFormat.Float16;
                    for (int v = 0; v < from.vertexCount; v++)
                    {
                        var to = uv(v);
                        for (int k = 0; k < 2; k++)
                        {
                            var bytes = half ? BitConverter.GetBytes(Mathf.FloatToHalf(to[k])) : BitConverter.GetBytes(to[k]);
                            Buffer.BlockCopy(bytes, 0, data, v * step + at + k * bytes.Length, bytes.Length);
                        }
                    }
                }
                mesh.SetVertexBufferData(data, 0, 0, data.Length, entry.Key, quiet);
            }
            mesh.SetIndexBufferParams(parts.Sum(p => p.Length), IndexFormat.UInt32);
            mesh.subMeshCount = parts.Length;
            int start = 0;
            for (int p = 0; p < parts.Length; p++)
            {
                mesh.SetIndexBufferData(parts[p], 0, start, parts[p].Length, quiet);
                mesh.SetSubMesh(p, new SubMeshDescriptor(start, parts[p].Length), quiet);
                start += parts[p].Length;
            }
            mesh.bounds = from.bounds;
            return mesh;
        }
    }
}
