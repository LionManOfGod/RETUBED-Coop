using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // A shirt to take from the clothes station. Whoever wears it has their own pictures on it, or black cloth without any.
    internal static partial class GuideShirt
    {
        internal const string OwnReference = "extref://lionmanofgod.coop/Item/Outfit_Own";
        private const string OwnFoldedKey = "lionmanofgod.coop.own.folded", OwnWornKey = "lionmanofgod.coop.own.worn";
        internal static ItemDef OwnItem { get; private set; }
        internal static bool IsMade(ItemDef item) => item && (item == Item || item == OwnItem);
        // These stay for good, because shirts in the Hub use them. Only their pictures change.
        private static Material ownCloth, ownFold;
        private static Texture2D blankCloth, blankFold, printedFold;
        private static Matrix4x4 foldTurn;

        private static void BuildOwn(ItemDef model)
        {
            blankCloth = Print(ShirtMesh, 64, Matrix4x4.identity);
            ownCloth = new Material(cloth) { name = "Own shirt" };
            ownCloth.SetTexture("_BaseMap", blankCloth);
            var item = NewItem(model, "Outfit_Own", OwnReference);
            var worn = Object.Instantiate(Worn, shelf);
            worn.name = "Outfit_Own_Worn";
            foreach (var skin in worn.GetComponentsInChildren<SosigSkinner>(true).Where(k => k.name == "Shirt"))
                skin.GetComponent<MeshRenderer>().sharedMaterial = ownCloth;

            var folded = Object.Instantiate(shelf.Find("Outfit_Guide_Folded").gameObject, shelf);
            folded.name = "Outfit_Own_Folded";
            var pile = folded.GetComponentInChildren<MeshRenderer>(true);
            foldTurn = folded.transform.worldToLocalMatrix * pile.transform.localToWorldMatrix;
            blankFold = Print(FoldMesh, 64, foldTurn);
            ownFold = new Material(Folded.sharedMaterial) { name = "Own shirt, folded" };
            ownFold.SetTexture("_BaseMap", blankFold);
            pile.sharedMaterial = ownFold;
            folded.AddComponent<OutfitShirt>();
            Enlist(item, OwnReference, worn, OwnWornKey, folded, OwnFoldedKey);
            OwnItem = item;
        }

        private static Mesh FoldMesh => Folded.GetComponent<MeshFilter>().sharedMesh;

        private static Texture2D Fold(Texture2D joined, int size) => Print(FoldMesh, size, foldTurn,
            (joined, (at, normal) => normal.z < .5f ? (Vector2?)null : Clothes.Middle(-at.x, at.y - .04f, 0)),
            (joined, (at, normal) => normal.z > -.5f ? (Vector2?)null : Clothes.Middle(at.x, at.y, .5f)));

        // For an outfit without a shirt, when the player wears an overall.
        internal static Material PlainShirt => plainShirt ? plainShirt : plainShirt = NewPlain();
        private static Material plainShirt;
        private static Material NewPlain()
        {
            var made = new Material(ownCloth) { name = "Plain shirt" };
            made.SetTexture("_BaseMap", blankCloth);
            return made;
        }
        internal static Material UsualFold => ownFold;
        // The cloth of a folded shirt with this outfit's pictures, or a blank one.
        internal static Material FoldFor(string id)
        {
            var made = new Material(ownFold) { name = "Folded outfit" };
            made.SetTexture("_BaseMap", blankFold);
            if (id == null) return made;
            var joined = Clothes.Pictures(id);
            try { made.SetTexture("_BaseMap", Fold(joined, 768)); }
            finally { Object.Destroy(joined); }
            return made;
        }
        internal static void Drop(Material made)
        {
            if (!made) return;
            var print = made.GetTexture("_BaseMap");
            if (print && print != blankFold) Object.Destroy(print);
            Object.Destroy(made);
        }

        // Puts this player's pictures on the shirt, or takes them off.
        internal static void ShowOwn(Material shirt, Texture2D joined)
        {
            if (!OwnItem) return;
            ownCloth.SetTexture("_BaseMap", shirt ? shirt.GetTexture("_BaseMap") : blankCloth);
            if (printedFold) Object.Destroy(printedFold);
            // The middle of the shirt lies on top.
            printedFold = !shirt || !joined ? null : Fold(joined, 1024);
            ownFold.SetTexture("_BaseMap", printedFold ? printedFold : blankFold);
        }
    }
}
