using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Another player's name around their head, in green with a dark outline that keeps it readable on any gear.
    // It hugs what is worn there, turns to the viewer and is never wider than the head.
    internal sealed class NameTag : IDisposable
    {
        private const float Middle = 38, Off = .006f;
        // In degrees around the head: capital letters, the longest name and the room for the outline.
        private const float Tall = 17, Longest = 112, Edge = 4, Dots = 6;
        private const int Columns = 40, Lanes = 6, Turns = 48, Tilts = 24;
        private static readonly Vector3[] at = new Vector3[(Columns + 1) * (Lanes + 1)];
        internal static readonly Color32 Squad = new Color32(0, 240, 20, 255), Enemy = new Color32(255, 140, 0, 255), Marked = new Color32(255, 25, 25, 255);
        private static readonly Color32 Outline = new Color32(8, 10, 8, 255);
        private static byte[] sheet;
        private static TMP_FontAsset font;
        private readonly GameObject band = new GameObject("Co-op name tag");
        private readonly Mesh mesh = new Mesh { name = "Co-op name tag" };
        private readonly MeshRenderer renderer;
        private readonly Material material;
        private readonly float[,] radius = new float[Turns, Tilts], full = new float[Turns, Tilts];
        private Texture2D picture;
        // Every name is drawn once and every head measured once.
        private static readonly Dictionary<(string, byte, byte), (Texture2D Picture, float Wide, float Half)> pictures = new Dictionary<(string, byte, byte), (Texture2D, float, float)>();
        private static readonly Dictionary<string, (float[,] Radius, float[,] Full, float Brim)> heads = new Dictionary<string, (float[,], float[,], float)>();
        private string name;
        private Color32 shade;
        private float wide, half, brim;
        // Nobody reads it from farther away.
        internal const float Readable = 70;
        // The shape is made for one view of the head. It goes along with the head and is only made again for another one:
        // a quarter of a millisecond for each tag, in every picture, was most of what the bots in a raid cost.
        private bool shaped;
        private Vector3 shapedSight, shapedUp;
        private float shapedFar;
        internal static int Shapes;
        // With a whole squad close by they take turns.
        private static int shapesIn, shapesNow;
        internal bool Shown => band && band.activeSelf;
        internal IEnumerable<Renderer> Renderers => new Renderer[] { renderer };

        internal NameTag()
        {
            mesh.MarkDynamic();
            mesh.vertices = at;
            var uv = new Vector2[at.Length];
            var triangles = new List<int>();
            for (int x = 0; x <= Columns; x++)
                for (int y = 0; y <= Lanes; y++)
                {
                    int i = x * (Lanes + 1) + y;
                    uv[i] = new Vector2(x / (float)Columns, y / (float)Lanes);
                    if (x < Columns && y < Lanes) triangles.AddRange(new[] { i, i + 1, i + Lanes + 2, i, i + Lanes + 2, i + Lanes + 1 });
                }
            mesh.uv = uv;
            mesh.colors32 = Enumerable.Repeat((Color32)Color.white, at.Length).ToArray();
            mesh.triangles = triangles.ToArray();
            band.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = band.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            material = new Material(Canvas.GetDefaultCanvasMaterial()) { name = "Co-op name tag" };
            // Behind a wall there is no tag.
            material.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
            renderer.sharedMaterial = material;
            band.SetActive(false);
        }

        internal static bool Measured(IEnumerable<(Renderer Piece, Matrix4x4 Into)> pieces) => heads.ContainsKey(HeadKey(pieces));
        // Which meshes, and where on the head to the half centimetre.
        private static string HeadKey(IEnumerable<(Renderer Piece, Matrix4x4 Into)> pieces)
        {
            var key = new System.Text.StringBuilder();
            foreach (var (piece, into) in pieces)
            {
                key.Append(piece.GetComponent<MeshFilter>().sharedMesh.GetInstanceID());
                for (int i = 0; i < 12; i++) key.Append(' ').Append(Mathf.RoundToInt(into[i % 3, i / 3] * 200));
                key.Append(';');
            }
            return key.ToString();
        }
        // Pieces are what is on the head, with the way into the space of the head.
        internal void Fit(IEnumerable<(Renderer Piece, Matrix4x4 Into)> pieces)
        {
            string key = HeadKey(pieces);
            name = null;
            shaped = false;
            if (heads.TryGetValue(key, out var head))
            {
                Array.Copy(head.Radius, radius, radius.Length);
                Array.Copy(head.Full, full, full.Length);
                brim = head.Brim;
                return;
            }
            Array.Clear(radius, 0, radius.Length);
            foreach (var (piece, into) in pieces)
            {
                var (points, _, _, triangles) = GuideShirt.Read(piece.GetComponent<MeshFilter>().sharedMesh);
                for (int i = 0; i < points.Length; i++) points[i] = into.MultiplyPoint3x4(points[i]);
                for (int i = 0; i + 2 < triangles.Length; i += 3)
                {
                    Vector3 a = points[triangles[i]], b = points[triangles[i + 1]], c = points[triangles[i + 2]];
                    if (a.sqrMagnitude > .16f || b.sqrMagnitude > .16f || c.sqrMagnitude > .16f) continue;
                    int steps = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max((a - b).magnitude, (a - c).magnitude, (b - c).magnitude) / .012f), 1, 12);
                    for (int u = 0; u <= steps; u++)
                        for (int v = 0; u + v <= steps; v++) Note(a + (b - a) * u / steps + (c - a) * v / steps);
                }
            }
            Close();
            Array.Copy(radius, full, radius.Length);
            Trim();
            if (heads.Count >= 200) heads.Clear();
            heads[key] = ((float[,])radius.Clone(), (float[,])full.Clone(), brim);
            name = null;
        }

        private static (int, int) Place(Vector3 way) => (
            (int)Mathf.Repeat(Mathf.Atan2(way.x, way.z) / (2 * Mathf.PI) * Turns, Turns - .001f),
            Mathf.Clamp((int)((Mathf.Asin(Mathf.Clamp(way.normalized.y, -1, 1)) / Mathf.PI + .5f) * Tilts), 0, Tilts - 1));

        private void Note(Vector3 point)
        {
            var (turn, tilt) = Place(point);
            radius[turn, tilt] = Mathf.Max(radius[turn, tilt], point.magnitude);
        }

        // Fills gaps from beside them, then rounds off steps without going under any.
        private void Close()
        {
            for (int pass = 0; pass < Turns; pass++)
            {
                bool gaps = false;
                Each((x, y, around) => radius[x, y] > 0 ? radius[x, y] : around.Where(r => r > 0).DefaultIfEmpty(0).Average());
                foreach (float r in radius) gaps |= r <= 0;
                if (!gaps) break;
            }
            Each((x, y, around) => radius[x, y] > 0 ? Mathf.Max(radius[x, y], around.Average()) : .16f);
        }

        // A brim sticks out under the band instead of carrying it along or cutting through the name.
        private void Trim()
        {
            brim = -90;
            for (int y = 0; y < Tilts; y++)
            {
                float most = Enumerable.Range(0, Turns).Select(x => radius[x, y]).OrderBy(r => r).ElementAt(Turns / 2) * 1.12f;
                float up = (y + 1f) / Tilts * 180 - 90;
                for (int x = 0; x < Turns; x++)
                {
                    if (radius[x, y] > most * 1.15f && up > 0 && up < 35) brim = up;
                    radius[x, y] = Mathf.Min(radius[x, y], most);
                }
            }
        }

        private void Each(Func<int, int, float[], float> change)
        {
            var next = new float[Turns, Tilts];
            for (int x = 0; x < Turns; x++)
                for (int y = 0; y < Tilts; y++)
                {
                    var around = new float[9];
                    for (int i = 0; i < 9; i++) around[i] = radius[(x + i % 3 - 1 + Turns) % Turns, Mathf.Clamp(y + i / 3 - 1, 0, Tilts - 1)];
                    next[x, y] = change(x, y, around);
                }
            Array.Copy(next, radius, next.Length);
        }

        private static float Out(float[,] radius, Vector3 way)
        {
            float x = Mathf.Repeat(Mathf.Atan2(way.x, way.z) / (2 * Mathf.PI) * Turns - .5f, Turns), y = Mathf.Clamp((Mathf.Asin(Mathf.Clamp(way.y, -1, 1)) / Mathf.PI + .5f) * Tilts - .5f, 0, Tilts - 1.001f);
            int a = (int)x % Turns, b = (a + 1) % Turns, c = (int)y;
            return Mathf.Lerp(Mathf.Lerp(radius[a, c], radius[b, c], x - (int)x), Mathf.Lerp(radius[a, c + 1], radius[b, c + 1], x - (int)x), y - c);
        }

        internal void Show(Transform head, string text, Vector3 eye, Color32 color, bool patient = false)
        {
            var sight = eye - head.position;
            float distance = sight.magnitude;
            if (distance < .3f || distance > Readable) { Hide(); return; }
            if (text != name || !picture || color.r != shade.r || color.g != shade.g)
            {
                if (patient && !pictures.ContainsKey((text, color.r, color.g)) && !Heavy.Room()) { Hide(); return; }
                name = text;
                shade = color;
                if (!pictures.TryGetValue((text, color.r, color.g), out var known) || !known.Picture)
                {
                    var drawn = Draw(text);
                    pictures[(text, color.r, color.g)] = known = (drawn, wide, half);
                }
                (picture, wide, half) = known;
                material.mainTexture = picture;
                shaped = false;
            }
            sight /= distance;
            band.transform.SetPositionAndRotation(head.position, head.rotation);
            var turned = Quaternion.Inverse(head.rotation);
            Vector3 seenFrom = turned * sight, above = turned * Vector3.up;
            float may = Mathf.Clamp(distance * .25f, 1, 4);
            if (shapesIn != Time.frameCount) { shapesIn = Time.frameCount; shapesNow = 0; }
            float off = shaped ? Mathf.Max(Vector3.Angle(seenFrom, shapedSight) / may, Vector3.Angle(above, shapedUp) / may, Mathf.Abs(distance - shapedFar) / (shapedFar * .15f)) : 99;
            if (off < 1 || off < 2.5f && shapesNow >= 2)
            {
                if (!band.activeSelf) band.SetActive(true);
                return;
            }
            (shaped, shapedSight, shapedUp, shapedFar) = (true, seenFrom, above, distance);
            Shapes++;
            shapesNow++;
            var up = Vector3.ProjectOnPlane(Mathf.Abs(sight.y) < .98f ? Vector3.up : head.up, sight).normalized;
            var right = Vector3.Cross(up, -sight);
            var back = Quaternion.Inverse(head.rotation);
            // Seen from over the head the name comes down toward the viewer, or half of it would be behind the top.
            // Seen from below it goes up, or it would be on the face.
            float over = Mathf.Asin(Mathf.Clamp(Vector3.Dot(sight, head.up), -1, 1)) * Mathf.Rad2Deg;
            float center = Mathf.Clamp(Mathf.Max(Middle, brim + half) - (over > 0 ? .6f : .9f) * over, 0, 66);
            // The way around is shorter near the top, so the name takes more of it to stay as wide.
            float spread = Mathf.Min(wide * Mathf.Cos(Middle * Mathf.Deg2Rad) / Mathf.Cos(center * Mathf.Deg2Rad), 85);
            for (int x = 0; x <= Columns; x++)
            {
                float turn = Mathf.Lerp(-spread, spread, x / (float)Columns) * Mathf.Deg2Rad;
                var flat = sight * Mathf.Cos(turn) + right * Mathf.Sin(turn);
                for (int y = 0; y <= Lanes; y++)
                {
                    float tilt = (center + Mathf.Lerp(-half, half, y / (float)Lanes)) * Mathf.Deg2Rad;
                    var way = flat * Mathf.Cos(tilt) + up * Mathf.Sin(tilt);
                    at[x * (Lanes + 1) + y] = back * Before(way * (Out(radius, back * way) + Off), sight * distance, back);
                }
            }
            mesh.vertices = at;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * .8f);
            if (!band.activeSelf) band.SetActive(true);
        }

        // A brim between the name and the viewer would cover it. The name then lies on the brim, at the same
        // place in view.
        private Vector3 Before(Vector3 point, Vector3 eye, Quaternion back)
        {
            if (brim < 0) return point;
            var way = (eye - point).normalized;
            for (float far = .24f; far > 0; far -= .012f)
            {
                var there = point + way * far;
                float away = there.magnitude;
                if (away < Out(full, back * there / away) + Off) return point + way * (far + .012f);
            }
            return point;
        }

        internal void Hide() { if (band && band.activeSelf) band.SetActive(false); }

        private static bool Letters()
        {
            if (sheet != null && font) return true;
            font = TMP_Settings.defaultFontAsset;
            if (!font || !font.HasCharacter('A')) font = Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault(f => f.atlasTexture && f.HasCharacter('A') && f.HasCharacter('z') && f.HasCharacter('0'));
            if (!font) return false;
            var atlas = font.atlasTexture;
            var target = RenderTexture.GetTemporary(atlas.width, atlas.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var before = RenderTexture.active;
            var copy = new Texture2D(atlas.width, atlas.height, TextureFormat.RGBA32, false, true);
            var copier = GuideShirt.Copier();
            try
            {
                Graphics.Blit(atlas, target, copier);
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0, 0, atlas.width, atlas.height), 0, 0);
                sheet = copy.GetPixels32().Select(c => c.a).ToArray();
            }
            finally { RenderTexture.active = before; RenderTexture.ReleaseTemporary(target); Object.Destroy(copy); Object.Destroy(copier); }
            Debug.Log($"[Tag] Letters from {font.name} {atlas.width}x{atlas.height}.");
            return true;
        }

        private Texture2D Draw(string text)
        {
            var glyphs = Letters() ? text.Select(c => font.characterLookupTable.TryGetValue(c, out var known) ? known.glyph : null).Where(g => g != null).ToArray() : Array.Empty<Glyph>();
            float bold = font ? font.faceInfo.pointSize * .06f : 0;
            float width = glyphs.Sum(g => g.metrics.horizontalAdvance + bold), scale = 0, below = 0;
            wide = half = Edge;
            if (width > 0)
            {
                float top = glyphs.Max(g => g.metrics.horizontalBearingY);
                below = Mathf.Max(0, glyphs.Max(g => g.metrics.height - g.metrics.horizontalBearingY));
                scale = Mathf.Min(Tall / font.faceInfo.capLine, Longest / width) * Dots;
                wide = width * scale / Dots / 2 + Edge;
                half = (top + below) * scale / Dots / 2 + Edge;
            }
            int across = Mathf.CeilToInt(2 * wide * Dots), high = Mathf.CeilToInt(2 * half * Dots);
            var pixels = new Color32[across * high];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(Outline.r, Outline.g, Outline.b, 0);
            float pen = Edge * Dots + bold * scale / 2, foot = Edge * Dots + below * scale;
            int sheetWide = font ? font.atlasTexture.width : 0, sheetHigh = font ? font.atlasTexture.height : 0;
            float Sample(float x, float y)
            {
                int a = Mathf.Clamp((int)x, 0, sheetWide - 2), b = Mathf.Clamp((int)y, 0, sheetHigh - 2);
                float u = Mathf.Clamp01(x - a), v = Mathf.Clamp01(y - b);
                return Mathf.Lerp(Mathf.Lerp(sheet[b * sheetWide + a], sheet[b * sheetWide + a + 1], u), Mathf.Lerp(sheet[(b + 1) * sheetWide + a], sheet[(b + 1) * sheetWide + a + 1], u), v) / 255;
            }
            foreach (var glyph in glyphs)
            {
                var box = glyph.glyphRect;
                float left = pen + glyph.metrics.horizontalBearingX * scale, low = foot + (glyph.metrics.horizontalBearingY - glyph.metrics.height) * scale;
                float grain = box.height > 0 ? glyph.metrics.height / box.height * scale : 0;
                pen += (glyph.metrics.horizontalAdvance + bold) * scale;
                if (grain <= 0) continue;
                int more = Mathf.CeilToInt(5 * grain);
                for (int y = Mathf.Max(0, (int)low - more); y < Mathf.Min(high, low + box.height * grain + more); y++)
                    for (int x = Mathf.Max(0, (int)left - more); x < Mathf.Min(across, left + box.width * grain + more); x++)
                    {
                        // The sheet holds distances to the edge of a letter. Cutting outside the edge makes it bold.
                        float deep = Sample(box.x + (x + .5f - left) / grain - .5f, box.y + (y + .5f - low) / grain - .5f);
                        float ink = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.29f, .37f, deep)), rim = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.06f, .14f, deep));
                        ref var pixel = ref pixels[y * across + x];
                        // An outline does not cover the letter beside it.
                        var color = Color32.Lerp(Outline, shade, ink);
                        if (color.r + color.g < pixel.r + pixel.g) color = pixel;
                        color.a = (byte)Mathf.Max(pixel.a, 255 * Mathf.Max(ink, rim));
                        pixel = color;
                    }
            }
            var result = new Texture2D(across, high, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, anisoLevel = 8 };
            result.SetPixels32(pixels);
            result.Apply(true, true);
            return result;
        }

        public void Dispose()
        {
            if (band) Object.Destroy(band);
            Object.Destroy(mesh);
            Object.Destroy(material);

        }
    }
}
