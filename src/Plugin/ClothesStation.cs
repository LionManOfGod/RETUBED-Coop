using System;
using System.Collections;
using System.Linq;
using Footlong;
using Footlong.Content;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Right of the Hub's mirror: how to make clothes of your own, a button for their folder and one for the shirt.
    internal sealed partial class ClothesStation : IDisposable
    {
        private const float Scale = .0016f, Wide = 660, High = 640, Aside = 1.95f, Middle = 1.62f, ShelfHeight = .92f;
        private const int Folder = 0, Shirt = 1;
        private static readonly string[] steps =
        {
            "1.  Press \"Open my folder\". It opens on your desktop.",
            "2.  Copy the templates you want. Name a copy top-front.png, helmet.png and so on, as listed below.",
            "3.  Draw on the copies in any paint program and save. They show up below.",
            "4.  Press \"Create outfit\". It comes onto the table and into your outfit stash."
        };
        private readonly RectTransform root;
        private readonly GameObject shelf;
        private readonly Material wood;
        private readonly ScreenPointer pointer;
        private readonly RectTransform making, looking;
        private readonly Image open, give;
        private readonly TextMeshProUGUI giveText, status;
        private readonly RawImage[] pictures = new RawImage[6];
        private readonly TextMeshProUGUI[] missing = new TextMeshProUGUI[6];
        private readonly PlayerMirror mirror;
        private readonly OutfitStash stash;
        internal OutfitStash Stash => stash;
        internal OutfitSlots Slots { get; }
        private GameObject made;
        private float openedUntil;

        // Where the guide points.
        internal static Vector3? At { get; private set; }
        internal bool Alive => mirror && root;
        internal Transform Panel => root;
        internal GameObject Made => made;

        internal ClothesStation(PlayerMirror mirror)
        {
            this.mirror = mirror;
            var place = mirror.transform;
            Vector3 front = Vector3.ProjectOnPlane(place.forward, Vector3.up).normalized, right = Vector3.Cross(front, Vector3.up).normalized;
            // The mirror stands a little behind the wall's face.
            var wall = place.position + front * .19f + right * Aside;
            wall.y = place.position.y;

            root = HubStyle.Screen("Clothes station");
            root.localScale = Vector3.one * Scale;
            root.sizeDelta = new Vector2(Wide, High);
            root.SetPositionAndRotation(wall + Vector3.up * Middle, Quaternion.LookRotation(-front));
            pointer = ScreenPointer.On(root);
            making = Page("Make");
            looking = Page("Outfits");
            looking.gameObject.SetActive(false);
            HubStyle.Label(making, 0, 280, Wide - 50, 54, "MAKE YOUR OWN CLOTHES", 40, Color.white, true, TextAlignmentOptions.Left);
            for (int i = 0; i < steps.Length; i++)
            {
                var step = HubStyle.Label(making, 0, 213 - i * 63, Wide - 50, 60, steps[i], 25, Color.white, false, TextAlignmentOptions.Left);
                step.textWrappingMode = TextWrappingModes.Normal;
            }
            for (int i = 0; i < pictures.Length; i++)
            {
                float x = -255 + i * 102;
                HubStyle.Box(making, Clothes.Pieces[i], x, -70, 96, 96, HubStyle.Off);
                pictures[i] = new GameObject("Picture", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
                pictures[i].rectTransform.SetParent(making, false);
                pictures[i].rectTransform.anchoredPosition = new Vector2(x, -70);
                pictures[i].raycastTarget = false;
                missing[i] = HubStyle.Label(making, x, -132, 101, 24, Clothes.Pieces[i], 17, HubStyle.Soft);
            }
            status = HubStyle.Label(making, 0, -182, Wide - 50, 60, "", 22, HubStyle.Soft, false, TextAlignmentOptions.Left);
            status.textWrappingMode = TextWrappingModes.Normal;
            open = Button(making, "Open my folder", -212, -258, 200, 76, Folder, out _);
            give = Button(making, "Create outfit", 0, -258, 200, 76, Shirt, out giveText);
            Button(making, "Outfits", 212, -258, 200, 76, ShowOutfits, out _);
            BuildOutfits();

            shelf = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shelf.name = "Clothes station shelf";
            shelf.transform.SetPositionAndRotation(wall + front * .17f + Vector3.up * (ShelfHeight - .02f), Quaternion.LookRotation(front));
            shelf.transform.localScale = new Vector3(Wide * Scale, .04f, .34f);
            var like = mirror.transform.root.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r => r.sharedMaterial && r.sharedMaterial.HasProperty("_BaseColor") && r.sharedMaterial.HasProperty("_BaseMap"));
            wood = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? like?.sharedMaterial.shader ?? Shader.Find("Sprites/Default")) { name = "Clothes station shelf", color = new Color(.12f, .125f, .13f) };
            if (wood.HasProperty("_BaseColor")) wood.SetColor("_BaseColor", wood.color);
            if (wood.HasProperty("_Smoothness")) wood.SetFloat("_Smoothness", .25f);
            shelf.GetComponent<MeshRenderer>().sharedMaterial = wood;
            At = root.position;
            var model = Object.FindObjectsByType<InVentO>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(m => m.gameObject.scene.IsValid() && m.gameObject.activeInHierarchy);
            if (model)
                try { stash = new OutfitStash(model, wall + right * (Wide * Scale / 2 + .2f), front, right); }
                catch (Exception error) { Debug.LogWarning("[Clothes] No outfit stash: " + error); }
            if (GuideShirt.OwnItem)
                try { Slots = new OutfitSlots(mirror, front, right); }
                catch (Exception error) { Debug.LogWarning("[Clothes] No outfit slots: " + error); }
            Debug.Log($"[Clothes] The station hangs at {root.position:F2}.");
        }

        private RectTransform Page(string name)
        {
            var page = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            page.SetParent(root, false);
            page.sizeDelta = new Vector2(Wide, High);
            return page;
        }

        private Image Button(Transform page, string text, float x, float y, float w, float h, int index, out TextMeshProUGUI label)
        {
            var box = HubStyle.Box(page, text, x, y, w, h, HubStyle.Row);
            pointer.Add(box, index);
            keys[index] = box;
            label = HubStyle.Label(box.transform, 0, 0, w - 12, h - 8, text, 24, Color.white, true);
            return box;
        }

        private bool OnShelf => made && !made.transform.parent && !made.GetComponent<Interactable>().IsBeingHeld &&
            (made.transform.position - shelf.transform.position).sqrMagnitude < .6f * .6f;

        internal void Update()
        {
            int pressed = pointer.Take();
            stash?.Update();
            Slots?.Update();
            if (UpdateOutfits(pressed)) return;
            if (pressed == Folder && Clothes.Folder != null)
            {
                Guide.OpenPage(new Uri(Clothes.Folder).AbsoluteUri);
                openedUntil = Time.unscaledTime + 8;
            }
            bool there = OnShelf;
            string mine = Clothes.MineId;
            if (there && made.GetComponent<OutfitShirt>().Id != mine) there = false;
            if (pressed == Shirt && !there && GuideShirt.OwnItem && Clothes.Create())
            {
                if (OnShelf) Object.Destroy(made);
                made = OutfitStash.PutOut(mine, shelf.transform.position + Vector3.up * .12f, Quaternion.LookRotation(Vector3.up, -shelf.transform.forward));
                Debug.Log($"[Clothes] Created outfit {OutfitList.Code(mine)}.");
                there = true;
            }
            open.color = pointer.Over(Folder) ? HubStyle.Hover : HubStyle.Go;
            give.color = there || mine == null || !GuideShirt.OwnItem ? HubStyle.Off : pointer.Over(Shirt) ? HubStyle.Hover : HubStyle.Go;
            Show(giveText, there ? "It's on the table" : "Create outfit");
            bool any = mine != null;
            for (int i = 0; i < pictures.Length; i++)
            {
                var art = Clothes.Piece(i, out var where, out float shape);
                bool has = any && art && Clothes.Found[i];
                pictures[i].enabled = has;
                var color = has ? Color.white : HubStyle.Soft;
                if (missing[i].color != color) missing[i].color = color;
                if (!has) continue;
                pictures[i].texture = art;
                pictures[i].uvRect = where;
                var size = new Vector2(Mathf.Min(88, 88 * shape), Mathf.Min(88, 88 / shape));
                if (pictures[i].rectTransform.sizeDelta != size) pictures[i].rectTransform.sizeDelta = size;
            }
            Show(status, Time.unscaledTime < openedUntil ? "The folder is open on your desktop. Take the headset off to draw." :
                Clothes.Problem != null ? "That did not work: " + Clothes.Problem + "." :
                !any ? "Make a picture first, such as top-front.png." :
                !Clothes.IsSaved(mine) ? "New pictures. Press \"Create outfit\" to keep them." : "Outfit " + OutfitList.Code(mine) + " is in your outfit stash.");
        }

        private static void Show(TMP_Text label, string text) { if (label.text != text) label.text = text; }
        internal bool TrialClick(bool shirt) => ScreenPointer.TrialClick(shirt ? give : open);

        public void Dispose()
        {
            At = null;
            ClearSmall();
            stash?.Dispose();
            Slots?.Dispose();
            if (root) Object.Destroy(root.gameObject);
            if (shelf) Object.Destroy(shelf);
            if (wood) Object.Destroy(wood);
        }
    }

    public sealed partial class PresencePlugin
    {
        private ClothesStation clothesStation;
        private float nextStationLook;
        private bool clothesStationBroken;

        // With and without a room, like the guide.
        private void UpdateClothesStation()
        {
            if (clothesStationBroken) return;
            try
            {
                if (clothesStation != null && !clothesStation.Alive) { clothesStation.Dispose(); clothesStation = null; }
                if (clothesStation == null)
                {
                    if (Time.unscaledTime < nextStationLook) return;
                    nextStationLook = Time.unscaledTime + 1;
                    if (smoke || FLSceneManager.IsLoadingNewScene || !GuideShirt.Item || !Present.First<HubManager>()) return;
                    var mirror = FindObjectsByType<PlayerMirror>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(m => m.gameObject.scene.IsValid());
                    if (mirror) clothesStation = new ClothesStation(mirror);
                }
                OutfitStash.Loans = hubLoans; OutfitStash.Shared = shared;
                if (clothesStation != null) { clothesStation.Session = session; clothesStation.Auto = customClothes; }
                clothesStation?.Update();
            }
            catch (Exception error)
            {
                clothesStationBroken = true;
                Logger.LogError("[Clothes] The station is off: " + error);
                clothesStation?.Dispose();
                clothesStation = null;
            }
        }

        // The guest asks the guide, sees him point, and takes the shirt with their own pictures.
        private bool clothesTried;
        private IEnumerator ClothesInTrial()
        {
            void Need(bool good, string what) { if (!good) throw new InvalidOperationException("Clothes station: " + what); }
            Need(clothesStation != null && ClothesStation.At.HasValue, "there is none");
            guide.Pick(Guide.Choice.Clothes);
            yield return new WaitForSeconds(3.5f);
            var chest = guide.Middle;
            var toward = Vector3.ProjectOnPlane(ClothesStation.At.Value - chest.position, Vector3.up);
            float turned = Vector3.Angle(Vector3.ProjectOnPlane(chest.forward, Vector3.up), toward), aimed = Vector3.Angle(guide.Wrist(1).forward, ClothesStation.At.Value - guide.Wrist(1).position);
            Debug.Log($"[Guide] Points at the station: body {turned:F0}, hand {aimed:F0} degrees off.");
            StashPanel.Capture(chest.position + toward.normalized * .9f + Vector3.Cross(Vector3.up, toward.normalized) * 1.7f + Vector3.up * .2f, chest, "guide-points-front.png");
            StashPanel.Capture(chest.position - toward.normalized * 2.4f + Vector3.up * .5f, chest, "guide-points-back.png");
            Need(turned < 50 && aimed < 25, "he points somewhere else");
            string page = null;
            var before = Guide.OpenPage;
            Guide.OpenPage = address => page = address;
            bool pressed = clothesStation.TrialClick(false);
            yield return null;
            yield return null;
            Guide.OpenPage = before;
            Need(pressed && page != null && System.IO.Directory.Exists(new Uri(page).LocalPath), "the folder does not open: " + page);
            Need(clothesStation.TrialClick(true), "no ray reaches the shirt's button");
            yield return new WaitForSeconds(2);
            var shirt = clothesStation.Made;
            Need(shirt && shirt.GetComponent<OutfitShirt>().Id == Clothes.MineId && Clothes.IsSaved(Clothes.MineId) && Clothes.Saved.Count() == 1, "the outfit is not in the stash");
            Need(Clothes.Create() && Clothes.Saved.Count() == 1, "the same pictures make a second outfit");
            var panel = clothesStation.Panel;
            StashPanel.Capture(panel.position - panel.forward * 1.5f, panel, "clothes-station.png");
            StashPanel.Capture(panel.position - panel.forward * 3.6f - panel.right * 1.2f, panel, "clothes-station-far.png");
            Need(shirt && (shirt.transform.position.y - panel.position.y is > -.75f and < -.55f), "the shirt is not on the shelf: " + (shirt ? shirt.transform.position.ToString("F2") : "gone"));
            StashPanel.Capture(shirt.transform.position - panel.forward * .5f + Vector3.up * .45f, shirt.transform, "clothes-station-shirt.png");
            var slot = player.GetSlotForWearable(GuideShirt.OwnItem);
            if (slot.Occupied) Destroy(slot.RemoveFromSlot(null).gameObject);
            slot.Store(shirt.GetComponent<Storable>(), easeIn: false, ignoreTransform: true);
            player.SaveCosmetics();
            player.LoadCosmetics();
            Need(slot.Worn && slot.Worn.Def.Item == GuideShirt.OwnItem, "the shirt did not come back from the save");
            yield return new WaitForSeconds(6);
            chest = guide.Middle;
            Need(Vector3.Angle(Vector3.ProjectOnPlane(chest.forward, Vector3.up), toward) > 100, "he does not turn back");
            Debug.Log("[OwnTrial] PASS the guide points at the clothes station, and it opens the folder and gives out the shirt.");
            clothesTried = true;
        }
    }
}
