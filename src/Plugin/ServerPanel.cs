using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace RetubedCoop
{
    // The server's few settings in the game window, for the mouse. Without a headset nothing else can be pressed there.
    internal sealed class ServerPanel : IDisposable
    {
        private const float Wide = 400, Row = 34, Gap = 8;
        internal sealed class Line
        {
            internal string Key;
            internal Func<string> Text;
            internal Action Press;
            internal float Height = Row;
            internal RectTransform Place;
            internal Image Back;
            internal TextMeshProUGUI Label;
        }
        private readonly GameObject root;
        private readonly RectTransform board;
        private readonly List<Line> lines = new List<Line>();
        private readonly Func<string, string> typed;
        private readonly Action<string, string> type;
        private Keyboard keys;
        // The line that takes the keyboard.
        internal string Typed { get; private set; }
        internal bool Typing => Typed != null;
        internal bool Shown => root && root.activeInHierarchy && lines.Any(l => l.Label && l.Label.text != "");

        internal ServerPanel(Func<string, string> typed, Action<string, string> type)
        {
            this.typed = typed;
            this.type = type;
            root = new GameObject("Co-op server window", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            UnityEngine.Object.DontDestroyOnLoad(root);
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30000;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 1;
            board = Box(root.transform, new Color(.06f, .08f, .1f, .94f)).rectTransform;
            board.anchoredPosition = new Vector2(16, -16);
        }

        private static Image Box(Transform parent, Color color)
        {
            var made = new GameObject("Box", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            made.transform.SetParent(parent, false);
            made.color = color;
            var place = made.rectTransform;
            place.anchorMin = place.anchorMax = place.pivot = new Vector2(0, 1);
            return made;
        }

        internal void Add(string key, Func<string> text, Action press = null, float height = Row)
        {
            var line = new Line { Key = key, Text = text, Press = press, Height = height, Back = Box(board, default) };
            line.Place = line.Back.rectTransform;
            line.Back.enabled = press != null;
            var label = line.Label = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            label.transform.SetParent(line.Place, false);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = new Vector2(press != null ? 10 : 2, 0);
            label.rectTransform.offsetMax = new Vector2(-6, 0);
            label.fontSize = 17;
            label.richText = false;
            label.alignment = press != null ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.TopLeft;
            lines.Add(line);
        }

        // For trials.
        internal static bool AnyFocus;
        internal Vector2 At(string key) { var place = lines.First(l => l.Key == key).Place; return place.TransformPoint(place.rect.center); }

        internal void Press(string key)
        {
            var line = lines.First(l => l.Key == key);
            Typed = (key == "name" || key == "about") && Typed != key ? key : null;
            line.Press?.Invoke();
        }

        internal void Update(bool shown)
        {
            if (root.activeSelf != shown) root.SetActive(shown);
            if (!shown) { Typed = null; Listen(null); return; }
            var mouse = Mouse.current;
            Vector2 at = mouse != null ? mouse.position.ReadValue() : new Vector2(-1, -1);
            string hit = null;
            float down = Gap;
            foreach (var line in lines)
            {
                string text = line.Text();
                bool here = text != null;
                if (line.Place.gameObject.activeSelf != here) line.Place.gameObject.SetActive(here);
                if (!here) continue;
                line.Place.sizeDelta = new Vector2(Wide - 2 * Gap, line.Height);
                line.Place.anchoredPosition = new Vector2(Gap, -down);
                down += line.Height + Gap;
                if (line.Label.text != text) line.Label.text = text;
                if (line.Press == null) continue;
                bool over = RectTransformUtility.RectangleContainsScreenPoint(line.Place, at, null);
                line.Back.color = over ? new Color(.25f, .45f, .55f) : new Color(.16f, .24f, .3f);
                if (over) hit = line.Key;
            }
            board.sizeDelta = new Vector2(Wide, down);
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && (Application.isFocused || AnyFocus))
            {
                if (hit != null) Press(hit);
                else Typed = null;
            }
            Listen(Typing ? Keyboard.current : null);
        }

        private void Listen(Keyboard next)
        {
            if (keys == next) return;
            if (keys != null) keys.onTextInput -= Letter;
            keys = next;
            if (keys != null) keys.onTextInput += Letter;
        }

        internal void Letter(char c)
        {
            if (Typed == null) return;
            string text = typed(Typed);
            bool about = Typed == "about";
            if (c == '\b') { if (text.Length > 0) type(Typed, text.Substring(0, text.Length - 1)); }
            else if (c == '\r' || c == '\n') Typed = null;
            else if (about ? RoomAbout.Allowed(c) && text.Length < RoomAbout.Max : PlayerName.Allowed(c) && text.Length < PlayerName.Max) type(Typed, text + c);
        }

        public void Dispose()
        {
            Listen(null);
            if (root) UnityEngine.Object.Destroy(root);
        }
    }
}
