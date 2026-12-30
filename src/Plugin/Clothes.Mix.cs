using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // One piece of one outfit, another piece of another, from the slots at the mirror. What has no outfit of its own comes from the outfit this player wears.
    internal static partial class Clothes
    {
        internal static readonly string[] MixNames = { "Helmet", "Face", "Shirt front", "Shirt back", "Pants front", "Pants back" };
        private static readonly string[] mix = new string[6];
        private static readonly Dictionary<string, byte> pieces = new Dictionary<string, byte>();
        internal static string MixOf(int piece) => mix[piece];
        private static bool Mixed => mix.Any(id => id != null);

        internal static void SetMix(int piece, string id)
        {
            if (mix[piece] == id || id != null && !KeepFor(id)) return;
            mix[piece] = id;
            nextLook = 0;
            KeepMix();
            Debug.Log($"[Clothes] {MixNames[piece]}: {(id == null ? "as worn" : "outfit " + OutfitList.Code(id))}.");
        }

        // An outfit in a slot has to be there next time too.
        private static bool KeepFor(string id)
        {
            if (saved.Contains(id)) return true;
            if (id == MineId) return Create();
            foreach (var other in others) if (other.Value.Id == id) return Get(other.Key);
            return false;
        }

        private static byte[] DataOf(string id) => id == MineId ? mine : saved.Contains(id) ? Stored(id) : others.Values.FirstOrDefault(o => o.Id == id)?.Data;

        internal static bool HasPiece(string id, int piece)
        {
            if (id == null) return false;
            if (!pieces.TryGetValue(id, out byte has))
            {
                byte[] data;
                try { data = DataOf(id); } catch (Exception error) { Debug.LogWarning("[Clothes] Cannot read an outfit: " + error.Message); data = null; }
                if (data == null) return false;
                MoreAt(data, out byte which);
                has = (byte)(((which & Helmet) != 0 ? 1 : 0) | ((which & (Face | Mask | Shield)) != 0 ? 2 : 0) |
                    ((data[0] & 3) != 0 ? 4 : 0) | ((data[0] & 5) != 0 ? 8 : 0) | ((which & Legs) != 0 ? 48 : 0));
                pieces[id] = has;
            }
            return (has & 1 << piece) != 0;
        }

        // The shirt's front has the rig with it, and its back the pack. Both stand on their own side of the first picture.
        private static byte[] Compose(byte[] worn)
        {
            var read = new Dictionary<string, byte[]>();
            var from = mix.Select(id => id == null ? worn : read.TryGetValue(id, out var known) ? known : read[id] = Stored(id)).ToArray();
            byte Which(byte[] data) { MoreAt(data, out byte has); return has; }
            byte[] Part(byte[] data, bool more)
            {
                int at = MoreAt(data, out _), start = more ? at : 1, end = more ? data.Length - Trailer : at < 0 ? data.Length : at;
                return data.Skip(start).Take(end - start).ToArray();
            }
            byte top = (byte)((from[2] == null ? 0 : from[2][0] & 3) | (from[3] == null ? 0 : from[3][0] & 5)),
                which = (byte)(Which(from[0]) & Helmet | Which(from[1]) & (Face | Mask | Shield) | (Which(from[4]) | Which(from[5])) & Legs);
            if (top == 0 && which == 0) return null;
            if (top == 0) top = OnlyMore;
            int wide = Side * 2;
            Texture2D front = null, more = null;
            byte[] first = null, second = null;
            try
            {
                // What comes from one outfit alone needs no new picture.
                if (from[2] != null && from[2] == from[3]) first = Part(from[2], false);
                else
                {
                    var dots = new Color32[wide * High];
                    for (int i = 0; i < dots.Length; i++) dots[i] = i < wide * Patch ? new Color32(0, 0, 0, 255) : ClothColor;
                    for (int side = 0; side < 2; side++)
                        if (from[2 + side] != null) Take(Unpack(from[2 + side]), dots, new RectInt(side * Side, 0, Side, High));
                    front = new Texture2D(wide, High, TextureFormat.RGB24, false);
                    front.SetPixels32(dots);
                }
                if (which != 0 && from[0] == from[1] && from[1] == from[4] && from[4] == from[5]) second = Part(from[0], true);
                else if (which != 0)
                {
                    var dots = new Color32[wide * MoreHigh];
                    for (int i = 0; i < dots.Length; i++) dots[i] = i >= wide * 2 * Patch && i % wide < LegWide * 2 ? ClothColor : new Color32(0, 0, 0, 255);
                    foreach (var (piece, spots) in new[] { (0, new[] { 2 }), (1, new[] { 3, 4, 5 }), (4, new[] { 0 }), (5, new[] { 1 }) })
                        foreach (int spot in spots)
                        {
                            var at = moreSpots[spot];
                            // What is see-through stands beside the colors, except for trousers.
                            if (from[piece] != null && UnpackMore(from[piece], out _) is { } art && art) Take(art, dots, new RectInt(at.x, at.y, at.width * (spot < 2 ? 1 : 2), at.height));
                        }
                    more = new Texture2D(wide, MoreHigh, TextureFormat.RGB24, false);
                    more.SetPixels32(dots);
                }
                for (int quality = 88; quality > 5; quality -= 12)
                {
                    // Too much for one message: the pictures that were taken over have to become smaller too.
                    if (quality <= 52 && !front) { front = new Texture2D(2, 2, TextureFormat.RGB24, false); front.LoadImage(first); }
                    if (quality <= 52 && second != null && !more) { more = new Texture2D(2, 2, TextureFormat.RGB24, false); more.LoadImage(second); }
                    if (front) first = front.EncodeToJPG(quality);
                    if (more) second = more.EncodeToJPG(quality);
                    if (1 + first.Length + (second == null ? 0 : second.Length + Trailer) >= PoseSession.MaxShirt) continue;
                    var whole = new[] { top }.Concat(first).ToArray();
                    return second == null ? whole : Behind(whole, second, which);
                }
                throw new InvalidDataException("the pictures have too much detail to send");
            }
            finally { if (front) Object.Destroy(front); if (more) Object.Destroy(more); }
        }

        private static void Take(Texture2D art, Color32[] onto, RectInt part)
        {
            var colors = art.GetPixels32();
            for (int y = part.y; y < part.yMax; y++) Array.Copy(colors, y * art.width + part.x, onto, y * art.width + part.x, part.width);
            Object.Destroy(art);
        }

        // One piece of an outfit for a slot.
        internal static Texture2D PieceArt(string id, int piece)
        {
            byte[] data = DataOf(id);
            if (data == null || !HasPiece(id, piece)) return null;
            bool shirt = piece == 2 || piece == 3;
            var art = shirt ? Unpack(data) : UnpackMore(data, out _);
            try
            {
                MoreAt(data, out byte which);
                int spot = piece == 0 ? 2 : piece > 3 ? piece - 4 : (which & Face) != 0 ? 3 : (which & Mask) != 0 ? 4 : 5;
                var at = shirt ? new RectInt((piece - 2) * Side, Patch, Side, Tall) : moreSpots[spot];
                if (piece < 2) return Cut(art, at.x, at.y, at.width, at.height);
                var part = new Texture2D(at.width, at.height, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
                part.SetPixels(art.GetPixels(at.x, at.y, at.width, at.height));
                part.Apply(true);
                return part;
            }
            finally { Object.Destroy(art); }
        }

        // For trials: which of the pieces have something else than bare cloth or nothing.
        internal static string TrialFilled()
        {
            string filled = "";
            for (int side = 0; side < 2; side++) filled += Busy(Unpack(Own.Data), new RectInt(side * Side, Patch, Side, Tall)) ? "1" : "0";
            foreach (int spot in new[] { 0, 1, 2, 3 }) filled += Busy(UnpackMore(Own.Data, out _), moreSpots[spot]) ? "1" : "0";
            for (int side = 0; side < 2; side++) filled += Busy(Unpack(Own.Data), new RectInt(side * Side, 0, Patch, Patch)) ? "1" : "0";
            return filled;
        }
        private static bool Busy(Texture2D art, RectInt at)
        {
            var colors = art.GetPixels(at.x, at.y, at.width, at.height);
            Object.Destroy(art);
            return colors.Max(c => c.maxColorComponent) > .5f;
        }

        private static void KeepMix()
        {
            if (outfits == null) return;
            try { File.WriteAllText(Path.Combine(outfits, "slots.txt"), string.Concat(mix.Select(id => (id ?? "") + "\n"))); }
            catch (Exception error) { Debug.LogWarning("[Clothes] Cannot remember the slots: " + error.Message); }
        }

        private static void ReadMix(string folder)
        {
            string path = Path.Combine(folder, "slots.txt");
            if (!File.Exists(path)) return;
            var lines = File.ReadAllText(path).Split('\n').Select(l => l.Trim()).ToArray();
            for (int i = 0; i < mix.Length && i < lines.Length; i++) if (saved.Contains(lines[i])) mix[i] = lines[i];
        }

        private static void ClearMix(string id)
        {
            pieces.Remove(id ?? "");
            bool any = false;
            for (int i = 0; i < mix.Length; i++) if (mix[i] != null && (id == null || mix[i] == id)) { mix[i] = null; any = true; }
            if (any) { nextLook = 0; KeepMix(); }
        }
    }
}
