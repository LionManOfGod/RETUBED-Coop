using System;
using System.Collections.Generic;
using System.Linq;
using Footlong.SharedUI;
using TMPro;
using UnityEngine;

namespace RetubedCoop
{
    // The Co-op tab without a room: a second screen of the Hub's multiplayer menu. It shows the page that
    // the menu shows and presses the menu's own buttons, so that the two can never differ.
    internal sealed class RoomPage : WristTab
    {
        private const float Wide = .19f, High = .178f;
        private const int Rows = 4;
        private ReactiveButton source;
        private Transform canvas;
        private readonly Dictionary<int, TMP_Text> faces = new Dictionary<int, TMP_Text>();
        private readonly TMP_Text[] words = new TMP_Text[HubStation.Words];
        // For the mods that a server asked for, and away from the Hub.
        private readonly TMP_Text[] lines = new TMP_Text[Rows];
        private TMP_Text title, note, no, next, yes, clothes;
        internal BepInEx.Configuration.ConfigEntry<bool> AutoClothes;
        internal HubStation Station;
        internal string Note = "";

        // Shown in place of the menu: mods that a server asked for.
        internal sealed class Mods
        {
            internal IReadOnlyList<(string Name, string About)> Lines = new (string, string)[0];
            internal string Yes = "", No = "";
            internal Action Accept, Refuse;
        }
        internal Mods Offer;
        private int firstMod;

        internal static string Plain(string text) => $"<noparse>{text?.Replace("<", "").Replace(">", "")}</noparse>";
        private static string Key(int index) => "hub" + index;

        protected override void Fill(ReactiveButton button, TextMeshProUGUI text, Transform canvas)
        {
            source = button;
            this.canvas = canvas;
            faces.Clear();
            for (int i = 0; i < words.Length; i++)
            {
                var label = words[i] = Label(text, canvas, "", 0, 0, 10, 5, 5, TextAlignmentOptions.Center);
                label.enableAutoSizing = true;
                label.fontSizeMin = 2.6f;
                label.textWrappingMode = TextWrappingModes.Normal;
            }
            title = Label(text, canvas, "", 0, 38.5f, 88, 8, 6, TextAlignmentOptions.Center);
            note = Label(text, canvas, "", 0, 30, 88, 9, 4, TextAlignmentOptions.Center);
            for (int i = 0; i < Rows; i++)
            {
                lines[i] = Press(button, canvas, "mod" + i, 0, 19 - i * 12.5f, 86, 11.5f, () => { });
                lines[i].fontSizeMax = 4.4f;
            }
            no = Press(button, canvas, "no", -29, -33, 27, 8, () => Offer?.Refuse?.Invoke());
            next = Press(button, canvas, "next", 0, -33, 27, 8, () => firstMod += Rows);
            yes = Press(button, canvas, "yes", 29, -33, 27, 8, () => Offer?.Accept?.Invoke());
            clothes = Press(button, canvas, "clothes", 0, -33, 86, 8, () => { if (AutoClothes != null) AutoClothes.Value = !AutoClothes.Value; });
        }

        private void Set(string key, bool on) { var thing = Buttons[key].gameObject; if (thing.activeSelf != on) thing.SetActive(on); }
        private static void Set(TMP_Text label, bool on) { if (label.gameObject.activeSelf != on) label.gameObject.SetActive(on); }

        internal override void Draw()
        {
            bool hub = Offer == null && Station != null && Station.Visible;
            Set(title, !hub);
            Set(note, !hub);
            if (!hub)
            {
                foreach (var word in words) Set(word, false);
                foreach (int index in faces.Keys) Set(Key(index), false);
            }
            if (Offer == null)
            {
                for (int i = 0; i < Rows; i++) Set("mod" + i, false);
                foreach (string key in new[] { "no", "next", "yes" }) Set(key, false);
            }
            Set("clothes", !hub && Offer == null && AutoClothes != null);
            if (hub) { Mirror(); return; }
            if (Offer != null) { DrawMods(); return; }
            Show(title, "Multiplayer");
            Show(note, Note);
            if (AutoClothes != null) Show(clothes, "Auto approve custom outfits: " + (AutoClothes.Value ? "on" : "off"));
        }

