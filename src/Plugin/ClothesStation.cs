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
    internal sealed class ClothesStation : IDisposable
    {
        private const float Scale = .0016f, Wide = 660, High = 640, Aside = 1.95f, Middle = 1.62f, ShelfHeight = .92f;
        private const int Folder = 0, Shirt = 1;
        private static readonly string[] steps =
        {
            "1.  Press \"Open my folder\". It opens on your desktop.",
            "2.  Copy front-template.png and back-template.png. Name the copies front.png and back.png.",
            "3.  Draw on them in any paint program and save.",
            "4.  Your shirt changes in a few seconds. Look in the mirror!"
        };
        private readonly RectTransform root;
        private readonly GameObject shelf;
        private readonly Material wood;
        private readonly ScreenPointer pointer;
        private readonly Image open, give;
        private readonly TextMeshProUGUI giveText, status;
        private readonly RawImage[] pictures = new RawImage[2];
        private readonly TextMeshProUGUI[] missing = new TextMeshProUGUI[2];
        private readonly PlayerMirror mirror;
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
            HubStyle.Label(root, 0, 280, Wide - 50, 54, "MAKE YOUR OWN CLOTHES", 40, Color.white, true, TextAlignmentOptions.Left);
            for (int i = 0; i < steps.Length; i++)
            {
                var step = HubStyle.Label(root, 0, 213 - i * 63, Wide - 50, 60, steps[i], 25, Color.white, false, TextAlignmentOptions.Left);
                step.textWrappingMode = TextWrappingModes.Normal;
            }
            for (int i = 0; i < 2; i++)
            {
                float x = -210 + i * 192;
                HubStyle.Box(root, i == 0 ? "Front" : "Back", x, -118, 184, 164, HubStyle.Off);
                pictures[i] = new GameObject("Picture", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
                pictures[i].rectTransform.SetParent(root, false);
                pictures[i].rectTransform.sizeDelta = new Vector2(168, 150);
                pictures[i].rectTransform.anchoredPosition = new Vector2(x, -118);
                pictures[i].raycastTarget = false;
                missing[i] = HubStyle.Label(root, x, -118, 170, 70, i == 0 ? "No front.png yet" : "No back.png yet", 22, HubStyle.Soft);
            }
            status = HubStyle.Label(root, 196, -118, 216, 160, "", 22, HubStyle.Soft, false, TextAlignmentOptions.Left);
            status.textWrappingMode = TextWrappingModes.Normal;
            open = Button("Open my folder", -158, Folder, out _);
            give = Button("Give me my shirt", 158, Shirt, out giveText);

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
            Debug.Log($"[Clothes] The station hangs at {root.position:F2}.");
        }

        private Image Button(string text, float x, int index, out TextMeshProUGUI label)
        {
            var box = HubStyle.Box(root, text, x, -258, 304, 76, HubStyle.Row);
            pointer.Add(box, index);
            label = HubStyle.Label(box.transform, 0, 0, 290, 66, text, 28, Color.white, true);
            return box;
        }

        private bool OnShelf => made && !made.transform.parent && !made.GetComponent<Interactable>().IsBeingHeld &&
            (made.transform.position - shelf.transform.position).sqrMagnitude < .6f * .6f;

        internal void Update()
        {
            int pressed = pointer.Take();
            if (pressed == Folder && Clothes.Folder != null)
            {
                Guide.OpenPage(new Uri(Clothes.Folder).AbsoluteUri);
                openedUntil = Time.unscaledTime + 8;
            }
            bool there = OnShelf;
            if (pressed == Shirt && !there && GuideShirt.OwnItem)
            {
                made = Items.SpawnItem(GuideShirt.OwnItem, shelf.transform.position + Vector3.up * .12f, Quaternion.LookRotation(Vector3.up, -shelf.transform.forward));
                Debug.Log("[Clothes] The station gave out a shirt.");
                there = true;
            }
            open.color = pointer.Over(Folder) ? HubStyle.Hover : HubStyle.Go;
            give.color = there || !GuideShirt.OwnItem ? HubStyle.Off : pointer.Over(Shirt) ? HubStyle.Hover : HubStyle.Go;
            Show(giveText, there ? "It's on the shelf" : "Give me my shirt");
            bool any = Clothes.Own != null;
            for (int i = 0; i < 2; i++)
            {
                bool has = any && Clothes.Preview && Clothes.Found[i];
                pictures[i].enabled = has;
                missing[i].enabled = !has;
                if (!has) continue;
                pictures[i].texture = Clothes.Preview;
                pictures[i].uvRect = Clothes.Half(i);
            }
            Show(status, Time.unscaledTime < openedUntil ? "The folder is open on your desktop. Take the headset off to draw." :
                Clothes.Problem != null ? "That did not work: " + Clothes.Problem + "." :
                any ? "You are wearing these. The other players see them too." : "Without pictures the shirt is plain black.");
        }

        private static void Show(TMP_Text label, string text) { if (label.text != text) label.text = text; }
        internal bool TrialClick(bool shirt) => ScreenPointer.TrialClick(shirt ? give : open);

        public void Dispose()
        {
            At = null;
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
                    if (smoke || FLSceneManager.IsLoadingNewScene || !GuideShirt.Item || !FindFirstObjectByType<HubManager>()) return;
                    var mirror = FindObjectsByType<PlayerMirror>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(m => m.gameObject.scene.IsValid());
                    if (mirror) clothesStation = new ClothesStation(mirror);
                }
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
