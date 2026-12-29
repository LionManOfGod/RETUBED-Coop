using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using UnityEngine;
using UnityEngine.Rendering;
using Math = System.Math;

namespace RetubedCoop
{
    // The Facility landing, stretched out over the train tracks so that every
    // player has room for a stash and a vendo. The concrete block behind the
    // lever slides to the far wall with the lever, screen and grinder on it, and
    // a walkway fills the gap. Everything is made in memory from the Hub that is
    // loaded; no game file is copied or changed.
    internal sealed class HubLanding
    {
        // How far the block slides. Its back ends inside the far wall.
        internal const float Shift = 21.5f;
        private const float Edge = 3f, Top = 3f, Start = 18.5f, Bank = 28.05f, End = 39.7f, LadderAt = 36.9f;
        internal const int Stations = 12;

        private const int Stride = 40, NormalAt = 12, TangentAt = 20, UvAt = 28, LightAt = 32;
        private readonly List<Mesh> meshes = new List<Mesh>();
        private readonly Transform root = new GameObject("RETUBED Multiplayer landing").transform;

        internal readonly HubManager Hub;
        internal Climbable Rungs { get; private set; }
        internal Transform Vendo { get; private set; }
        internal Transform Stash { get; private set; }

        // As the game has it: the vendo on the left, its stash across on the right. The first place is the game's own.
        // The others follow towards the lever; the last two stand next to the stairs.
        // A machine is 2 m wide and its chips go in at the right, so up to six players have every second place, with room
        // beside it. Only the seventh comes in between.
        private static readonly int[] places = { 0, 2, 4, 6, 8, 11, 1, 3, 5, 7, 9, 10 };
        internal static void Place(int station, bool stash, out Vector3 position, out Quaternion rotation)
        {
            station = places[station];
            float z = station < 10 ? 15.75f + station * 2.1f : 13.55f - (station - 10) * 2.1f;
            position = new Vector3(stash ? 2.73f : -2.6f, Top, z);
            rotation = Quaternion.Euler(0, stash ? 270 : 90, 0);
        }

