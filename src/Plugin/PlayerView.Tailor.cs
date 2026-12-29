using System.Collections.Generic;
using System.Linq;
using Footlong.Content;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // A shirt that the player made takes the place of the top half of their outfit.
    internal sealed partial class PlayerView
    {
        private const int Outfit = 6;
        // The outfit's pictures also go on the rig and the backpack.
        internal static bool PrintGear = true;
        private Texture2D rigUsed, packUsed;
        private readonly Texture2D[] headUsed = new Texture2D[2];
        internal const float Waist = 1.05f, Knee = .5f;
        private Clothes.Look own;
        // Somebody's hidden pictures take their own shirt off them. The guide's shirt always shows.
        private bool picturesHidden, refit;
        internal bool Tailored { get; private set; }
        internal string OutfitName => parts[Outfit] != null && items.TryGetValue(parts[Outfit].Id, out var item) ? item.name : "";

        internal void Wear(Clothes.Look look, bool hidden)
        {
            if (look == own && picturesHidden == hidden) return;
            own = look;
            picturesHidden = hidden;
            refit = true;
        }

        // Takes off what new pictures change. The next look puts it on again.
        private bool Refit()
        {
            var (rig, pack) = Clothes.OnGear(own, items.TryGetValue(shown.Worn[Outfit], out var outfit) && !(picturesHidden && outfit == GuideShirt.OwnItem) ? outfit : null);
            bool headNews = false;
            for (int i = 0; i < 2; i++)
            {
                var art = HeadArt(i, shown.Worn[i]);
                if (art == headUsed[i]) continue;
                headUsed[i] = art;
                Remove(i);
                headNews = true;
            }
            bool rigNews = rig != rigUsed, packNews = pack != packUsed, news = refit || headNews || rigNews || packNews;
            if (rigNews) Remove(2);
            if (packNews) Remove(4);
            if (refit) Remove(Outfit);
            rigUsed = rig;
            packUsed = pack;
            refit = false;
            return news;
        }

        private Texture2D HeadArt(int slot, uint id) => Clothes.OnHead(own, slot, items.TryGetValue(TrialWear.TryGetValue(slot, out uint trial) ? trial : id, out var item) ? item : null);

        internal static Renderer Beside(Renderer source, Mesh mesh, Material material)
        {
            var t = Child(source.transform, "Printed gear");
            t.gameObject.layer = source.gameObject.layer;
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = t.gameObject.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            return r;
        }

        internal int GearPrinted { get; private set; }

        private void Print(Part part, Texture2D picture, bool back, GearPrint.Fit fit = GearPrint.Fit.Outline)
        {
            // A skinned mesh is laid out like the shirt. Anything else hangs on a limb or on its own mount.
            Matrix4x4 Into(Renderer r)
            {
                if (skins.Contains(r)) return Matrix4x4.identity;
                var top = r.transform;
                while (top.parent && top.parent != root && System.Array.IndexOf(bones, top.parent) < 0) top = top.parent;
                return top.worldToLocalMatrix * r.transform.localToWorldMatrix;
            }
            GearPrint.Apply(part.Gear.ToArray(), Into, picture, back, (source, rest, printed, material) =>
            {
                Renderer copy;
                if (skins.Contains(source))
                {
                    var skin = Skin(printed, new[] { material }, "Printed gear");
                    part.Visuals.Add(skin);
                    copy = skin.GetComponent<Renderer>();
                }
                else copy = Beside(source, printed, material);
                source.GetComponent<MeshFilter>().sharedMesh = rest;
                foreach (var rule in part.Occlusion.Where(o => o.Copy == source).ToArray()) part.Occlusion.Add((copy, rule.Slot));
                part.Gear.Add(copy);
                GearPrinted++;
            }, part.Made, fit);
        }

        internal uint? TrialPack;
        // For trials: something else on the head or face.
        internal readonly Dictionary<int, uint> TrialWear = new Dictionary<int, uint>();
        internal uint? TrialRig;
        internal Transform TrialHead => markers[0];
        internal void TrialAgain(int slot) => Remove(slot);
        internal string TrialParts(int slot) => parts[slot] == null ? "" : string.Join("; ", parts[slot].Gear.Where(r => r).Select(r => $"{r.name}/{(r.sharedMaterial ? r.sharedMaterial.name + "/" + r.sharedMaterial.shader.name + "/" + r.sharedMaterial.renderQueue : "none")}"));
        internal bool TrialItem(ItemDef item, out uint id) => items.TryGetId(item, out id);
        private void Dress(int i, uint id)
        {
            if (i == 4 && TrialPack.HasValue) id = TrialPack.Value;
            if (TrialRig.HasValue && i == 2) id = TrialRig.Value;
            if (TrialWear.Count > 0 && i < 2) id = TrialWear.TryGetValue(i, out uint wear) ? wear : 0;
            if (i == Outfit)
            {
                bool made = picturesHidden && items.TryGetValue(id, out var item) && item == GuideShirt.OwnItem;
                if (made && GuideShirt.Default && items.TryGetId(GuideShirt.Default, out uint usual)) id = usual;
            }
            if (parts[i]?.Id == id) return;
            Put(i, id);
            if (i < 2)
            {
                headUsed[i] = HeadArt(i, id);
                if (headUsed[i]) Print(parts[i], headUsed[i], false, Clothes.HeadFit(i));
            }
            if (i == Outfit)
            {
                Tailored = own != null && (own.Shirt || own.Legs);
                if (Tailored) Tailor(parts[i], id);
            }
            else if (i == 2 && rigUsed) Print(parts[i], rigUsed, false);
            else if (i == 4 && packUsed) Print(parts[i], packUsed, true);
        }

        private void Tailor(Part part, uint id)
        {
            bool Skinned(GameObject thing, out Bounds size)
            {
                size = default;
                if (!thing.TryGetComponent<MeshFilter>(out var mesh) || !thing.TryGetComponent<Renderer>(out var cloth) || !skins.Contains(cloth)) return false;
                size = mesh.sharedMesh.bounds;
                return true;
            }
            // An overall covers both halves, so own trousers alone bring a plain shirt.
            bool top = own.Shirt || part.Visuals.Any(v => Skinned(v, out var b) && b.max.y >= Waist && b.min.y < Knee);
            for (int v = part.Visuals.Count - 1; v >= 0; v--)
            {
                var thing = part.Visuals[v];
                if (Skinned(thing, out var size) ? !(size.max.y < Waist ? own.Legs : top) : !top || thing.transform.parent != bones[2]) continue;
                var gone = new HashSet<Renderer>(thing.GetComponentsInChildren<Renderer>(true));
                part.Occlusion.RemoveAll(rule => gone.Contains(rule.Copy));
                part.Gear.RemoveAll(gone.Contains);
                skins.RemoveAll(gone.Contains);
                part.Visuals.RemoveAt(v);
                Object.Destroy(thing);
            }
            if (own.Legs) part.Visuals.Add(Skin(GuideShirt.LegsMesh, new[] { own.Legs }, "Own trousers"));
            // An overall leaves nothing below the waist.
            else if (id != 0 && part.Visuals.Count == 0) part.Visuals.Add(Skin(GuideShirt.LegsMesh, new[] { GuideShirt.LegsMaterial }, "Plain trousers"));
            if (top) part.Visuals.Add(Skin(GuideShirt.ShirtMesh, new[] { own.Shirt ? own.Shirt : GuideShirt.PlainShirt }, "Own shirt"));
        }
    }
}
