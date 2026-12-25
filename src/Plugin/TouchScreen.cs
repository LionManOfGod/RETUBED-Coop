using System;
using System.Collections.Generic;
using Footlong;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RetubedCoop
{
    // A screen in the Hub whose buttons are touched with a fingertip and the trigger. It is drawn
    // anew when what it shows has changed.
    internal abstract class TouchScreen
    {
        protected readonly RectTransform root;
        private readonly List<(string Name, Image Box, Action Do, Color Color)> buttons = new List<(string, Image, Action, Color)>();
        private bool leftPressed = true, rightPressed = true;
        private string drawn;

        protected TouchScreen(string name, float width, float height, Transform parent)
        {
            root = HubStyle.Screen(name);
            root.sizeDelta = new Vector2(width, height);
            root.SetParent(parent, false);
        }

        internal Transform Panel => root;

        // Everything the drawing depends on.
        protected abstract string State();
        protected abstract void Draw();

        protected void Refresh()
        {
            string state = State();
            if (state == drawn) return;
            drawn = state;
            buttons.Clear();
            for (int i = root.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(root.GetChild(i).gameObject);
            Draw();
        }

        protected TextMeshProUGUI Text(float x, float y, float w, float h, string text, float size, Color color, TextAlignmentOptions align = TextAlignmentOptions.Left, bool bold = false)
        {
            var label = HubStyle.Label(root, x, y, w, h, text, size, color, bold, align);
            label.enableAutoSizing = true;
            label.fontSizeMin = 12;
            label.fontSizeMax = size;
            return label;
        }

        // Without something to do, it is drawn gray.
        protected void Button(string name, float x, float y, float w, float h, float size, Action press, bool lit = false)
        {
            var color = press == null ? HubStyle.Off : lit ? HubStyle.Go : HubStyle.Row;
            var box = HubStyle.Box(root, name, x, y, w, h, color);
            var label = HubStyle.Label(box.transform, 0, 0, w - 12, h - 6, name, size, press == null ? Color.gray : Color.white);
            label.enableAutoSizing = true;
            label.fontSizeMin = 12;
            label.fontSizeMax = size;
            if (press != null) buttons.Add((name, box, press, color));
        }

        protected void Touch(Player player)
        {
            var left = Touch(player.LeftInteractionHand, ref leftPressed);
            var right = Touch(player.RightInteractionHand, ref rightPressed);
            (left ?? right)?.Invoke();
        }

        private Action Touch(InteractionHand hand, ref bool pressed)
        {
            var tip = hand ? hand.ControllerRefTransform(InteractionHand.ReferenceTransform.Tip) : null;
            if (!tip) return null;
            bool trigger = hand.TriggerInputRaw, click = trigger && !pressed && !hand.IsHoldingSomething;
            pressed = trigger;
            foreach (var (_, box, press, color) in buttons)
            {
                if (!box) continue;
                var p = box.rectTransform.InverseTransformPoint(tip.position);
                bool on = Mathf.Abs(p.z) < 48 && box.rectTransform.rect.Contains(p);
                box.color = on ? HubStyle.Hover : color;
                if (on && click) return press;
            }
            return null;
        }

        internal bool TrialPress(string name)
        {
            int at = buttons.FindIndex(b => b.Name == name);
            if (at < 0) return false;
            buttons[at].Do();
            return true;
        }

        internal void Dispose() { if (root) UnityEngine.Object.Destroy(root.gameObject); }
    }
}
