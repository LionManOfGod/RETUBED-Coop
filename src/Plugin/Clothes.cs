using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Footlong.Content;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Clothes that players make themselves: pictures in a folder for the front and back of a
    // shirt, for a chest rig and for a backpack. They travel to the other players as one picture:
    // the shirt's halves on top, then rig and pack, each as colors and as what is see-through.
    internal static partial class Clothes
    {
        internal sealed class Look
        {
            internal Material Shirt;
            internal Texture2D Rig, Pack, Helmet, Face, Mask, Shield;
            internal Material Legs;
            internal string Id;
            internal byte[] Data;
        }

        internal const int Side = 768, Tall = 684, Patch = 384, High = Tall + Patch;
        // The whole front half of the shirt, from side to side and from neck to hem.
        private const float Low = .858f, Top = 1.322f;
        private static readonly string[] kinds = { ".png", ".jpg", ".jpeg" };
        private static readonly Dictionary<ulong, Look> others = new Dictionary<ulong, Look>();
        private static PoseSession session;
        private static string seen = "", folderSeen;
        private static float nextLook;
        private static byte[] picture;
        private static string[] folderPaths = new string[10];

        internal static string Folder { get; private set; }
        internal static Look Own { get; private set; }
        // For the clothes station: this player's pictures and what went wrong.
        internal static Texture2D Preview { get; private set; }
        internal static string Problem { get; private set; }
        internal static int OwnVersion { get; private set; }
        internal static void Open(string folder)
        {
            Folder = folder;
            OpenOutfits(Path.Combine(Path.GetDirectoryName(folder), "Outfits"));
            try
            {
                Directory.CreateDirectory(folder);
                foreach (string name in moreNames.Concat(new[] { "top-front", "top-back" }).Select(name => name + "-template.png").Append("README.txt"))
                {
                    string path = Path.Combine(folder, name);
                    byte[] data = GuideShirt.Resource(name);
                    if (data != null && (!File.Exists(path) || new FileInfo(path).Length != data.Length)) File.WriteAllBytes(path, data);
                }
                // The templates of older versions, as long as nobody drew in them.
                foreach (var (name, size) in new[] { ("front", 72599), ("back", 67876), ("rig", 71229), ("backpack", 75958) })
                {
                    string old = Path.Combine(folder, name + "-template.png");
                    if (File.Exists(old) && new FileInfo(old).Length == size) File.Delete(old);
                }
            }
            catch (Exception error) { Debug.LogWarning("[Clothes] Cannot prepare the shirt folder: " + error.Message); }
        }

        internal static void Update(PoseSession current)
        {
            if (current != session)
            {
                if (session != null) session.ShirtChanged -= Changed;
                foreach (var shirt in others.Values) Discard(shirt);
                others.Clear();
                session = current;
                if (session != null)
                {
                    session.ShirtChanged += Changed;
                    session.SetShirt(picture);
                }
            }
            if (Folder == null || !GuideShirt.Item) return;
            SeeWorn();
            if (Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 2;
            // The first two had shorter names before.
            var paths = new[] { Find("top-front") ?? Find("front"), Find("top-back") ?? Find("back"), Find("rig"), Find("backpack") }.Concat(moreNames.Select(Find)).ToArray();
            folderPaths = paths;
            string files = string.Join("|", paths.Select(Stamp));
            bool news = files != folderSeen;
            folderSeen = files;
            string now = files + "|" + Wearing + "|" + string.Join("|", mix);
            if (now == seen) return;
            try
            {
                if (news)
                {
                    mine = paths.All(p => p == null) ? null : Join(paths);
                    MineId = mine == null ? null : OutfitList.Id(mine);
                }
                byte[] made = Wearing != null ? Stored(Wearing) : mine;
                if (Mixed) made = Compose(made);
                var shirt = made == null ? null : Make(made);
                Discard(Own);
                Own = shirt;
                OwnId = shirt?.Id;
                // Somebody else with the same pictures needs no approval.
                if (OwnId != null && !Mixed && List.See(OwnId, null, true, DateTime.UtcNow.Ticks)) Keep();
                if (Preview) Object.Destroy(Preview);
                Preview = mine == null ? null : Unpack(mine);
                if (PreviewMore) Object.Destroy(PreviewMore);
                PreviewMore = mine == null ? null : UnpackMore(mine, out _);
                var worn = Wearing == null && !Mixed || made == null ? Preview : Unpack(made);
                for (int i = 0; i < Found.Length; i++) Found[i] = (i < 2 ? paths[i] : i < 5 ? paths[i + 2] : paths[7] ?? paths[8] ?? paths[9]) != null;
                Problem = null;
                GuideShirt.ShowOwn(shirt?.Shirt, worn);
                if (worn && worn != Preview) Object.Destroy(worn);
                OwnVersion++;
                picture = made;
                session?.SetShirt(made);
                Debug.Log(made == null ? "[Clothes] No clothes of your own." : $"[Clothes] Your own clothes are on, {made.Length / 1024} KB, outfit {OutfitList.Code(OwnId)}.");
            }
            // A picture that is still being saved gets another try when it changes.
            catch (Exception error) { Problem = error.Message; if (Mixed) ClearMix(null); else if (Wearing != null) Wear(null); Debug.LogWarning("[Clothes] Cannot use your shirt pictures: " + error.Message); }
            seen = now;
        }

        private static string Find(string name)
        {
            foreach (string kind in kinds)
            {
                string path = Path.Combine(Folder, name + kind);
                if (File.Exists(path)) return path;
            }
            return null;
        }
        private static string Stamp(string path) => path == null ? "" : path + new FileInfo(path).Length + "/" + File.GetLastWriteTimeUtc(path).Ticks;

        private static void Changed(ulong id, byte[] data)
        {
            if (others.TryGetValue(id, out var old)) { others.Remove(id); Discard(old); }
            if (data == null) return;
            try
            {
                See(id, others[id] = Make(data));
                Debug.Log($"[Clothes] Got another player's clothes, {data.Length / 1024} KB, outfit {OutfitList.Code(others[id].Id)}, {(IsHidden(id) ? "hidden" : "approved")}.");
            }
            catch (Exception error) { Debug.LogWarning("[Clothes] Cannot use another player's clothes: " + error.Message); }
        }

        // What to print on a rig and a backpack: this player's own pictures, or those of the guide's shirt.
        private static Texture2D guideRig, guidePack;
        internal static (Texture2D Rig, Texture2D Pack) OnGear(Look look, ItemDef outfit)
        {
            if (!PlayerView.PrintGear) return (null, null);
            if (look != null && (look.Shirt || outfit != GuideShirt.Item)) return (look.Rig, look.Pack);
            if (!outfit || outfit != GuideShirt.Item) return (null, null);
            if (!guideRig) guideRig = Patched("shirt-front.png", new Rect(.5f, .5f, .42f, .42f));
            if (!guidePack) guidePack = Patched("shirt-back.png", new Rect(.02f, .02f, .96f, .96f));
            return (look?.Rig ? look.Rig : guideRig, look?.Pack ? look.Pack : guidePack);
        }

        private static Texture2D Patched(string name, Rect into)
        {
            var art = GuideShirt.Art(name);
            var small = RenderTexture.GetTemporary(Patch, Patch, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var before = RenderTexture.active;
            var copy = GuideShirt.Copier();
            Graphics.SetRenderTarget(small);
            GL.Clear(false, true, Color.clear);
            GL.PushMatrix();
            GL.LoadOrtho();
            GuideShirt.Draw(copy, art, Fit(art, into, into.width / into.height));
            GL.PopMatrix();
            var patch = new Texture2D(Patch, Patch, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            patch.ReadPixels(new Rect(0, 0, Patch, Patch), 0, 0);
            patch.Apply(true);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(small);
            Object.Destroy(copy);
            Object.Destroy(art);
            return patch;
        }

        private static void Discard(Look look)
        {
            if (look == null) return;
            if (look.Shirt) Object.Destroy(look.Shirt.GetTexture("_BaseMap"));
            if (look.Shirt) Object.Destroy(look.Shirt);
            if (look.Rig) Object.Destroy(look.Rig);
            if (look.Pack) Object.Destroy(look.Pack);
            foreach (var art in new[] { look.Helmet, look.Face, look.Mask, look.Shield }) if (art) Object.Destroy(art);
            if (look.Legs) { Object.Destroy(look.Legs.GetTexture("_BaseMap")); Object.Destroy(look.Legs); }
        }

        private static Texture2D Load(string path)
        {
            if (new FileInfo(path).Length > 40_000_000) throw new InvalidDataException(Path.GetFileName(path) + " is too large");
            var art = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            if (art.LoadImage(File.ReadAllBytes(path))) return art;
            Object.Destroy(art);
            throw new InvalidDataException(Path.GetFileName(path) + " is not a PNG or JPG picture");
        }

        // Fits it inside without stretching.
        private static Rect Fit(Texture art, Rect into, float shape)
        {
            float ratio = art.width / (float)art.height / shape, w = into.width * Mathf.Min(1, ratio), h = into.height * Mathf.Min(1, 1 / ratio);
            return new Rect(into.x + (into.width - w) / 2, into.y + (into.height - h) / 2, w, h);
        }

        // The first byte says which things have a picture.
        private static byte[] Join(string[] paths)
        {
            var more = DrawMore(paths.Skip(4).ToArray(), out byte moreWhich);
            // Without pictures of their own, the rig gets the shirt's front and the pack its back.
            paths = new[] { paths[0], paths[1], paths[2] ?? paths[0], paths[3] ?? paths[1] };
            int wide = Side * 2;
            var dots = new Color32[wide * High];
            for (int i = 0; i < dots.Length; i++) dots[i] = i < wide * Patch ? new Color32(0, 0, 0, 255) : ClothColor;
            for (int i = 0; i < 4; i++)
            {
                if (paths[i] == null) continue;
                var art = Load(paths[i]);
                try
                {
                    if (i < 2) Stamp(dots, wide, i * Side, Patch, Side, Tall, art, null);
                    else
                    {
                        var colors = new Color32[Patch * Patch];
                        var clear = new Color32[Patch * Patch];
                        for (int p = 0; p < colors.Length; p++) colors[p] = clear[p] = new Color32(0, 0, 0, 255);
                        Stamp(colors, Patch, 0, 0, Patch, Patch, art, clear);
                        for (int y = 0; y < Patch; y++)
                        {
                            Array.Copy(colors, y * Patch, dots, y * wide + (i - 2) * 2 * Patch, Patch);
                            Array.Copy(clear, y * Patch, dots, y * wide + ((i - 2) * 2 + 1) * Patch, Patch);
                        }
                    }
                }
                finally { Object.Destroy(art); }
            }
            byte which = (byte)((paths[0] ?? paths[1]) != null ? 1 : 0);
            if (paths[2] != null) which |= 2;
            if (paths[3] != null) which |= 4;
            if (which == 0) which = OnlyMore;
            var result = new Texture2D(wide, High, TextureFormat.RGB24, false);
            try
            {
                result.SetPixels32(dots);
                for (int quality = 88; quality > 5; quality -= 12)
                {
                    byte[] data = result.EncodeToJPG(quality), second = more ? more.EncodeToJPG(quality) : null;
                    if (data.Length + (second == null ? 0 : second.Length + Trailer) >= PoseSession.MaxShirt) continue;
                    data = new[] { which }.Concat(data).ToArray();
                    return second == null ? data : Behind(data, second, moreWhich);
                }
                throw new InvalidDataException("the pictures have too much detail to send");
            }
            finally { Object.Destroy(result); if (more) Object.Destroy(more); }
        }

        // Pictures come from other computers, so only this exact size gets unpacked.
        internal static bool Fits(byte[] jpg)
        {
            if (jpg == null || jpg.Length < 20 || jpg[0] == 0 || jpg[0] > OnlyMore) return false;
            int more = MoreAt(jpg, out _);
            if (jpg[0] == OnlyMore && more < 0 || more >= 0 && !IsPicture(jpg, more, jpg.Length - Trailer, Side * 2, MoreHigh)) return false;
            return IsPicture(jpg, 1, more < 0 ? jpg.Length : more, Side * 2, High);
        }

        private static bool IsPicture(byte[] jpg, int from, int end, int wide, int high)
        {
            if (end - from < 12 || jpg[from] != 0xFF || jpg[from + 1] != 0xD8) return false;
            for (int at = from + 2; at + 9 < end;)
            {
                if (jpg[at] != 0xFF) return false;
                byte kind = jpg[at + 1];
                if (kind == 0xFF) { at++; continue; }
                if (kind >= 0xC0 && kind <= 0xCF && kind != 0xC4 && kind != 0xC8 && kind != 0xCC)
                    return (jpg[at + 5] << 8 | jpg[at + 6]) == high && (jpg[at + 7] << 8 | jpg[at + 8]) == wide;
                if (kind == 0xDA || kind == 0xD9) return false;
                int size = jpg[at + 2] << 8 | jpg[at + 3];
                if (size < 2) return false;
                at += 2 + size;
            }
            return false;
        }

        private static Texture2D Unpack(byte[] data)
        {
            if (!Fits(data)) throw new InvalidDataException("it has the wrong size");
            var art = new Texture2D(2, 2, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Clamp, anisoLevel = 8 };
            if (art.LoadImage(data.Skip(1).ToArray()) && art.width == Side * 2 && art.height == High) return art;
            Object.Destroy(art);
            throw new InvalidDataException("it is not a picture");
        }

        private static Look Make(byte[] data)
        {
            var art = Unpack(data);
            Texture2D more = null;
            try
            {
                more = UnpackMore(data, out byte which);
                string id = OutfitList.Id(data);
                // Without a shirt the list shows the trousers, or else what is for the head.
                if ((data[0] & 1) != 0 || !more) Shrink(art, id, new Rect(0, Patch / (float)High, 1, Tall / (float)High));
                else if ((which & Legs) != 0) Shrink(more, id, new Rect(0, 2 * Patch / (float)MoreHigh, 1, LegHigh / (float)MoreHigh));
                else Shrink(more, id, new Rect(0, 0, 1, 2 * Patch / (float)MoreHigh));
                var look = new Look
                {
                    Id = id,
                    Data = data,
                    Shirt = (data[0] & 1) != 0 ? GuideShirt.Tailor(art) : null,
                    Rig = (data[0] & 2) != 0 ? Cut(art, 0) : null,
                    Pack = (data[0] & 4) != 0 ? Cut(art, 1) : null
                };
                if (more) AddMore(look, more, which);
                return look;
            }
            finally { Object.Destroy(art); if (more) Object.Destroy(more); }
        }

        private static Texture2D Cut(Texture2D art, int which) => Cut(art, which * 2 * Patch, 0, Patch, Patch);
        private static Texture2D Cut(Texture2D art, int x, int y, int w, int h)
        {
            var colors = art.GetPixels(x, y, w, h);
            var clear = art.GetPixels(x + w, y, w, h);
            for (int i = 0; i < colors.Length; i++) colors[i].a = clear[i].g < .04f ? 0 : clear[i].g;
            var patch = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            patch.SetPixels(colors);
            patch.Apply(true);
            return patch;
        }

        // Where a place on the shirt is in the joined picture.
        internal static Vector2? Front(Vector3 at, Vector3 normal) => normal.z <= 0 ? (Vector2?)null : Spot(-Mathf.Atan2(at.x, at.z), at.y, 0);
        internal static Vector2? Back(Vector3 at, Vector3 normal) => normal.z >= 0 ? (Vector2?)null : Spot(Mathf.Atan2(at.x, -at.z), at.y, .5f);
        // The same for a folded shirt, which shows the middle of a side.
        internal static Vector2 Middle(float x, float y, float left) =>
            new Vector2(left + .5f * Mathf.Clamp(.5f + x / .42f, .003f, .997f), (Patch + Tall * Mathf.Clamp(.5f + y / (.42f * Tall / Side), .003f, .997f)) / High);
        internal static Rect Half(int side) => new Rect(side * .5f, Patch / (float)High, .5f, Tall / (float)High);
        private static Vector2 Spot(float angle, float y, float left) =>
            new Vector2(left + .5f * Mathf.Clamp(.5f + angle / Mathf.PI, .003f, .997f), (Patch + Tall * Mathf.Clamp((y - Low) / (Top - Low), .003f, .997f)) / High);
    }
}