        private void Mirror()
        {
            for (int i = 0; i < words.Length; i++)
            {
                bool on = Station.Word(i, out string said, out var where, out float size, out var align, out bool soft);
                Set(words[i], on);
                if (!on) continue;
                Put(words[i].transform, where);
                words[i].fontSizeMax = Mathf.Max(3, size * High);
                words[i].alignment = align;
                Show(words[i], soft ? "<color=#B9BEC6>" + Plain(said) + "</color>" : Plain(said));
            }
            for (int i = 0; i < Station.Count; i++)
            {
                bool on = Station.Button(i, out string said, out string small, out bool usable, out bool stop, out bool go, out var where);
                if (!faces.TryGetValue(i, out var face))
                {
                    if (!on) continue;
                    int index = i;
                    face = faces[i] = Press(source, canvas, Key(i), 0, 0, 10, 8, () => Station?.Press(index));
                    face.margin = new Vector4(1.2f, 0, 1.2f, 0);
                    face.fontSizeMin = 2.2f;
                    face.fontSizeMax = 4.8f;
                }
                Set(Key(i), on);
                if (!on) continue;
                Put(Buttons[Key(i)].transform, where);
                // A room: its name and facts in one line, and what the host wrote below.
                var notes = small.Split('\n');
                string shown = small == "" ? Plain(said) : notes.Length == 1 ? $"{Plain(said)}\n<size=80%>{Plain(small)}</size>" : $"{Plain(said)}   <size=75%>{Plain(notes[0])}\n{string.Join(" ", notes.Skip(1).Select(Plain))}</size>";
                Show(face, !usable ? "<color=#808080>" + shown + "</color>" : stop ? "<color=#FF9A5C>" + shown + "</color>" : go ? "<color=#5CF08A>" + shown + "</color>" : shown);
            }
        }

        private static void Put(Transform item, Rect hub)
        {
            var rect = (RectTransform)item;
            var size = new Vector2(hub.width * Wide, hub.height * High);
            var at = new Vector3(hub.center.x * Wide, hub.center.y * High, -3);
            if (rect.sizeDelta != size) rect.sizeDelta = size;
            if (rect.localPosition != at) rect.localPosition = at;
        }

        // For trials: what this page shows differently from the menu, or null.
        internal string Differs()
        {
            for (int i = 0; i < Station.Count; i++)
            {
                bool on = Station.Button(i, out string said, out string small, out _, out _, out _, out _);
                bool here = faces.TryGetValue(i, out var face) && Buttons[Key(i)].gameObject.activeSelf;
                if (on != here) return $"button {i} \"{said}\" menu={on} wrist={here}";
                if (on && !face.text.Contains(Plain(said))) return $"button {i} says {face.text}, not {said}";
                if (on && small.Split('\n').Any(line => line != "" && !face.text.Contains(Plain(line)))) return $"button {i} says {face.text}, not {small}";
            }
            for (int i = 0; i < words.Length; i++)
            {
                bool on = Station.Word(i, out string said, out _, out _, out _, out _);
                if (on != words[i].gameObject.activeSelf || on && !words[i].text.Contains(Plain(said))) return $"text {i} says {words[i].text}, not {said}";
            }
            return null;
        }
        internal void Click(int index) => Buttons[Key(index)].DebugClick();

        private void DrawMods()
        {
            int count = Offer.Lines.Count;
            if (firstMod >= count) firstMod = 0;
            Show(title, count > Rows ? $"Mods, {firstMod + 1} to {Mathf.Min(firstMod + Rows, count)} of {count}" : "Mods for the server");
            Show(note, Note);
            for (int i = 0; i < Rows; i++)
            {
                bool on = firstMod + i < count;
                Set("mod" + i, on);
                if (on) Show(lines[i], $"<noparse>{Offer.Lines[firstMod + i].Name}</noparse>\n<size=75%><noparse>{Offer.Lines[firstMod + i].About}</noparse></size>");
            }
            Show(no, Offer.No);
            Show(next, "More");
            Show(yes, Offer.Yes);
            Set("no", Offer.No != "");
            Set("next", count > Rows);
            Set("yes", Offer.Yes != "");
        }
    }
}
