using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The guide's shirt, as an outfit of its own that players can wear and store. It is made
    // from copies of the game's default outfit and T-shirt when the game has loaded its items,
    // so the game's own items stay as they are. A save without this mod skips it.
    internal static partial class GuideShirt
    {
        internal const string Reference = "extref://lionmanofgod.coop/Item/Outfit_Guide";
        private const string FoldedKey = "lionmanofgod.coop.guide.folded", WornKey = "lionmanofgod.coop.guide.worn";
        private const float Girth = .165f;
        private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        private static readonly List<IDisposable> kept = new List<IDisposable>();
        private static Transform shelf;
        internal static ItemDef Item { get; private set; }
        internal static GameObject Worn { get; private set; }
        internal static MeshRenderer Folded { get; private set; }
        internal static ItemDef Default { get; private set; }
        internal static Mesh ShirtMesh { get; private set; }
        internal static Mesh LegsMesh { get; private set; }
        internal static Material LegsMaterial { get; private set; }
        private static Material cloth;
        internal static readonly Color Cloth = new Color(.028f, .028f, .031f, .9f);

        internal static void Open()
        {
            ContentLoadManager.InitializationComplete += Make;
            MirrorClothes.Guard(new Harmony("lionmanofgod.coop.clothes"));
        }

        private static void Make()
        {
            if (Item) return;
            try { Build(); }
            catch (Exception error)
            {
                // Co-op works without the shirt.
                Item = null;
                Debug.LogWarning("[Guide] No shirt: " + error);
            }
        }

        private static ItemDef Find(string name) => ContentLoadManager.GetAssetsOfType<ItemDef>().First(i => i.RefId.RefId == "extref://footlong.base/Item/" + name);

        private static T Load<T>(InternalReference<T> reference) where T : Object
        {
            var handle = reference.GetHandle("co-op guide");
            kept.Add(handle);
            return handle.Object;
        }

        private static void Build()
        {
            var model = Find("Outfit_Handy");
            var wear = model.GetProperty<ItemWearableDef>();
            shelf = new GameObject("Co-op guide outfit").transform;
            shelf.gameObject.SetActive(false);
            Object.DontDestroyOnLoad(shelf.gameObject);

            var item = NewItem(model, "Outfit_Guide", Reference);

            var shirtModel = Load(Find("SosigClothing_Undershirt_White").Prefab).GetComponentInChildren<SosigSkinner>(true);
            var trousersModel = Load(wear.sosigWornPrefab).GetComponentsInChildren<SosigSkinner>(true).First(k => k.name == "Pants");
            var front = Art("shirt-front.png");
            var back = Art("shirt-back.png");
            ShirtMesh = shirtModel.Mesh.GetMesh(false, false, false);
            LegsMesh = trousersModel.Mesh.GetMesh(false, false, false);
            Default = model;
            cloth = new Material(shirtModel.GetComponent<MeshRenderer>().sharedMaterial) { name = "Guide shirt" };
            cloth.SetTexture("_BaseMap", Print(ShirtMesh, 2048, Matrix4x4.identity,
                (front, (at, normal) => normal.z <= 0 ? (Vector2?)null : On(front, -Mathf.Atan2(at.x, at.z) * Girth - .07f, at.y - 1.17f, .125f)),
                (back, (at, normal) => normal.z >= 0 ? (Vector2?)null : On(back, Mathf.Atan2(at.x, -at.z) * Girth, at.y - 1.09f, .2f))));
            cloth.SetColor("_BaseColor", Color.white);
            var legs = new Material(trousersModel.GetComponent<MeshRenderer>().sharedMaterial) { name = "Guide jeans" };
            legs.SetTexture("_BaseMap", Denim(legs.GetTexture("_BaseMap"), legs.GetColor("_BaseColor")));
            legs.SetColor("_BaseColor", Color.white);

            Worn = Object.Instantiate(Load(wear.sosigWornPrefab), shelf);
            Worn.name = "Outfit_Guide_Worn";
            foreach (var skin in Worn.GetComponentsInChildren<SosigSkinner>(true))
            {
                bool shirt = skin.name == "Shirt";
                AccessTools.Field(typeof(SosigSkinner), "mesh").SetValue(skin, (shirt ? shirtModel : trousersModel).Mesh);
                skin.GetComponent<MeshRenderer>().sharedMaterial = shirt ? cloth : legs;
            }

            LegsMaterial = legs;

            var folded = Object.Instantiate(Load(model.Prefab), shelf);
            folded.name = "Outfit_Guide_Folded";
            var pile = folded.GetComponentInChildren<MeshRenderer>(true);
            var fold = new Material(pile.sharedMaterial) { name = "Guide shirt, folded" };
            fold.SetTexture("_BaseMap", Print(pile.GetComponent<MeshFilter>().sharedMesh, 1024, folded.transform.worldToLocalMatrix * pile.transform.localToWorldMatrix,
                (front, (at, normal) => normal.z < .5f ? (Vector2?)null : On(front, -at.x, at.y - .04f, .22f)),
                (back, (at, normal) => normal.z > -.5f ? (Vector2?)null : On(back, at.x, at.y, .19f))));
            fold.SetColor("_BaseColor", Color.white);
            pile.sharedMaterial = fold;
            Folded = pile;

            Enlist(item, Reference, Worn, WornKey, folded, FoldedKey);
            BuildOwn(model);
            Item = item;
            Debug.Log("[Guide] Made the shirt.");
        }

        private static ItemDef NewItem(ItemDef model, string name, string id)
        {
            var item = ScriptableObject.CreateInstance<ItemDef>();
            Copy(model, item, typeof(ItemDef), "_propertiesList", "_propertiesByType");
            item.name = name;
            item.RefId = new ExternalReference();
            object reference = item.RefId;
            AccessTools.Field(typeof(ExternalReference), "_refId").SetValue(reference, id);
            AccessTools.Field(typeof(ExternalReference), "_cachedAsset").SetValue(reference, item);
            item.RefId = (ExternalReference)reference;
            // Without a price or a blueprint, because these are given away.
            foreach (var type in new[] { typeof(ItemWearableDef), typeof(ItemStorableDef), typeof(ItemSosigWearableDef) })
                Copy(model.GetProperty(type), item.AddProperty(type), type);
            return item;
        }

        // The game finds the item and its two models from now on.
        private static void Enlist(ItemDef item, string id, GameObject worn, string wornKey, GameObject folded, string foldedKey)
        {
            Refer(worn.GetComponent<SosigWearable>(), "itemDef", item, id);
            if (worn.TryGetComponent<SerializableObjectRoot>(out var root)) Refer(root, "_itemDef", item, id);
            Refer(folded.GetComponent<SerializableObjectRoot>(), "_itemDef", item, id);
            AccessTools.Field(typeof(ItemDef), "_prefab").SetValue(item, Register(foldedKey, folded));
            item.GetProperty<ItemWearableDef>().sosigWornPrefab = Register(wornKey, worn);
            var byName = (IDictionary)AccessTools.Field(typeof(ContentLoadManager), "ReferencableAssetsByExtRef").GetValue(null);
            var byType = (Dictionary<Type, List<ReferencableAsset>>)AccessTools.Field(typeof(ContentLoadManager), "ReferencableAssetsByType").GetValue(null);
            byName[id] = item;
            byType[typeof(ItemDef)].Add(item);
        }

        private static void Copy(object from, object to, Type type, params string[] except)
        {
            for (; type != null && type != typeof(ScriptableObject); type = type.BaseType)
                foreach (var field in type.GetFields(All))
                    if (!field.IsStatic && !field.Name.Contains("k__BackingField") && !except.Contains(field.Name)) field.SetValue(to, field.GetValue(from));
        }

        private static void Refer(object owner, string field, ItemDef item, string id)
        {
            var info = AccessTools.Field(owner.GetType(), field);
            object value = Activator.CreateInstance(info.FieldType);
            AccessTools.Field(info.FieldType, "_refId").SetValue(value, id);
            var cached = AccessTools.Field(info.FieldType, "_cachedAsset");
            if (cached != null) cached.SetValue(value, item);
            info.SetValue(owner, value);
        }

        // The game finds the copy where it finds its own prefabs, and never unloads it.
        private static InternalReference<GameObject> Register(string key, GameObject thing)
        {
            var table = (IDictionary)AccessTools.Field(typeof(ContentLoadManager), "AssetsByGuid").GetValue(null);
            var type = AccessTools.Inner(typeof(ContentLoadManager), "AssetLoadData");
            object data = Activator.CreateInstance(type, true);
            AccessTools.Field(type, "AssetName").SetValue(data, key);
            AccessTools.Field(type, "RefCount").SetValue(data, 1);
            AccessTools.Field(type, "LoadedObject").SetValue(data, thing);
            table[key] = data;
            var reference = (InternalReference<GameObject>)FormatterServices.GetUninitializedObject(typeof(InternalReference<GameObject>));
            AccessTools.Field(typeof(InternalReference), "_assetGuid").SetValue(reference, key);
            AccessTools.Field(typeof(InternalReference), "_subAssetName").SetValue(reference, "");
            AccessTools.Field(typeof(InternalReference), "_subAssetType").SetValue(reference, "");
            return reference;
        }

        internal static byte[] Resource(string name)
        {
            using var stream = typeof(GuideShirt).Assembly.GetManifestResourceStream("guide/" + name);
            if (stream == null) return null;
            var data = new MemoryStream();
            stream.CopyTo(data);
            return data.ToArray();
        }

        internal static Texture2D Art(string name)
        {
            var art = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, anisoLevel = 8 };
            if (!art.LoadImage(Resource(name))) throw new InvalidDataException(name);
            return art;
        }

        private static Vector2 On(Texture2D art, float x, float y, float width) =>
            new Vector2(x / width + .5f, y / (width * art.height / art.width) + .5f);

        // The default trousers' cloth in gray, with a fine diagonal weave. The belt stays as it is.
        private static Texture2D Denim(Texture tan, Color tint)
        {
            const int size = 1024;
            var small = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var before = RenderTexture.active;
            var copy = Copier();
            copy.SetColor("_Color", new Color(tint.r, tint.g, tint.b, 1));
            Graphics.SetRenderTarget(small);
            GL.PushMatrix();
            GL.LoadOrtho();
            Draw(copy, tan, new Rect(0, 0, 1, 1));
            GL.PopMatrix();
            var result = new Texture2D(size, size, TextureFormat.RGBA32, true) { anisoLevel = 8 };
            result.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(small);
            Object.Destroy(copy);
            var colors = result.GetPixels();
            float sum = 0;
            int cloths = 0;
            bool IsCloth(Color c) => c.r > .15f && c.b < c.r * .8f;
            foreach (var c in colors) if (IsCloth(c)) { sum += c.grayscale; cloths++; }
            float scale = cloths == 0 ? 1 : .345f / (sum / cloths);
            for (int i = 0; i < colors.Length; i++)
            {
                if (!IsCloth(colors[i])) continue;
                int x = i % size, y = i / size;
                float light = Mathf.Min(1, colors[i].grayscale * scale) * ((x + y) % 4 < 2 ? 1.1f : .9f) * (1 + .12f * (Mathf.PerlinNoise(x * .35f, y * .02f) - .5f));
                colors[i] = new Color(light, light * .985f, light * .95f, colors[i].a);
            }
            result.SetPixels(colors);
            result.Apply(true);
            result.Compress(true);
            result.Apply(false, true);
            return result;
        }

        // Draws a picture where it is not see-through.
        internal static Material Ink()
        {
            var ink = new Material(Canvas.GetDefaultCanvasMaterial());
            ink.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.Always);
            return ink;
        }

        // Copies a picture with its transparency.
        internal static Material Copier() => new Material(Shader.Find("Hidden/BlitCopy") ?? throw new InvalidOperationException("no copy shader"));

        internal static void Draw(Material with, Texture picture, Rect to)
        {
            with.mainTexture = picture;
            with.SetPass(0);
            GL.Begin(GL.QUADS);
            GL.Color(Color.white);
            GL.TexCoord2(0, 0); GL.Vertex3(to.xMin, to.yMin, 0);
            GL.TexCoord2(0, 1); GL.Vertex3(to.xMin, to.yMax, 0);
            GL.TexCoord2(1, 1); GL.Vertex3(to.xMax, to.yMax, 0);
            GL.TexCoord2(1, 0); GL.Vertex3(to.xMax, to.yMin, 0);
            GL.End();
        }

        // A shirt of this cloth with somebody's own pictures.
        internal static Material Tailor(Texture2D joined)
        {
            var own = new Material(cloth) { name = "Own shirt" };
            own.SetTexture("_BaseMap", Print(ShirtMesh, 1536, Matrix4x4.identity, (joined, Clothes.Front), (joined, Clothes.Back)));
            return own;
        }

        // The plain trousers with a picture on the front and one on the back.
        internal static Material Trousers(Texture2D joined, Rect front, Rect back)
        {
            var box = LegsMesh.bounds;
            Vector2 At(Vector3 p, float side, Rect into) => new Vector2(
                into.x + into.width * Mathf.Clamp(.5f + Mathf.Atan2(side * p.x, -side * p.z) / Mathf.PI, .003f, .997f),
                into.y + into.height * Mathf.Clamp((p.y - box.min.y) / box.size.y, .003f, .997f));
            var made = new Material(LegsMaterial) { name = "Own trousers" };
            made.SetTexture("_BaseMap", Print(LegsMesh, 1536, Matrix4x4.identity,
                (joined, (at, normal) => normal.z <= 0 ? (Vector2?)null : At(at, -1, front)), (joined, (at, normal) => normal.z >= 0 ? (Vector2?)null : At(at, 1, back))));
            return made;
        }

        private static Texture2D Print(Mesh mesh, int size, Matrix4x4 turn, params (Texture2D Art, Func<Vector3, Vector3, Vector2?> Place)[] prints)
        {
            var (at, normals, uv, triangles) = Read(mesh);
            for (int i = 0; i < at.Length; i++) { at[i] = turn.MultiplyPoint3x4(at[i]); normals[i] = turn.MultiplyVector(normals[i]).normalized; }
            var target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var before = RenderTexture.active;
            var ink = Ink();
            Graphics.SetRenderTarget(target);
            // The transparency of this map is how rough the cloth is.
            GL.Clear(false, true, Cloth);
            GL.PushMatrix();
            GL.LoadOrtho();
            foreach (var (art, place) in prints)
            {
                ink.mainTexture = art;
                ink.SetPass(0);
                GL.Begin(GL.TRIANGLES);
                GL.Color(Color.white);
                for (int i = 0; i + 2 < triangles.Length; i += 3)
                {
                    int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                    var facing = normals[a] + normals[b] + normals[c];
                    var p = place(at[a], facing);
                    var q = place(at[b], facing);
                    var r = place(at[c], facing);
                    if (p == null || q == null || r == null) continue;
                    GL.TexCoord(p.Value); GL.Vertex(uv[a]);
                    GL.TexCoord(q.Value); GL.Vertex(uv[b]);
                    GL.TexCoord(r.Value); GL.Vertex(uv[c]);
                }
                GL.End();
            }
            GL.PopMatrix();
            var result = new Texture2D(size, size, TextureFormat.RGBA32, true) { anisoLevel = 8 };
            result.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            result.Apply(true);
            result.Compress(true);
            result.Apply(false, true);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(target);
            Object.Destroy(ink);
            return result;
        }

        // The game keeps its meshes on the graphics card only.
        internal static (Vector3[], Vector3[], Vector2[], int[]) Read(Mesh mesh)
        {
            int count = mesh.vertexCount;
            var streams = new Dictionary<int, byte[]>();
            float[] Values(UnityEngine.Rendering.VertexAttribute attribute, int vertex, int size)
            {
                int stream = mesh.GetVertexAttributeStream(attribute), stride = mesh.GetVertexBufferStride(stream);
                if (!streams.TryGetValue(stream, out var data))
                {
                    using var buffer = mesh.GetVertexBuffer(stream);
                    streams[stream] = data = new byte[count * stride];
                    buffer.GetData(data);
                }
                int from = vertex * stride + mesh.GetVertexAttributeOffset(attribute);
                bool half = mesh.GetVertexAttributeFormat(attribute) == UnityEngine.Rendering.VertexAttributeFormat.Float16;
                var values = new float[size];
                for (int i = 0; i < size; i++)
                    values[i] = half ? Mathf.HalfToFloat(BitConverter.ToUInt16(data, from + i * 2)) : BitConverter.ToSingle(data, from + i * 4);
                return values;
            }
            var at = new Vector3[count];
            var normals = new Vector3[count];
            var uv = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                var p = Values(UnityEngine.Rendering.VertexAttribute.Position, i, 3);
                var n = Values(UnityEngine.Rendering.VertexAttribute.Normal, i, 3);
                var t = Values(UnityEngine.Rendering.VertexAttribute.TexCoord0, i, 2);
                at[i] = new Vector3(p[0], p[1], p[2]);
                normals[i] = new Vector3(n[0], n[1], n[2]);
                uv[i] = new Vector2(Mathf.Repeat(t[0], 1.00001f), Mathf.Repeat(t[1], 1.00001f));
            }
            using var indices = mesh.GetIndexBuffer();
            int[] triangles = new int[indices.count];
            if (indices.stride == 4) indices.GetData(triangles);
            else
            {
                var small = new ushort[indices.count];
                indices.GetData(small);
                for (int i = 0; i < small.Length; i++) triangles[i] = small[i];
            }
            return (at, normals, uv, triangles);
        }
    }
}