        internal HubLanding(HubManager hub)
        {
            Hub = hub;
            var walls = Geo("Hub_Main_Geo");
            var tracks = Geo("Hub_Subway_Geo");
            var console = GameObject.Find("Scene/HubMainMenuConsole (1)");
            var grinder = GameObject.Find("Scene/Extruders&Grinders/ExtruderGrinder_Facility");
            var panel = GameObject.Find("Scene/Extruders&Grinders/[FacilityPanelContainer]");
            Vendo = GameObject.Find("Scene/VendoMK1")?.transform;
            Stash = GameObject.Find("Scene/InVentO")?.transform;
            if (!walls || !tracks || !console || !grinder || !panel || !Vendo || !Stash)
                throw new InvalidOperationException("This Hub looks different, so its landing stays as it is.");

            // Read everything before anything changes, so a Hub that does not fit stays whole.
            var wall = new Piece(walls);
            var track = new Piece(tracks);
            int moved = wall.Move(p => p.All(q => Math.Abs(q.x) < 3.6f && q.z > 17.9f && q.z < 28.3f && q.y > -8 && q.y < 9) && p.Max(q => q.y) > 3.05f,
                q => new Vector3(q.x, q.y, q.z + Shift));
            int lowered = track.Move(p => p.All(q => Math.Abs(q.x) < 3.1f && Math.Abs(q.z - 28.08f) < .06f), q => new Vector3(q.x, Math.Min(q.y, Top - .6f), q.z));
            if (moved < 60 || lowered != 2) throw new InvalidOperationException($"This Hub's walls look different ({moved}, {lowered}), so its landing stays as it is.");
            var stairs = grinder.GetComponentsInChildren<MeshRenderer>().Where(r => r.isPartOfStaticBatch).Select(r => new Piece(r)).ToList();
            foreach (var stair in stairs) stair.Move(p => true, q => new Vector3(q.x, q.y, q.z + Shift));

            var concrete = wall.Materials.First(m => m.name.StartsWith("Brut_ConcSmooth_01_D"));
            var tiles = wall.Materials.First(m => m.name.StartsWith("Brut_ConcFloorTiles01_4k"));
            var floor = wall.Find(tiles, p => p.All(q => Math.Abs(q.y - Top) < .01f) && Math.Abs(Cross(p).y) > 1);
            var side = wall.Find(null, p => p.All(q => Math.Abs(q.x + 3) < .01f && q.y < 3.02f && q.z < 18.6f) && Cross(p).magnitude > 1);

            // The old floor has the shadows of the machines painted on; new tiles lie over it.
            wall.Move(p => p.All(q => Math.Abs(q.y - Top) < .01f && Math.Abs(q.x) < 3.01f && q.z > 7.9f && q.z < 18.6f), q => new Vector3(q.x, q.y - .03f, q.z));

            foreach (var piece in stairs.Prepend(track).Prepend(wall)) meshes.Add(piece.Show(root));
            foreach (var box in walls.transform.parent.GetComponentsInChildren<Collider>())
            {
                var bounds = box.bounds;
                if (Math.Abs(bounds.center.x) + bounds.extents.x < 3.7f && bounds.center.z > 18.1f && bounds.center.z < 28.3f && bounds.max.y > 3.1f)
                    box.transform.position += Vector3.forward * Shift;
            }

            // The bank under the old block, the bridge, the tower under the block and the low walls.
            var solid = walls.transform.parent.GetComponentsInChildren<BoxCollider>().First(c => c.name == "Main_Collider_Wall_Concrete.019");
            Box(walls, solid, tiles, concrete, floor, side, new Vector3(-Edge, -7, Start), new Vector3(Edge, Top, Bank));
            Box(walls, solid, tiles, concrete, floor, side, new Vector3(-Edge, Top - .6f, Bank), new Vector3(Edge, Top, End));
            Box(walls, solid, tiles, concrete, floor, side, new Vector3(-Edge, -6, End), new Vector3(Edge, Top, 47));
            Box(walls, solid, concrete, concrete, floor, side, new Vector3(-Edge - .5f, -6, End + .5f), new Vector3(Edge + .5f, 1, 47));
            Box(walls, null, tiles, concrete, floor, side, new Vector3(-Edge, Top - .02f, 14), new Vector3(Edge, Top, Start));
            Box(walls, null, tiles, concrete, floor, side, new Vector3(-Edge, Top - .02f, 8), new Vector3(-1, Top, 14));
            Box(walls, null, tiles, concrete, floor, side, new Vector3(1, Top - .02f, 8), new Vector3(Edge, Top, 14));
            void Low(float x, float from, float to) => Box(walls, solid, concrete, concrete, floor, side, new Vector3(x, Top, from), new Vector3(x + .12f, Top + 1, to));
            Low(-Edge, 14.4f, End + .1f);
            Low(Edge - .12f, 14.4f, LadderAt - .4f);
            Low(Edge - .12f, LadderAt + .4f, End + .1f);
            AddLadder(walls, wall.Materials.First(m => m.name.StartsWith("Metal_Trimsheet")), floor, side);

            foreach (var thing in new[] { console.transform, grinder.transform, panel.transform }) thing.position += Vector3.forward * Shift;
            var lamp = GameObject.Find("Scene/Decoration/PCGLightGreen");
            var maps = GameObject.Find("Scene/Decoration/HubFacilityMaps");
            // The map keeps clear of the far wall, right in front of its lamp.
            if (lamp) lamp.transform.position += Vector3.forward * (Shift - 2.4f);
            if (maps)
            {
                var centre = new Vector3(-.4f, 8.4f, 23.3f);
                maps.transform.position = new Vector3(centre.x, centre.y, 40.2f) + (maps.transform.position - centre) * .75f;
                maps.transform.localScale *= .75f;
            }
            Sit(0);
        }

        // The game's own vendo and stash stand at this player's place.
        internal void Sit(int station)
        {
            Place(station, false, out var at, out var turn);
            Vendo.SetPositionAndRotation(at, turn);
            Place(station, true, out at, out turn);
            Stash.SetPositionAndRotation(at, turn);
        }

