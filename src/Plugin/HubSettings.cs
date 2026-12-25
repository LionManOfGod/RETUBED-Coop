using System;
using System.Collections.Generic;
using Footlong;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RetubedCoop
{
    // The co-op settings beside the multiplayer screen in the Hub, and what other
    // players kept of this player's things.
    internal sealed class HubSettings : IDisposable
    {
        internal const int ShareItems = 0, ShareGear = 1, FriendlyFire = 2, GetBack = 3, Back = 4, Newer = 5, Older = 6, FirstItem = 7, Rows = 4;
        private const float Gap = 14;
        private readonly RectTransform root;
        private readonly Image[] buttons = new Image[FirstItem + Rows];
        private readonly GameObject[] checks = new GameObject[3];
        private readonly TextMeshProUGUI[] notes = new TextMeshProUGUI[3], names = new TextMeshProUGUI[Rows], from = new TextMeshProUGUI[Rows];
        private readonly TextMeshProUGUI title, count, hint, scope;
        private int page;
        private bool list, leftPressed = true, rightPressed = true;

        internal bool Items, Gear, Fire, FireLocked;
        internal IReadOnlyList<TakenItems.Entry> Taken = Array.Empty<TakenItems.Entry>();
        internal bool List => list;
        internal Transform Panel => root;
        internal bool Visible => root;
        internal string Message;
        internal TakenItems.Entry At(int action)
        {
            int index = Taken.Count - 1 - (page * Rows + action - FirstItem); // The latest first.
            return action >= FirstItem && index >= 0 && index < Taken.Count ? Taken[index] : null;
        }

        internal HubSettings(Transform station)
        {
            root = HubStyle.Screen("Co-op settings");
            // On the left of the multiplayer screen, turned a little towards whoever stands there.
            float half = 240 * root.localScale.x;
            root.rotation = station.rotation * Quaternion.Euler(0, -16, 0);
            root.position = station.position - station.right * (half + Gap * root.localScale.x) - root.right * half;
            title = HubStyle.Label(root, 6, 226, 430, 56, "", 38, Color.white, false, TextAlignmentOptions.Left);
            Switch(ShareItems, 138, "Share my items");
            Switch(ShareGear, 24, "Share holsters and backpack");
            Switch(FriendlyFire, -90, "Friendly fire");
            Button(GetBack, 0, -222, 448, 62, out count);
            scope = HubStyle.Label(root, 0, -167, 440, 34, "Sharing can only be turned off in the Hub. In a run it is always on.", 17, HubStyle.Soft);
            for (int i = 0; i < Rows; i++)
            {
                Button(FirstItem + i, 0, 150 - i * 78, 448, 70, out names[i]);
                names[i].alignment = TextAlignmentOptions.Left;
                names[i].rectTransform.sizeDelta = new Vector2(290, 36);
                names[i].rectTransform.anchoredPosition = new Vector2(-60, 11);
                from[i] = HubStyle.Label(buttons[FirstItem + i].transform, -60, -18, 290, 26, "", 18, HubStyle.Soft, false, TextAlignmentOptions.Left);
                HubStyle.Label(buttons[FirstItem + i].transform, 152, 0, 120, 60, "Take back", 23, new Color(.45f, .75f, 1));
            }
            hint = HubStyle.Label(root, 0, -156, 440, 44, "", 19, HubStyle.Soft);
            Button(Back, -151, -216, 146, 68, out var back);
            Button(Newer, 0, -216, 146, 68, out var newer);
            Button(Older, 151, -216, 146, 68, out var older);
            back.text = "Back";
            newer.text = "Newer";
            older.text = "Older";
            Draw();
        }

        private void Button(int index, float x, float y, float w, float h, out TextMeshProUGUI label)
        {
            buttons[index] = HubStyle.Box(root, "Button " + index, x, y, w, h, HubStyle.Row);
            label = HubStyle.Label(buttons[index].transform, 0, 0, w - 16, h - 8, "", 26, Color.white);
            label.enableAutoSizing = true;
            label.fontSizeMin = 14;
            label.fontSizeMax = 26;
        }

        // The same box and blue tick as Repopulation and Weather on the facility's screen.
        private void Switch(int index, float y, string name)
        {
            buttons[index] = HubStyle.Box(root, name, 0, y, 448, 106, HubStyle.Row);
            var row = buttons[index].transform;
            HubStyle.Label(row, 36, 28, 356, 40, name, 29, Color.white, false, TextAlignmentOptions.Left);
            notes[index] = HubStyle.Label(row, 36, -19, 356, 52, "", 19, HubStyle.Soft, false, TextAlignmentOptions.TopLeft);
            HubStyle.Box(row, "Box", -184, 0, 54, 54, HubStyle.Frame, HubStyle.Outline);
            var tick = HubStyle.Box(row, "Tick", -184, 0, 36, 36, HubStyle.Accent, HubStyle.Check);
            if (HubStyle.Check) { tick.type = Image.Type.Simple; tick.preserveAspect = true; }
            checks[index] = tick.gameObject;
        }

        private bool Enabled(int index) => index != FriendlyFire || !FireLocked;

        private void Draw()
        {
            int pages = System.Math.Max(1, (Taken.Count + Rows - 1) / Rows);
            page = System.Math.Min(page, pages - 1);
            if (Taken.Count == 0) list = false;
            title.text = list ? "Get back" : "Co-op settings";
            checks[ShareItems].SetActive(Items);
            checks[ShareGear].SetActive(Gear);
            checks[FriendlyFire].SetActive(Fire);
            notes[ShareItems].text = Items ? "Others can use and keep what you put down." : "What you put down stays yours.";
            notes[ShareGear].text = Gear ? "Others can take things off you." : "Nobody can take things off you.";
            notes[FriendlyFire].text = FireLocked ? "The host decides this." : Fire ? "Players can hurt each other." : "Teammates cannot hurt each other.";
            count.text = $"Get back   ({Taken.Count})";
            hint.text = Message ?? "Others kept these. You can have them again.";
            hint.gameObject.SetActive(list);
            scope.gameObject.SetActive(!list);
            for (int i = 0; i < buttons.Length; i++)
            {
                var entry = At(i);
                buttons[i].gameObject.SetActive(i < GetBack ? !list : i == GetBack ? !list && Taken.Count != 0 : list && (i == Back || (i == Newer ? page > 0 : i == Older ? page < pages - 1 : entry != null)));
                buttons[i].color = Enabled(i) ? HubStyle.Row : HubStyle.Off;
                if (i < FirstItem || entry == null) continue;
                names[i - FirstItem].text = entry.Name;
                from[i - FirstItem].text = entry.With;
            }
        }

        // What was pressed, or -1. Turning pages is done here.
        internal int Input(Player player, int simulate = -1)
        {
            Draw();
            int result = -1;
            if (simulate >= 0) { if (buttons[simulate].gameObject.activeSelf && Enabled(simulate)) result = Press(simulate); }
            else
            {
                int left = Touch(player.LeftInteractionHand, ref leftPressed), right = Touch(player.RightInteractionHand, ref rightPressed);
                if (left >= 0 || right >= 0) result = Press(left >= 0 ? left : right);
            }
            return result;
        }

        private int Touch(InteractionHand hand, ref bool pressed)
        {
            var tip = hand ? hand.ControllerRefTransform(InteractionHand.ReferenceTransform.Tip) : null;
            if (!tip) return -1;
            bool trigger = hand.TriggerInputRaw, click = trigger && !pressed && !hand.IsHoldingSomething;
            pressed = trigger;
            for (int i = 0; i < buttons.Length; i++)
            {
                if (!buttons[i].gameObject.activeSelf || !Enabled(i)) continue;
                var p = buttons[i].rectTransform.InverseTransformPoint(tip.position);
                if (Mathf.Abs(p.z) > 48 || !buttons[i].rectTransform.rect.Contains(p)) continue;
                buttons[i].color = HubStyle.Hover;
                return click ? i : -1;
            }
            return -1;
        }

        private int Press(int index)
        {
            if (index is GetBack or Back) { list = index == GetBack; page = 0; Message = null; }
            else if (index == Newer) page--;
            else if (index == Older) page++;
            else return index;
            Draw();
            return -1;
        }

        public void Dispose() { if (root) UnityEngine.Object.Destroy(root.gameObject); }
    }
}
