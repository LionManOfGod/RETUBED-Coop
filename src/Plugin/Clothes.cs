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
    internal static class Clothes
    {
        internal sealed class Look
        {
            internal Material Shirt;
            internal Texture2D Rig, Pack;
        }

        internal const int Side = 768, Tall = 684, Patch = 384, High = Tall + Patch;
        // The whole front half of the shirt, from side to side and from neck to hem.
        private const float Low = .858f, Top = 1.322f;
        private static readonly string[] kinds = { ".png", ".jpg", ".jpeg" };
        private static readonly Dictionary<ulong, Look> others = new Dictionary<ulong, Look>();
        // Players whom this player treats otherwise than the setting says.
        private static readonly HashSet<ulong> picked = new HashSet<ulong>();
        private static PoseSession session;
        private static string seen = "";
        private static float nextLook;
        private static byte[] picture;

        internal static string Folder { get; private set; }
        internal static Look Own { get; private set; }
        // For the clothes station: this player's pictures, which of front and back there are, and what went wrong.
        internal static Texture2D Preview { get; private set; }
        internal static readonly bool[] Found = new bool[2];
        internal static string Problem { get; private set; }
        internal static int OwnVersion { get; private set; }
        // On: everybody's own clothes show until this player hides them, one by one. Off: they are hidden until this player allows them.
        private static bool auto = true;
        internal static bool Auto { get => auto; set { if (auto != value) picked.Clear(); auto = value; } }
        // The default outfit instead of whatever they wear.
        internal static bool IsPlain(ulong id) => auto && picked.Contains(id);
        // Their game clothes, without the pictures.
        internal static bool IsHidden(ulong id) => !auto && !picked.Contains(id);
        internal static void TogglePlain(ulong id) { if (!picked.Add(id)) picked.Remove(id); }
        internal static bool Has(ulong id) => others.ContainsKey(id);
        internal static Look For(ulong id) => !IsPlain(id) && !IsHidden(id) && others.TryGetValue(id, out var shirt) ? shirt : null;

        internal static void Open(string folder)
        {
            Folder = folder;
            try
            {
                Directory.CreateDirectory(folder);
                foreach (string name in new[] { "front-template.png", "back-template.png", "rig-template.png", "backpack-template.png", "README.txt" })
                {
                    string path = Path.Combine(folder, name);
                    byte[] data = GuideShirt.Resource(name);
                    if (data != null && (!File.Exists(path) || new FileInfo(path).Length != data.Length)) File.WriteAllBytes(path, data);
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
                // Whom this player hid stays hidden: a level or the way back to the Hub can be a new session.
                session = current;
                if (session != null)
                {
                    session.ShirtChanged += Changed;
                    session.SetShirt(picture);
                }
            }
            if (Folder == null || !GuideShirt.Item || Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 2;
            var paths = new[] { "front", "back", "rig", "backpack" }.Select(Find).ToArray();
            string now = string.Join("|", paths.Select(Stamp));
            if (now == seen) return;
            try
            {
                byte[] made = paths.All(p => p == null) ? null : Join(paths);
                var shirt = made == null ? null : Make(made);
                Discard(Own);
                Own = shirt;
                if (Preview) Object.Destroy(Preview);
                Preview = made == null ? null : Unpack(made);
                for (int i = 0; i < 2; i++) Found[i] = paths[i] != null;
                Problem = null;
                GuideShirt.ShowOwn(shirt?.Shirt, Preview);
                OwnVersion++;
                picture = made;
                session?.SetShirt(made);
                Debug.Log(made == null ? "[Clothes] No clothes of your own." : $"[Clothes] Your own clothes are on, {made.Length / 1024} KB.");
            }
            // A picture that is still being saved gets another try when it changes.
            catch (Exception error) { Problem = error.Message; Debug.LogWarning("[Clothes] Cannot use your shirt pictures: " + error.Message); }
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
                others[id] = Make(data);
                Debug.Log($"[Clothes] Got another player's clothes, {data.Length / 1024} KB.");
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
            // Without pictures of their own, the rig gets the shirt's front and the pack its back.
            paths = new[] { paths[0], paths[1], paths[2] ?? paths[0], paths[3] ?? paths[1] };
            var target = RenderTexture.GetTemporary(Side * 2, High, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var small = RenderTexture.GetTemporary(Patch, Patch, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var before = RenderTexture.active;
            var ink = GuideShirt.Ink();
            var copy = GuideShirt.Copier();
            var result = new Texture2D(Side * 2, High, TextureFormat.RGB24, false);
            var part = new Texture2D(Patch, Patch, TextureFormat.RGBA32, false);
            GL.PushMatrix();
            try
            {
                GL.LoadOrtho();
                Graphics.SetRenderTarget(target);
                // Black cloth shows where a picture is see-through.
                GL.Clear(false, true, GuideShirt.Cloth);
                for (int i = 0; i < 2; i++)
                {
                    if (paths[i] == null) continue;
                    var art = Load(paths[i]);
                    GuideShirt.Draw(ink, art, Fit(art, new Rect(i * .5f, Patch / (float)High, .5f, Tall / (float)High), Side / (float)Tall));
                    Object.Destroy(art);
                }
                result.ReadPixels(new Rect(0, 0, Side * 2, High), 0, 0);
                for (int i = 2; i < 4; i++)
                {
                    var colors = new Color32[Patch * Patch];
                    var clear = new Color32[Patch * Patch];
                    if (paths[i] != null)
                    {
                        var art = Load(paths[i]);
                        Graphics.SetRenderTarget(small);
                        GL.Clear(false, true, Color.clear);
                        GuideShirt.Draw(copy, art, Fit(art, new Rect(0, 0, 1, 1), 1));
                        part.ReadPixels(new Rect(0, 0, Patch, Patch), 0, 0);
                        colors = part.GetPixels32();
                        for (int p = 0; p < colors.Length; p++) clear[p] = new Color32(colors[p].a, colors[p].a, colors[p].a, 255);
                        Object.Destroy(art);
                    }
                    result.SetPixels32((i - 2) * 2 * Patch, 0, Patch, Patch, colors);
                    result.SetPixels32(((i - 2) * 2 + 1) * Patch, 0, Patch, Patch, clear);
                }
                byte which = (byte)((paths[0] ?? paths[1]) != null ? 1 : 0);
                if (paths[2] != null) which |= 2;
                if (paths[3] != null) which |= 4;
                for (int quality = 88; quality > 5; quality -= 12)
                {
                    byte[] data = result.EncodeToJPG(quality);
                    if (data.Length < PoseSession.MaxShirt) return new[] { which }.Concat(data).ToArray();
                }
                throw new InvalidDataException("the pictures have too much detail to send");
            }
            finally
            {
                GL.PopMatrix();
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(target);
                RenderTexture.ReleaseTemporary(small);
                Object.Destroy(result);
                Object.Destroy(part);
                Object.Destroy(ink);
                Object.Destroy(copy);
            }
        }

        // Pictures come from other computers, so only this exact size gets unpacked.
        internal static bool Fits(byte[] jpg)
        {
            if (jpg == null || jpg.Length < 20 || jpg[0] == 0 || jpg[0] > 7 || jpg[1] != 0xFF || jpg[2] != 0xD8) return false;
            for (int at = 3; at + 9 < jpg.Length;)
            {
                if (jpg[at] != 0xFF) return false;
                byte kind = jpg[at + 1];
                if (kind == 0xFF) { at++; continue; }
                if (kind >= 0xC0 && kind <= 0xCF && kind != 0xC4 && kind != 0xC8 && kind != 0xCC)
                    return (jpg[at + 5] << 8 | jpg[at + 6]) == High && (jpg[at + 7] << 8 | jpg[at + 8]) == Side * 2;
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
            try
            {
                return new Look
                {
                    Shirt = (data[0] & 1) != 0 ? GuideShirt.Tailor(art) : null,
                    Rig = (data[0] & 2) != 0 ? Cut(art, 0) : null,
                    Pack = (data[0] & 4) != 0 ? Cut(art, 1) : null
                };
            }
            finally { Object.Destroy(art); }
        }

        private static Texture2D Cut(Texture2D art, int which)
        {
            var colors = art.GetPixels(which * 2 * Patch, 0, Patch, Patch);
            var clear = art.GetPixels((which * 2 + 1) * Patch, 0, Patch, Patch);
            for (int i = 0; i < colors.Length; i++) colors[i].a = clear[i].g < .04f ? 0 : clear[i].g;
            var patch = new Texture2D(Patch, Patch, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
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