        // The Hub knows what hides what from when it was made, with the block in its old place. Seen from the new
        // walkway, and along it, that makes things vanish that are in plain view. So in this Hub nothing is hidden that way.
        private readonly List<Camera> seeing = new List<Camera>();
        private float nextEyes;
        internal void OpenEyes()
        {
            if (Time.unscaledTime < nextEyes) return;
            nextEyes = Time.unscaledTime + .25f;
            foreach (var camera in Camera.allCameras)
                if (camera.useOcclusionCulling) { camera.useOcclusionCulling = false; seeing.Add(camera); }
        }

        // For trials: how many of these views lose something with the Hub's own hiding, and what drawing it all costs.
        internal static System.Collections.IEnumerator TrialEyes()
        {
            var camera = new GameObject("Trial eyes").AddComponent<Camera>();
            camera.enabled = false;
            camera.fieldOfView = 95;
            camera.nearClipPlane = .05f;
            if (Camera.main) camera.cullingMask = Camera.main.cullingMask;
            var texture = RenderTexture.GetTemporary(160, 160, 24);
            camera.targetTexture = texture;
            var frame = new Texture2D(160, 160, TextureFormat.RGB24, false);
            var watch = new System.Diagnostics.Stopwatch();
            var took = new double[2];
            int views = 0, bad = 0;
            var worst = new List<string>();
            foreach (float z in new[] { 2f, 10f, 16f, 22f, 28f, 36f })
                for (int turn = 0; turn < 360; turn += 45)
                {
                    camera.transform.SetPositionAndRotation(new Vector3(0, Top + 1.6f, z), Quaternion.Euler(0, turn, 0));
                    var shots = new Color32[2][];
                    for (int open = 0; open < 2; open++)
                    {
                        camera.useOcclusionCulling = open == 0;
                        camera.Render();
                        watch.Restart();
                        camera.Render();
                        took[open] += watch.Elapsed.TotalMilliseconds;
                        var before = RenderTexture.active;
                        RenderTexture.active = texture;
                        frame.ReadPixels(new Rect(0, 0, 160, 160), 0, 0);
                        RenderTexture.active = before;
                        shots[open] = frame.GetPixels32();
                    }
                    int other = 0;
                    for (int i = 0; i < shots[0].Length; i++)
                        if (Math.Abs(shots[0][i].r - shots[1][i].r) + Math.Abs(shots[0][i].g - shots[1][i].g) + Math.Abs(shots[0][i].b - shots[1][i].b) > 45) other++;
                    views++;
                    if (other > 250) { bad++; worst.Add($"z={z}/{turn}:{other * 100 / shots[0].Length}%"); }
                    yield return null;
                }
            RenderTexture.ReleaseTemporary(texture);
            UnityEngine.Object.Destroy(camera.gameObject);
            UnityEngine.Object.Destroy(frame);
            var left = Camera.allCameras.Where(c => c.useOcclusionCulling).Select(c => c.name).ToArray();
            Debug.Log($"[Landing] {bad} of {views} views lose something with the Hub's own hiding: {string.Join(" ", worst)}. Drawing takes {took[0] / views:F2} ms with it, {took[1] / views:F2} ms without. Rooms={Footlong.PROcclusion.PROcclusion.Exists}");
            Debug.Log($"[OwnTrial] {(left.Length == 0 ? "PASS" : "FAIL")} no eye hides things in the longer Hub: {string.Join(", ", left)}");
        }

        internal void Dispose()
        {
            foreach (var camera in seeing) if (camera) camera.useOcclusionCulling = true;
            if (root) UnityEngine.Object.Destroy(root.gameObject);
            foreach (var mesh in meshes) if (mesh) UnityEngine.Object.Destroy(mesh);
        }

        private static MeshRenderer Geo(string name) => GameObject.Find("Scene/Hub_Architecture/" + name.Replace("_Geo", "") + "/" + name)?.GetComponent<MeshRenderer>();

        private static Vector3 Cross(Vector3[] p) => Vector3.Cross(p[1] - p[0], p[2] - p[0]);

        // One triangle to copy texture size and light from.
        private sealed class Sample
        {
            internal Vector3[] At;
            internal Vector2[] Uv, Light;

