using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RetubedCoop
{
    // The rounded panels, type and blue of the game's own Hub screens. They come from
    // the game while it runs. Without them a screen is plain but still works.
    internal static class HubStyle
    {
        internal static readonly Color Back = new Color(.105f, .11f, .115f), Row = new Color(.215f, .22f, .225f), Off = new Color(.15f, .155f, .16f),
            Accent = new Color(0, .533f, 1), Go = new Color(0, .33f, .62f), Hover = new Color(.31f, .33f, .36f), Stop = new Color(.54f, .14f, .13f),
            Soft = new Color(.74f, .745f, .755f), Frame = new Color(.53f, .53f, .53f);
        internal static Sprite Panel, Outline, Check;
        internal static TMP_FontAsset Light, Bold;

        internal static void Find()
        {
            if (Panel && Light && Bold && Check && Outline) return;
            var sprites = Resources.FindObjectsOfTypeAll<Sprite>();
            Sprite One(string name) => sprites.FirstOrDefault(s => s && s.name == name);
            Panel = One("Footlong_UI_BasePanel_NineSlice");
            Outline = One("Footlong_UI_BasePanel_NineSlice_Outline");
            Check = One("check thick");
            var fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            Light = fonts.FirstOrDefault(f => f && f.name == "IBMPlexSansCondensed-Light SDF");
            Bold = fonts.FirstOrDefault(f => f && f.name == "IBMPlexSansCondensed-Bold SDF");
        }

        internal static Image Box(Transform parent, string name, float x, float y, float w, float h, Color color, Sprite sprite = null)
        {
            var box = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            box.rectTransform.SetParent(parent, false);
            box.rectTransform.sizeDelta = new Vector2(w, h);
            box.rectTransform.anchoredPosition = new Vector2(x, y);
            Paint(box, color, sprite ? sprite : Panel);
            return box;
        }

        internal static void Paint(Image box, Color color, Sprite sprite)
        {
            box.color = color;
            box.sprite = sprite;
            if (!sprite) return;
            box.type = Image.Type.Sliced;
            box.pixelsPerUnitMultiplier = 5; // As round as the game's own rows.
        }

        internal static TextMeshProUGUI Label(Transform parent, float x, float y, float w, float h, string text, float size, Color color, bool bold = false,
            TextAlignmentOptions align = TextAlignmentOptions.Center)
        {
            var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            label.rectTransform.SetParent(parent, false);
            label.rectTransform.sizeDelta = new Vector2(w, h);
            label.rectTransform.anchoredPosition = new Vector2(x, y);
            var font = bold ? Bold : Light;
            if (font) label.font = font;
            label.alignment = align;
            label.fontSize = size;
            label.color = color;
            label.richText = false;
            label.text = text;
            return label;
        }

        // The button that this hand presses with the trigger, or -1. The one it points at lights up.
        internal static int Touch(Image[] buttons, System.Func<int, bool> enabled, Footlong.InteractionHand hand, ref bool pressed)
        {
            var tip = hand ? hand.ControllerRefTransform(Footlong.InteractionHand.ReferenceTransform.Tip) : null;
            if (!tip) return -1;
            bool trigger = hand.TriggerInputRaw, click = trigger && !pressed && !hand.IsHoldingSomething;
            pressed = trigger;
            for (int i = 0; i < buttons.Length; i++)
            {
                if (!buttons[i].gameObject.activeSelf || enabled?.Invoke(i) == false) continue;
                var p = buttons[i].rectTransform.InverseTransformPoint(tip.position);
                if (Mathf.Abs(p.z) > 48 || !buttons[i].rectTransform.rect.Contains(p)) continue;
                buttons[i].color = Hover;
                return click ? i : -1;
            }
            return -1;
        }

        internal static RectTransform Screen(string name)
        {
            Find();
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(Image));
            var root = (RectTransform)go.transform;
            go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            Paint(go.GetComponent<Image>(), Back, Panel);
            root.sizeDelta = new Vector2(480, 540);
            root.localScale = Vector3.one * .0012f;
            return root;
        }
    }
}
