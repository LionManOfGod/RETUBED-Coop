using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The outfits this player approved, hid or took over from others. They are kept beside the My clothes folder.
    internal static partial class Clothes
    {
        internal static readonly OutfitList List = new OutfitList();
        private static readonly HashSet<string> saved = new HashSet<string>();
        private static string outfits;
        private static bool auto = true;

        // On: outfits that this player has not seen before are approved by themselves.
        internal static bool Auto
        {
            get => auto;
            set
            {
                auto = value;
                foreach (var other in others) See(other.Key, other.Value);
            }
        }
        // The outfit this player put on. Without one they wear the pictures in the My clothes folder.
        internal static string Wearing { get; private set; }
        internal static string OwnId { get; private set; }
        // The outfit in the My clothes folder.
        internal static string MineId { get; private set; }
        private static byte[] mine;
        // The oldest first, as they came in.
        internal static IEnumerable<string> Saved => saved.OrderBy(id => List.Entries.TryGetValue(id, out var entry) ? entry.At : 0).ThenBy(id => id);
        internal static bool IsSaved(string id) => saved.Contains(id);

        internal static bool Has(ulong player) => others.ContainsKey(player);
        internal static string IdOf(ulong player) => others.TryGetValue(player, out var look) ? look.Id : null;
        // They have pictures that this player did not approve.
        internal static bool IsHidden(ulong player) => others.TryGetValue(player, out var look) && !List.Approves(look.Id);
        internal static Look For(ulong player) => others.TryGetValue(player, out var look) && List.Approves(look.Id) ? look : null;

        internal static void Toggle(ulong player) { if (others.TryGetValue(player, out var look)) Approve(look.Id, !List.Approves(look.Id), session?.NameOf(player)); }
        internal static void Approve(string id, bool yes, string from = null)
        {
            List.Set(id, yes, from, DateTime.UtcNow.Ticks);
            Keep();
            Debug.Log($"[Clothes] Outfit {OutfitList.Code(id)} is {(yes ? "approved" : "hidden")}.");
        }
        internal static void ForgetApproved()
        {
            List.ForgetApproved();
            if (OwnId != null && !Mixed) List.See(OwnId, null, true, DateTime.UtcNow.Ticks);
            foreach (var other in others) See(other.Key, other.Value);
            Keep();
        }

        private static void See(ulong player, Look look)
        {
            if (List.See(look.Id, session?.NameOf(player), auto, DateTime.UtcNow.Ticks)) Keep();
        }

        // Puts the pictures in the folder into the outfit stash. The same pictures only go in once.
        internal static bool Create()
        {
            if (outfits == null || mine == null) return false;
            try
            {
                if (saved.Contains(MineId)) return true;
                File.WriteAllBytes(Path.Combine(outfits, MineId + ".outfit"), mine);
                saved.Add(MineId);
                Approve(MineId, true, "you");
                return true;
            }
            catch (Exception error) { Debug.LogWarning("[Clothes] Cannot keep an outfit: " + error.Message); return false; }
        }

        // Keeps a copy of what this player wears.
        internal static bool Get(ulong player)
        {
            if (outfits == null || !others.TryGetValue(player, out var look)) return false;
            try
            {
                File.WriteAllBytes(Path.Combine(outfits, look.Id + ".outfit"), look.Data);
                saved.Add(look.Id);
                Approve(look.Id, true, session?.NameOf(player));
                return true;
            }
            catch (Exception error) { Debug.LogWarning("[Clothes] Cannot keep an outfit: " + error.Message); return false; }
        }

        // Which outfit a shirt with this number is, as far as this player knows it.
        internal static string BySeed(int seed)
        {
            if (MineId != null && OutfitList.Fits(seed, MineId)) return MineId;
            foreach (string id in saved) if (OutfitList.Fits(seed, id)) return id;
            foreach (var other in others.Values) if (OutfitList.Fits(seed, other.Id)) return other.Id;
            return null;
        }
        internal static bool MayShow(string id) => id == MineId || saved.Contains(id) || List.Approves(id);
        internal static Texture2D Pictures(string id) =>
            Unpack(id == MineId ? mine : saved.Contains(id) ? Stored(id) : others.Values.First(o => o.Id == id).Data);

        // A shirt out of the outfit stash changes this player's pictures when they put it on.
        private static string wornName;
        private static int wornSeed;
        private static void SeeWorn()
        {
            var player = Footlong.Singleton<Footlong.Player>.I;
            var worn = player && player.wearableSlots.outfit ? player.wearableSlots.outfit.Worn : null;
            if (!worn || !worn.TryGetComponent<Footlong.Serialization.SerializableObjectRoot>(out var root)) return;
            string name = worn.Def?.Item ? worn.Def.Item.name : "";
            if (name == wornName && root.InstanceSeed == wornSeed) return;
            bool first = wornName == null;
            wornName = name;
            wornSeed = root.InstanceSeed;
            // The start of the game only shows what this player already wore.
            if (first && name != "Outfit_Own") return;
            if (name != "Outfit_Own") { if (Wearing != null) Wear(null); return; }
            string id = BySeed(root.InstanceSeed);
            if (id == null || id == Wearing) return;
            if (!saved.Contains(id) && !Get(others.First(o => o.Value.Id == id).Key)) return;
            Wear(id);
            Debug.Log($"[Clothes] Put on outfit {OutfitList.Code(id)}.");
        }

        // Null goes back to the pictures in the folder.
        internal static void Wear(string id)
        {
            if (id != null && !saved.Contains(id)) return;
            Wearing = id;
            nextLook = 0;
            if (outfits == null) return;
            try { File.WriteAllText(Path.Combine(outfits, "wearing.txt"), id ?? ""); }
            catch (Exception error) { Debug.LogWarning("[Clothes] Cannot remember the outfit: " + error.Message); }
        }

        internal static void Forget(string id)
        {
            if (Wearing == id) Wear(null);
            ClearMix(id);
            saved.Remove(id);
            List.Entries.Remove(id);
            foreach (string kind in new[] { ".outfit", ".jpg" })
                try { File.Delete(Path.Combine(outfits, id + kind)); }
                catch (Exception error) { Debug.LogWarning("[Clothes] Cannot delete an outfit: " + error.Message); }
            Keep();
        }

        private static void Keep()
        {
            if (outfits == null) return;
            try { File.WriteAllText(Path.Combine(outfits, "list.txt"), List.Write()); }
            catch (Exception error) { Debug.LogWarning("[Clothes] Cannot keep the outfit list: " + error.Message); }
        }

        private static void OpenOutfits(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                outfits = folder;
                string list = Path.Combine(folder, "list.txt"), worn = Path.Combine(folder, "wearing.txt");
                if (File.Exists(list)) List.Read(File.ReadAllText(list));
                foreach (string file in Directory.GetFiles(folder, "*.outfit"))
                    if (OutfitList.IsId(Path.GetFileNameWithoutExtension(file))) saved.Add(Path.GetFileNameWithoutExtension(file));
                foreach (string file in Directory.GetFiles(folder, "*.jpg"))
                {
                    string id = Path.GetFileNameWithoutExtension(file);
                    if (OutfitList.IsId(id) && !saved.Contains(id) && !List.Entries.ContainsKey(id)) File.Delete(file);
                }
                if (File.Exists(worn) && File.ReadAllText(worn).Trim() is { } wearing && saved.Contains(wearing)) Wearing = wearing;
                ReadMix(folder);
            }
            catch (Exception error) { Debug.LogWarning("[Clothes] Cannot open the outfits: " + error.Message); }
        }

        private static byte[] Stored(string id)
        {
            string path = Path.Combine(outfits, id + ".outfit");
            if (new FileInfo(path).Length > PoseSession.MaxShirt) throw new InvalidDataException("the outfit's file is too large");
            byte[] data = File.ReadAllBytes(path);
            if (OutfitList.Id(data) != id || !Fits(data)) throw new InvalidDataException("the outfit's file is damaged");
            return data;
        }

        // A small picture of front and back for the list.
        private const int SmallWide = 256, SmallHigh = SmallWide * Tall / (Side * 2);
        private static void Shrink(Texture2D art, string id, Rect part)
        {
            if (outfits == null) return;
            string path = Path.Combine(outfits, id + ".jpg");
            if (File.Exists(path)) return;
            var small = RenderTexture.GetTemporary(SmallWide, SmallHigh, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var before = RenderTexture.active;
            var copy = new Texture2D(SmallWide, SmallHigh, TextureFormat.RGB24, false);
            try
            {
                Graphics.Blit(art, small, part.size, part.position);
                RenderTexture.active = small;
                copy.ReadPixels(new Rect(0, 0, SmallWide, SmallHigh), 0, 0);
                File.WriteAllBytes(path, copy.EncodeToJPG(80));
            }
            catch (Exception error) { Debug.LogWarning("[Clothes] Cannot make a small picture: " + error.Message); }
            finally
            {
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(small);
                Object.Destroy(copy);
            }
        }
        internal static Texture2D Small(string id)
        {
            string path = outfits == null ? null : Path.Combine(outfits, id + ".jpg");
            if (path == null || !File.Exists(path)) return null;
            var art = new Texture2D(2, 2, TextureFormat.RGB24, false) { wrapMode = TextureWrapMode.Clamp };
            if (art.LoadImage(File.ReadAllBytes(path)) && art.width == SmallWide) return art;
            Object.Destroy(art);
            return null;
        }

        // The graphics card used to do this, but each brand rounds differently. Whole numbers give the same
        // picture, and so the same ID, on every PC.
        private static int[] light;
        private static byte[] dark;
        internal static readonly Color32 ClothColor = new Color32(47, 47, 49, 255);
        private static void Stamp(Color32[] onto, int wide, int left, int low, int w, int h, Texture2D art, Color32[] clear)
        {
            if (light == null)
            {
                dark = Enumerable.Range(0, 65536).Select(i => i / 65535.0).Select(v => (byte)Math.Round(255 * (v <= .0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - .055))).ToArray();
                light = Enumerable.Range(0, 256).Select(i => i / 255.0).Select(v => (int)Math.Round(65535 * (v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4)))).ToArray();
            }
            var from = art.GetPixels32();
            int sw = art.width, sh = art.height, fw = w, fh = h;
            // Fits it inside without stretching.
            if ((long)sw * h > (long)sh * w) fh = Math.Max(1, (int)(((long)sh * w * 2 + sw) / (2L * sw)));
            else fw = Math.Max(1, (int)(((long)sw * h * 2 + sh) / (2L * sh)));
            left += (w - fw) / 2;
            low += (h - fh) / 2;
            int across = Math.Min(4, (sw + fw - 1) / fw), up = Math.Min(4, (sh + fh - 1) / fh);
            bool smooth = across == 1 && up == 1;
            for (int y = 0; y < fh; y++)
                for (int x = 0; x < fw; x++)
                {
                    long r = 0, g = 0, b = 0, a = 0, all = 0;
                    void Add(int px, int py, long weight)
                    {
                        var c = from[Math.Max(0, Math.Min(sh - 1, py)) * sw + Math.Max(0, Math.Min(sw - 1, px))];
                        long part = weight * c.a;
                        r += part * light[c.r]; g += part * light[c.g]; b += part * light[c.b];
                        a += part;
                        all += weight * 255;
                    }
                    if (smooth)
                    {
                        // Between the four nearest dots, in 256ths.
                        int px = (int)((2L * x + 1) * sw * 128 / fw) - 128, py = (int)((2L * y + 1) * sh * 128 / fh) - 128;
                        int ix = px >> 8, iy = py >> 8, tx = px & 255, ty = py & 255;
                        Add(ix, iy, (256 - tx) * (256 - ty)); Add(ix + 1, iy, tx * (256 - ty)); Add(ix, iy + 1, (256 - tx) * ty); Add(ix + 1, iy + 1, tx * ty);
                    }
                    else
                        for (int v = 0; v < up; v++)
                            for (int u = 0; u < across; u++)
                                Add((int)((2L * (x * across + u) + 1) * sw / (2L * fw * across)), (int)((2L * (y * up + v) + 1) * sh / (2L * fh * up)), 1);
                    int at = (low + y) * wide + left + x;
                    if (clear == null)
                    {
                        // Black cloth shows where a picture is see-through.
                        var cloth = onto[at];
                        long rest = all - a;
                        onto[at] = new Color32(dark[(r + rest * light[cloth.r]) / all], dark[(g + rest * light[cloth.g]) / all], dark[(b + rest * light[cloth.b]) / all], 255);
                    }
                    else
                    {
                        if (a > 0) onto[at] = new Color32(dark[r / a], dark[g / a], dark[b / a], 255);
                        byte seen = (byte)(a * 255 / all);
                        clear[at] = new Color32(seen, seen, seen, 255);
                    }
                }
        }

        // For trials: many outfits, the same picture with other IDs.
        internal static void TrialMany(string id, int count)
        {
            byte[] data = Stored(id);
            for (int i = 1; i <= count; i++)
            {
                byte[] other = data.Concat(new byte[i]).ToArray();
                string made = OutfitList.Id(other);
                File.WriteAllBytes(Path.Combine(outfits, made + ".outfit"), other);
                saved.Add(made);
                Approve(made, true, "Trial");
            }
        }

        // For trials: what the cloth looks like when the graphics card draws it.
        internal static Color32 TrialCloth()
        {
            var small = RenderTexture.GetTemporary(4, 4, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var before = RenderTexture.active;
            Graphics.SetRenderTarget(small);
            GL.Clear(false, true, GuideShirt.Cloth);
            var dot = new Texture2D(4, 4, TextureFormat.RGB24, false);
            dot.ReadPixels(new Rect(0, 0, 4, 4), 0, 0);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(small);
            var color = dot.GetPixels32()[0];
            Object.Destroy(dot);
            return color;
        }
    }
}