            internal Vector2 On(Vector2[] values, Vector3 point)
            {
                Vector3 a = At[1] - At[0], b = At[2] - At[0], c = point - At[0];
                float aa = Vector3.Dot(a, a), ab = Vector3.Dot(a, b), bb = Vector3.Dot(b, b), ca = Vector3.Dot(c, a), cb = Vector3.Dot(c, b), d = aa * bb - ab * ab;
                float v = (bb * ca - ab * cb) / d, w = (aa * cb - ab * ca) / d;
                return values[0] + (values[1] - values[0]) * v + (values[2] - values[0]) * w;
            }

            // Texture repeats per metre.
            internal float Density => Mathf.Sqrt(Math.Abs((Uv[1].x - Uv[0].x) * (Uv[2].y - Uv[0].y) - (Uv[2].x - Uv[0].x) * (Uv[1].y - Uv[0].y)) / Cross(At).magnitude);
        }

        private void Box(MeshRenderer like, BoxCollider solid, Material top, Material sides, Sample floor, Sample wall, Vector3 low, Vector3 high) =>
            Boxes(like, solid, top, sides, floor, wall, (low, high));

        private void Boxes(MeshRenderer like, BoxCollider solid, Material top, Material sides, Sample floor, Sample wall, params (Vector3 Low, Vector3 High)[] boxes)
        {
            var points = new List<Vector3>(); var normals = new List<Vector3>(); var tangents = new List<Vector4>();
            var uv = new List<Vector2>(); var light = new List<Vector2>(); var flat = new List<int>(); var rest = new List<int>();
            foreach (var (low, high) in boxes)
            for (int axis = 0; axis < 3; axis++)
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vector3 normal = Vector3.zero, size = high - low; normal[axis] = sign;
                    Vector3 up = axis == 1 ? Vector3.forward : Vector3.up, across = Vector3.Cross(up, normal);
                    bool isTop = axis == 1 && sign > 0;
                    float density = isTop && top != sides ? floor.Density : .25f;
                    Vector3 corner = Vector3.zero;
                    for (int k = 0; k < 3; k++) corner[k] = k == axis ? (sign > 0 ? high[k] : low[k]) : 0;
                    float Low(Vector3 d) { float s = 0; for (int k = 0; k < 3; k++) s += d[k] > 0 ? low[k] : d[k] < 0 ? -high[k] : 0; return s; }
                    float a0 = Low(across), a1 = a0 + Math.Abs(Vector3.Dot(across, size)), u0 = Low(up), u1 = u0 + Vector3.Dot(up, size);
                    int first = points.Count;
                    foreach (var (a, u) in new[] { (a0, u0), (a0, u1), (a1, u1), (a1, u0) })
                    {
                        var point = corner + across * a + up * u;
                        points.Add(point); normals.Add(normal);
                        tangents.Add(new Vector4(across.x, across.y, across.z, -1));
                        uv.Add(new Vector2(a, u) * density);
                        light.Add(isTop || top == sides && low.y > 0 ? floor.On(floor.Light, new Vector3(2 + .1f * point.x, Top, 11))
                            : wall.On(wall.Light, new Vector3(-3, 1.6f + .8f * Mathf.InverseLerp(low.y, high.y, point.y), 13)));
                    }
                    (isTop ? flat : rest).AddRange(new[] { first, first + 2, first + 1, first, first + 3, first + 2 });
                }
            var mesh = new Mesh { name = "Landing" };
            mesh.SetVertices(points); mesh.SetNormals(normals); mesh.SetTangents(tangents); mesh.SetUVs(0, uv); mesh.SetUVs(1, light);
            mesh.subMeshCount = 2; mesh.SetTriangles(flat, 0); mesh.SetTriangles(rest, 1);
            meshes.Add(mesh);
            var part = new GameObject("Landing");
            part.transform.SetParent(root, false);
            part.layer = like.gameObject.layer;
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var show = part.AddComponent<MeshRenderer>();
            show.sharedMaterials = new[] { top, sides };
            Lit(show, like);
            if (!solid) return;
            // A copy of the old floor's collider sounds, stops bullets and carries feet as the game's own does.
            foreach (var (low, high) in boxes)
            {
                var hard = UnityEngine.Object.Instantiate(solid, root);
                hard.name = "Landing floor";
                hard.transform.SetPositionAndRotation((low + high) / 2, Quaternion.identity);
                var scale = hard.transform.lossyScale;
                Vector3 size = high - low;
                hard.center = Vector3.zero;
                hard.size = new Vector3(size.x / scale.x, size.y / scale.y, size.z / scale.z);
            }
        }

