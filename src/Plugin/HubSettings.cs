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
        internal const int FriendlyFire = 0, GetBack = 1, Back = 2, Newer = 3, Older = 4, FirstItem = 5, Rows = 4;
        private const float Gap = 14;
        private readonly RectTransform root;
        private readonly Image[] buttons = new Image[FirstItem + Rows];
        private GameObject check;
        private TextMeshProUGUI note;
        private readonly TextMeshProUGUI[] names = new TextMeshProUGUI[Rows], from = new TextMeshProUGUI[Rows];
        private readonly TextMeshProUGUI title, count, hint, scope;
        private int page;
        private bool list;
        private readonly ScreenPointer pointer;

        internal bool Fire, FireLocked;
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
            pointer = ScreenPointer.On(root);
            // On the left of the multiplayer screen, turned a little towards whoever stands there.
            float half = 240 * root.localScale.x;
            root.rotation = station.rotation * Quaternion.Euler(0, -16, 0);
            root.position = station.position - station.right * (half + Gap * root.localScale.x) - root.right * half;
            title = HubStyle.Label(root, 6, 236, 430, 50, "", 34, Color.white, false, TextAlignmentOptions.Left);
            scope = HubStyle.Label(root, 0, 60, 440, 30, "Who may use your things? Choose beside your vendo.", 19, HubStyle.Soft, false, TextAlignmentOptions.Left);
            Switch(-4, "Friendly fire");
            Button(GetBack, 0, -78, 448, 50, out count);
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
            for (int i = 0; i < buttons.Length; i++) pointer.Add(buttons[i], i);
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
        private void Switch(float y, string name)
        {
            buttons[FriendlyFire] = HubStyle.Box(root, name, 0, y, 448, 70, HubStyle.Row);
            var row = buttons[FriendlyFire].transform;
            HubStyle.Label(row, 30, 13, 356, 34, name, 25, Color.white, false, TextAlignmentOptions.Left);
            note = HubStyle.Label(row, 30, -15, 356, 28, "", 18, HubStyle.Soft, false, TextAlignmentOptions.Left);
            HubStyle.Box(row, "Box", -190, 0, 48, 48, HubStyle.Frame, HubStyle.Outline);
            var tick = HubStyle.Box(row, "Tick", -190, 0, 32, 32, HubStyle.Accent, HubStyle.Check);
            if (HubStyle.Check) { tick.type = Image.Type.Simple; tick.preserveAspect = true; }
            check = tick.gameObject;
        }

        private bool Enabled(int index) => index != FriendlyFire || !FireLocked;

        private void Draw()
        {
            int pages = System.Math.Max(1, (Taken.Count + Rows - 1) / Rows);
            page = System.Math.Min(page, pages - 1);
            if (Taken.Count == 0) list = false;
            title.text = list ? "Get back" : "Co-op settings";
            check.SetActive(Fire);
            root.sizeDelta = new Vector2(480, list ? 540 : 270);
            title.rectTransform.anchoredPosition = new Vector2(6, list ? 236 : 100);
            note.text = FireLocked ? "The host decides this." : Fire ? "Players can hurt each other." : "Teammates cannot hurt each other.";
            count.text = $"Get back   ({Taken.Count})";
            hint.text = Message ?? "Others kept these. Take them back, and they lose them.";
            hint.gameObject.SetActive(list);
            scope.gameObject.SetActive(!list);
            for (int i = 0; i < buttons.Length; i++)
            {
                var entry = At(i);
                buttons[i].gameObject.SetActive(i < GetBack ? !list : i == GetBack ? !list && Taken.Count != 0 : list && (i == Back || (i == Newer ? page > 0 : i == Older ? page < pages - 1 : entry != null)));
                buttons[i].color = !Enabled(i) ? HubStyle.Off : pointer.Over(i) ? HubStyle.Hover : HubStyle.Row;
                if (i < FirstItem || entry == null) continue;
                names[i - FirstItem].text = entry.Name;
                from[i - FirstItem].text = entry.With;
            }
        }

        // What was pressed, or -1. Turning pages is done here.
        internal int Input(int simulate = -1)
        {
            Draw();
            if (simulate >= 0 && buttons[simulate].gameObject.activeSelf && !ScreenPointer.TrialClick(buttons[simulate])) throw new InvalidOperationException("The ray missed the co-op settings.");
            int press = pointer.Take();
            return press >= 0 && buttons[press].gameObject.activeSelf && Enabled(press) ? Press(press) : -1;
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
