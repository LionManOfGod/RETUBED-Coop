using System;
using System.IO;
using System.Linq;
using Footlong.Content;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Trousers, helmets and what is worn on the face. Their pictures are a second JPG behind the first one, which older
    // versions of this mod do not look at: they show the shirt, the rig and the pack as before.
    internal static partial class Clothes
    {
        private const int Legs = 1, Helmet = 2, Face = 4, Mask = 8, Shield = 16;
        // The first byte of an outfit without a shirt, a rig or a pack. Older versions refuse it.
        private const byte OnlyMore = 8;
        private const int LegWide = 512, LegHigh = 668, HelmetHigh = 256, MoreHigh = 2 * Patch + LegHigh, Trailer = 9;
        private static readonly byte[] Sign = { (byte)'L', (byte)'M', (byte)'X', (byte)'1' };
        // In the order of the files: bottom-front, bottom-back, helmet, face, gas-mask, face-shield.
        private static readonly string[] moreNames = { "bottom-front", "bottom-back", "helmet", "face", "gas-mask", "face-shield" };
        // The colors. What is see-through stands to the right of them.
        private static readonly RectInt[] moreSpots =
        {
            new RectInt(0, 2 * Patch, LegWide, LegHigh), new RectInt(LegWide, 2 * Patch, LegWide, LegHigh), new RectInt(0, 0, Patch, HelmetHigh),
            new RectInt(0, Patch, Patch, Patch), new RectInt(2 * Patch, Patch, Patch, Patch), new RectInt(2 * Patch, 0, Patch, Patch)
        };
        internal static Texture2D PreviewMore { get; private set; }
        private static Rect In(RectInt spot) => new Rect(spot.x / (float)(Side * 2), spot.y / (float)MoreHigh, spot.width / (float)(Side * 2), spot.height / (float)MoreHigh);

        private static Texture2D DrawMore(string[] paths, out byte which)
        {
            which = (byte)((paths[0] ?? paths[1]) != null ? Legs : 0);
            for (int i = 2; i < paths.Length; i++) if (paths[i] != null) which |= (byte)(1 << i - 1);
            if (which == 0) return null;
            int wide = Side * 2;
            var dots = new Color32[wide * MoreHigh];
            for (int i = 0; i < dots.Length; i++) dots[i] = i >= wide * 2 * Patch && i % wide < LegWide * 2 ? ClothColor : new Color32(0, 0, 0, 255);
            for (int i = 0; i < paths.Length; i++)
            {
                if (paths[i] == null) continue;
                var art = Load(paths[i]);
                var spot = moreSpots[i];
                try
                {
                    if (i < 2) { Stamp(dots, wide, spot.x, spot.y, spot.width, spot.height, art, null); continue; }
                    var colors = Enumerable.Repeat(new Color32(0, 0, 0, 255), spot.width * spot.height).ToArray();
                    var clear = (Color32[])colors.Clone();
                    Stamp(colors, spot.width, 0, 0, spot.width, spot.height, art, clear);
                    for (int y = 0; y < spot.height; y++)
                    {
                        Array.Copy(colors, y * spot.width, dots, (spot.y + y) * wide + spot.x, spot.width);
                        Array.Copy(clear, y * spot.width, dots, (spot.y + y) * wide + spot.xMax, spot.width);
                    }
                }
                finally { Object.Destroy(art); }
            }
            var result = new Texture2D(wide, MoreHigh, TextureFormat.RGB24, false);
            result.SetPixels32(dots);
            return result;
        }

        private static byte[] Behind(byte[] first, byte[] second, byte which) =>
            first.Concat(second).Concat(new[] { which }).Concat(BitConverter.GetBytes(second.Length)).Concat(Sign).ToArray();

        // Where the second picture starts, or -1.
        private static int MoreAt(byte[] data, out byte which)
        {
            which = 0;
            int end = (data?.Length ?? 0) - Trailer;
            if (end < 20 || !data.Skip(end + 5).SequenceEqual(Sign)) return -1;
            int size = BitConverter.ToInt32(data, end + 1);
            if (size < 20 || size > end - 20 || data[end] == 0 || data[end] > 31) return -1;
            which = data[end];
            return end - size;
        }

        private static Texture2D UnpackMore(byte[] data, out byte which)
        {
            int at = MoreAt(data, out which);
            if (at < 0) return null;
            if (!IsPicture(data, at, data.Length - Trailer, Side * 2, MoreHigh)) throw new InvalidDataException("its second picture has the wrong size");
            var art = new Texture2D(2, 2, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Clamp, anisoLevel = 8 };
            if (art.LoadImage(data.Skip(at).Take(data.Length - Trailer - at).ToArray()) && art.width == Side * 2 && art.height == MoreHigh) return art;
            Object.Destroy(art);
            throw new InvalidDataException("its second picture is not a picture");
        }

        private static void AddMore(Look look, Texture2D art, byte which)
        {
            Texture2D Cut(int i) => Clothes.Cut(art, moreSpots[i].x, moreSpots[i].y, moreSpots[i].width, moreSpots[i].height);
            if ((which & Legs) != 0) look.Legs = GuideShirt.Trousers(art, In(moreSpots[0]), In(moreSpots[1]));
            if ((which & Helmet) != 0) look.Helmet = Cut(2);
            if ((which & Face) != 0) look.Face = Cut(3);
            if ((which & Mask) != 0) look.Mask = Cut(4);
            if ((which & Shield) != 0) look.Shield = Cut(5);
        }

        // What goes on something for the head (slot 0) or the face (slot 1). Plain glasses have no room for a picture.
        internal static Texture2D OnHead(Look look, int slot, ItemDef item)
        {
            if (look == null || !item || !PlayerView.PrintGear) return null;
            if (slot == 0) return look.Helmet;
            string name = item.name;
            if (name.StartsWith("SClothing_Glasses")) return null;
            if (look.Mask && name.IndexOf("GasMask", StringComparison.OrdinalIgnoreCase) >= 0) return look.Mask;
            if (look.Shield && name.IndexOf("FaceShield", StringComparison.OrdinalIgnoreCase) >= 0) return look.Shield;
            return look.Face;
        }
        internal static GearPrint.Fit HeadFit(int slot) => slot == 0 ? GearPrint.Fit.Dome : GearPrint.Fit.Face;

        // For the clothes station: the six pieces, as they are in the folder now.
        internal static readonly string[] Pieces = { "top-front", "top-back", "bottom-front", "bottom-back", "helmet", "face" };
        internal static readonly bool[] Found = new bool[6];
        internal static Texture2D Piece(int i, out Rect where, out float shape)
        {
            if (i < 2) { where = Half(i); shape = Side / (float)Tall; return Preview; }
            int spot = i < 5 ? i - 2 : folderPaths[7] != null ? 3 : folderPaths[8] != null ? 4 : 5;
            where = In(moreSpots[spot]);
            shape = moreSpots[spot].width / (float)moreSpots[spot].height;
            return PreviewMore;
        }
    }
}