        // From the station platform up to the walkway, climbed by hand like the game's own ladders.
        private void AddLadder(MeshRenderer like, Material metal, Sample floor, Sample wall)
        {
            const float x = Edge + .16f, z = LadderAt, half = .29f, bottom = -4;
            var parts = new List<(Vector3, Vector3)>();
            foreach (float side in new[] { -half, half })
                parts.Add((new Vector3(x - .035f, bottom, z + side - .025f), new Vector3(x + .035f, Top + 1.1f, z + side + .025f)));
            for (float y = bottom + .3f; y < Top + .05f; y += .3f)
                parts.Add((new Vector3(x - .02f, y - .02f, z - half), new Vector3(x + .02f, y + .02f, z + half)));
            // Held to the walkway's side.
            foreach (float side in new[] { -half, half })
                parts.Add((new Vector3(Edge - .02f, Top - .34f, z + side - .02f), new Vector3(x, Top - .3f, z + side + .02f)));
            Boxes(like, null, metal, metal, floor, wall, parts.ToArray());
            var ladder = new GameObject("Landing ladder");
            ladder.SetActive(false);
            ladder.transform.SetParent(root, false);
            ladder.transform.position = new Vector3(x, 0, z);
            var body = ladder.AddComponent<Rigidbody>();
            body.isKinematic = true;
            foreach (var (low, high) in parts)
            {
                var hold = ladder.AddComponent<BoxCollider>();
                hold.center = (low + high) / 2 - ladder.transform.position;
                hold.size = high - low;
            }
            ladder.AddComponent<Interactable>();
            ladder.AddComponent<Climbable>();
            var steps = new[] { new Vector3(Edge - .5f, Top + .02f, z), new Vector3(x + .6f, bottom + .02f, z) }.Select(at =>
            {
                var step = new GameObject("Step off").transform;
                step.SetParent(ladder.transform, false);
                step.position = at;
                return step;
            }).ToArray();
            HarmonyLib.AccessTools.Field(typeof(Ladder), "dismountPoints").SetValue(ladder.AddComponent<Ladder>(), steps);
            ladder.SetActive(true);
            Rungs = ladder.GetComponent<Climbable>();
        }

        private static void Lit(MeshRenderer show, MeshRenderer like)
        {
            show.lightmapIndex = like.lightmapIndex;
            // Static batching already put the light map place into the vertices.
            show.lightmapScaleOffset = new Vector4(1, 1, 0, 0);
            show.renderingLayerMask = like.renderingLayerMask;
            show.reflectionProbeUsage = like.reflectionProbeUsage;
            show.lightProbeUsage = like.lightProbeUsage;
            show.shadowCastingMode = like.shadowCastingMode;
            show.receiveShadows = like.receiveShadows;
            // The Hub was made without a view through the old block.
            show.allowOcclusionWhenDynamic = false;
        }

        // A baked part of the Hub, read back from the graphics card.
        private sealed class Piece
        {
            private readonly MeshRenderer source;
            private byte[] data;
            private readonly List<int>[] corners;
            private readonly VertexAttributeDescriptor[] layout;
            internal readonly Material[] Materials;

            internal Piece(MeshRenderer renderer)
            {
                source = renderer;
                Materials = renderer.sharedMaterials;
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                layout = mesh.GetVertexAttributes();
                if (mesh.GetVertexBufferStride(0) != Stride || mesh.GetVertexAttributeOffset(VertexAttribute.Normal) != NormalAt || mesh.GetVertexAttributeOffset(VertexAttribute.Tangent) != TangentAt
                    || mesh.GetVertexAttributeOffset(VertexAttribute.TexCoord0) != UvAt || mesh.GetVertexAttributeOffset(VertexAttribute.TexCoord1) != LightAt || mesh.indexFormat != IndexFormat.UInt16)
                    throw new InvalidOperationException("The Hub's walls are stored another way, so its landing stays as it is.");
                byte[] indices, vertices;
                using (var buffer = mesh.GetIndexBuffer()) { indices = new byte[buffer.count * buffer.stride]; buffer.GetData(indices); }
                using (var buffer = mesh.GetVertexBuffer(0)) { vertices = new byte[buffer.count * buffer.stride]; buffer.GetData(vertices); }
                var used = new Dictionary<int, int>();
                var kept = new List<int>();
                corners = new List<int>[Materials.Length];
                for (int m = 0; m < corners.Length; m++)
                {
                    corners[m] = new List<int>();
                    var part = mesh.GetSubMesh(renderer.subMeshStartIndex + m);
                    for (int i = 0; i < part.indexCount; i++)
                    {
                        int old = BitConverter.ToUInt16(indices, (part.indexStart + i) * 2) + part.baseVertex;
                        if (!used.TryGetValue(old, out int now)) { used[old] = now = kept.Count; kept.Add(old); }
                        corners[m].Add(now);
                    }
                }
                data = new byte[kept.Count * Stride];
                for (int i = 0; i < kept.Count; i++) Buffer.BlockCopy(vertices, kept[i] * Stride, data, i * Stride, Stride);
            }

