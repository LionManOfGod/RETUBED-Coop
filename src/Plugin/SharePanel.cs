using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RetubedCoop
{
    // Beside each vendo: who may use this player's things. Everybody can read it, and only its owner can press it.
    internal sealed class SharePanel
    {
        private static readonly string[] Names = { "Open the stash", "Use dropped items", "Buy upgrades", "Use the spawner", "Take from holsters" }, Choices = { "No one", "Friends", "Anyone" };
        private const float Scale = .0011f, Lean = 15;
        private readonly RectTransform root;
        private readonly Image[] buttons = new Image[Sharing.Uses * 3];
        private readonly TextMeshProUGUI title, note;
        private readonly bool mine;
        private readonly ScreenPointer pointer;

        internal Transform Panel => root;
        // What it shows, for trials.
        internal int Shown { get; private set; } = -1;

        internal SharePanel(Transform parent, bool mine)
        {
            this.mine = mine;
            root = HubStyle.Screen("Sharing");
            root.SetParent(parent, false);
            // The ray only stops at what can be pressed.
            if (mine) pointer = ScreenPointer.On(root);
            root.localScale = Vector3.one * Scale;
            root.sizeDelta = new Vector2(480, 430);
            // The neighbours look at its back.
            var back = HubStyle.Box(root, "Back", 0, 0, 480, 430, HubStyle.Back).rectTransform;
            back.localPosition = new Vector3(0, 0, 12);
            back.localRotation = Quaternion.Euler(0, 180, 0);
            title = HubStyle.Label(root, 0, 180, 440, 46, "", 32, Color.white, true, TextAlignmentOptions.Left);
            title.enableAutoSizing = true;
            title.fontSizeMin = 18;
            title.fontSizeMax = 32;
            note = HubStyle.Label(root, 0, 145, 440, 28, "", 19, HubStyle.Soft, false, TextAlignmentOptions.Left);
            for (int use = 0; use < Sharing.Uses; use++)
            {
                float y = 95 - use * 66;
                HubStyle.Box(root, Names[use], 0, y, 448, 60, HubStyle.Off);
                HubStyle.Label(root, -130, y, 172, 50, Names[use], 22, Color.white, false, TextAlignmentOptions.Left);
                for (int choice = 0; choice < 3; choice++)
                {
                    var button = buttons[use * 3 + choice] = HubStyle.Box(root, Choices[choice], 3 + choice * 88, y, 84, 50, HubStyle.Row);
                    pointer?.Add(button, use * 3 + choice);
                    HubStyle.Label(button.transform, 0, 0, 80, 44, Choices[choice], 20, Color.white);
                }
            }
        }

        // On the side of the vendo without the stash, turned towards whoever stands there.
        internal void Put(int station)
        {
            HubLanding.Place(station, false, out var at, out var turn);
            Vector3 front = turn * Vector3.forward, side = Vector3.back;
            var way = Quaternion.AngleAxis(Lean, Vector3.Cross(front, side)) * front;
            var facing = Vector3.Cross(way, Vector3.up);
            if (facing.z < 0) facing = -facing;
            root.SetPositionAndRotation(at + side * 1.02f + front * .3f + way * (.5f * root.sizeDelta.x * Scale) + Vector3.up * 1.42f, Quaternion.LookRotation(-facing));
        }

        // Two bits for each use.
        internal static int Pack()
        {
            int packed = 0;
            for (int i = 0; i < Sharing.Uses; i++) packed |= (int)Sharing.Allowed[i] << i * 2;
            return packed;
        }

        internal void Show(string name, int packed)
        {
            Shown = packed;
            title.text = mine ? "Who may use my things?" : name;
            note.text = mine ? "Only you can change this. In a run everybody shares." : "Who may use this player's things. Only they can change it.";
            for (int i = 0; i < buttons.Length; i++)
                buttons[i].color = (packed >> i / 3 * 2 & 3) == i % 3 ? HubStyle.Go : pointer == null ? HubStyle.Off : pointer.Over(i) ? HubStyle.Hover : HubStyle.Row;
        }

        // Which button its owner pressed, or -1.
        internal int Input() => pointer?.Take() ?? -1;
        internal bool TrialClick(int button) => ScreenPointer.TrialClick(buttons[button]);
    }
}
