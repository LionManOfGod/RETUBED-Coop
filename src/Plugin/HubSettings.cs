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
        internal const int FriendlyFire = 15, GetBack = 16, Back = 17, Newer = 18, Older = 19, FirstItem = 20, Rows = 4; // First three choices for each of the five uses.
        private static readonly string[] Uses = { "My stash", "What I put down", "My upgrades", "My spawner", "My holsters" }, Choices = { "No one", "Friends", "Anyone" };
        private const float Gap = 14;
        private readonly RectTransform root;
        private readonly Image[] buttons = new Image[FirstItem + Rows];
        private readonly GameObject[] uses = new GameObject[Sharing.Uses];
        private GameObject check;
        private TextMeshProUGUI note;
        private readonly TextMeshProUGUI[] names = new TextMeshProUGUI[Rows], from = new TextMeshProUGUI[Rows];
        private readonly TextMeshProUGUI title, count, hint, scope;
        private int page;
        private bool list, leftPressed = true, rightPressed = true;

        internal readonly Sharing.Who[] Allowed = new Sharing.Who[Sharing.Uses];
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
            // On the left of the multiplayer screen, turned a little towards whoever stands there.
            float half = 240 * root.localScale.x;
            root.rotation = station.rotation * Quaternion.Euler(0, -16, 0);
            root.position = station.position - station.right * (half + Gap * root.localScale.x) - root.right * half;
            title = HubStyle.Label(root, 6, 236, 430, 50, "", 34, Color.white, false, TextAlignmentOptions.Left);
            scope = HubStyle.Label(root, 0, 197, 440, 30, "Who may use these in the Hub? In a run everybody shares.", 18, HubStyle.Soft, false, TextAlignmentOptions.Left);
            for (int use = 0; use < Sharing.Uses; use++)
            {
                float y = 151 - use * 62;
                var row = HubStyle.Box(root, Uses[use], 0, y, 448, 56, HubStyle.Off).transform;
                uses[use] = row.gameObject;
                HubStyle.Label(row, -134, 0, 164, 50, Uses[use], 23, Color.white, false, TextAlignmentOptions.Left);
                for (int choice = 0; choice < 3; choice++)
                {
                    Button(use * 3 + choice, -1 + choice * 90, y, 86, 46, out var label);
                    label.text = Choices[choice];
                    label.fontSizeMax = 20;
                }
            }
            Switch(-168, "Friendly fire");
            Button(GetBack, 0, -236, 448, 50, out count);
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
            foreach (var use in uses) use.SetActive(!list);
            note.text = FireLocked ? "The host decides this." : Fire ? "Players can hurt each other." : "Teammates cannot hurt each other.";
            count.text = $"Get back   ({Taken.Count})";
            hint.text = Message ?? "Others kept these. You can have them again.";
            hint.gameObject.SetActive(list);
            scope.gameObject.SetActive(!list);
            for (int i = 0; i < buttons.Length; i++)
            {
                var entry = At(i);
                buttons[i].gameObject.SetActive(i < GetBack ? !list : i == GetBack ? !list && Taken.Count != 0 : list && (i == Back || (i == Newer ? page > 0 : i == Older ? page < pages - 1 : entry != null)));
                buttons[i].color = !Enabled(i) ? HubStyle.Off : i < FriendlyFire && (int)Allowed[i / 3] == i % 3 ? HubStyle.Go : HubStyle.Row;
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