            private float Read(int vertex, int offset) => BitConverter.ToSingle(data, vertex * Stride + offset);
            private Vector3 At(int vertex) => new Vector3(Read(vertex, 0), Read(vertex, 4), Read(vertex, 8));
            private float Half(int vertex, int offset) => Mathf.HalfToFloat(BitConverter.ToUInt16(data, vertex * Stride + offset));

            internal int Move(Func<Vector3[], bool> which, Func<Vector3, Vector3> where)
            {
                int count = 0;
                // Corners shared with what stays get their own copy.
                var own = new Dictionary<int, int>();
                var grown = new List<byte>(data);
                foreach (var list in corners)
                    for (int i = 0; i < list.Count; i += 3)
                    {
                        if (!which(new[] { At(list[i]), At(list[i + 1]), At(list[i + 2]) })) continue;
                        count++;
                        for (int k = 0; k < 3; k++)
                        {
                            int old = list[i + k];
                            if (!own.TryGetValue(old, out int now))
                            {
                                own[old] = now = grown.Count / Stride;
                                var to = where(At(old));
                                for (int c = 0; c < 3; c++) grown.AddRange(BitConverter.GetBytes(to[c]));
                                for (int c = 12; c < Stride; c++) grown.Add(data[old * Stride + c]);
                            }
                            list[i + k] = now;
                        }
                    }
                data = grown.ToArray();
                return count;
            }

            internal Sample Find(Material material, Func<Vector3[], bool> which)
            {
                Sample best = null; float size = 0;
                for (int m = 0; m < corners.Length; m++)
                {
                    if (material && Materials[m] != material) continue;
                    var list = corners[m];
                    for (int i = 0; i < list.Count; i += 3)
                    {
                        var p = new[] { At(list[i]), At(list[i + 1]), At(list[i + 2]) };
                        float area = Cross(p).magnitude;
                        if (area <= size || !which(p)) continue;
                        size = area;
                        best = new Sample { At = p, Uv = new Vector2[3], Light = new Vector2[3] };
                        for (int k = 0; k < 3; k++)
                        {
                            best.Uv[k] = new Vector2(Half(list[i + k], UvAt), Half(list[i + k], UvAt + 2));
                            best.Light[k] = new Vector2(Read(list[i + k], LightAt), Read(list[i + k], LightAt + 4));
                        }
                    }
                }
                return best ?? throw new InvalidOperationException("The landing's own floor or wall was not found, so it stays as it is.");
            }

            internal Mesh Show(Transform root)
            {
                var mesh = new Mesh { name = source.name + " (moved)", indexFormat = IndexFormat.UInt32 };
                mesh.SetVertexBufferParams(data.Length / Stride, layout);
                mesh.SetVertexBufferData(data, 0, 0, data.Length);
                mesh.subMeshCount = corners.Length;
                for (int m = 0; m < corners.Length; m++) mesh.SetTriangles(corners[m], m);
                mesh.RecalculateBounds();
                var part = new GameObject(mesh.name);
                part.transform.SetParent(root, false);
                part.layer = source.gameObject.layer;
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                var show = part.AddComponent<MeshRenderer>();
                show.sharedMaterials = Materials;
                Lit(show, source);
                source.enabled = false;
                return mesh;
            }
        }
    }
}
