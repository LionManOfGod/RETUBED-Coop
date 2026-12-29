using System;
using System.Collections.Generic;
using Footlong.SharedUI;
using TMPro;
using UnityEngine;

namespace RetubedCoop
{
    // The Co-op tab without a room: the open rooms, as on the Hub's screen. Press one to join it.
    internal sealed class RoomPage : WristTab
    {
        private const int Rows = 4;
        private readonly TMP_Text[] rows = new TMP_Text[Rows];
        private readonly RoomBrowser.Room[] shown = new RoomBrowser.Room[Rows];
        private TMP_Text title, note, back, more, again, about, version, join, clothes, host;
        // The ways to host from here, and what the others get to read.
        internal (int Action, string Text)[] Kinds;
        internal string Description = "";
        private bool hosting;
        private int chosen = -1;
        // Whether other players' own clothes show without asking.
        internal BepInEx.Configuration.ConfigEntry<bool> AutoClothes;
        // The room whose page is open.
        private RoomBrowser.Room opened;
        private RoomBrowser.Room picked;
        private int first;
        internal IReadOnlyList<RoomBrowser.Room> Rooms;
        internal string Note = "";
        internal bool Busy;
        internal Action Refresh;

        // Shown in place of the rooms: mods that a server asked for.
        internal sealed class Mods
        {
            internal IReadOnlyList<(string Name, string About)> Lines = new (string, string)[0];
            internal string Yes = "", No = "";
            internal Action Accept, Refuse;
        }
        internal Mods Offer;
        private int firstMod;

        internal int TakeHost() { int action = chosen; chosen = -1; return action; }
        internal RoomBrowser.Room Take() { var room = picked; picked = null; return room; }

        private static string Plain(string text) => $"<noparse>{text?.Replace("<", "").Replace(">", "")}</noparse>";

        protected override void Fill(ReactiveButton button, TextMeshProUGUI text, Transform canvas)
        {
            title = Label(text, canvas, "Rooms", 0, 38.5f, 88, 8, 6, TextAlignmentOptions.Center);
            version = Label(text, canvas, "v" + RoomBrowser.OwnVersion, 33, 41, 22, 5, 3.2f, TextAlignmentOptions.Right);
            note = Label(text, canvas, "", 0, 30, 88, 9, 4, TextAlignmentOptions.Center);
            for (int i = 0; i < Rows; i++)
            {
                int row = i;
                rows[i] = Press(button, canvas, "room" + i, 0, 19 - i * 12.5f, 86, 11.5f, () =>
                {
                    if (Offer != null || opened != null) return;
                    if (!hosting) opened = shown[row];
                    else if (!Busy && Kinds != null && row < Kinds.Length) { chosen = Kinds[row].Action; hosting = false; }
                });
                rows[i].fontSizeMax = 4.4f;
            }
            about = Label(text, canvas, "", 0, -1, 82, 48, 5.2f, TextAlignmentOptions.TopLeft);
            about.textWrappingMode = TextWrappingModes.Normal;
            about.enableAutoSizing = true;
            about.fontSizeMin = 3;
            about.fontSizeMax = 5.2f;
            Press(button, canvas, "close", 39, 39, 9, 8, () => { opened = null; hosting = false; }).text = "X";
            join = Press(button, canvas, "join", 0, -33, 86, 9, () => { if (Offer == null && !Busy && opened?.Joinable == true && Listed(opened) != null) picked = opened; });
            clothes = Press(button, canvas, "clothes", 15, -41.8f, 56, 6.5f, () => { if (AutoClothes != null) AutoClothes.Value = !AutoClothes.Value; });
            clothes.fontSizeMax = 4;
            host = Press(button, canvas, "host", -29, -41.8f, 28, 6.5f, () => { if (Offer == null && !Busy && Kinds != null) hosting = true; });
            host.fontSizeMax = 4.6f;
            host.text = "Host a room";
            back = Press(button, canvas, "back", -29, -33, 27, 8, () => { if (Offer != null) Offer.Refuse?.Invoke(); else first -= Rows; });
            again = Press(button, canvas, "refresh", 0, -33, 27, 8, () => { if (Offer != null) firstMod += Rows; else Refresh?.Invoke(); });
            more = Press(button, canvas, "more", 29, -33, 27, 8, () => { if (Offer != null) Offer.Accept?.Invoke(); else first += Rows; });
        }

        private static void Set(TMP_Text label, ReactiveButton button, bool on) { if (button.gameObject.activeSelf != on) button.gameObject.SetActive(on); }

        private RoomBrowser.Room Listed(RoomBrowser.Room room)
        {
            if (Rooms != null) foreach (var each in Rooms) if (room.Same(each)) return each;
            return null;
        }

        private static string Facts(RoomBrowser.Room room) => !room.Compatible ? (room.Other ?? "Other version") + ", " + room.Runs :
            $"{(room.Friend ? "Friend, " : "")}{room.Count}{(room.Where == "" ? "" : ", " + room.Where)}{(room.Joinable ? "" : ", full")}, {room.Runs}";

        internal override void Draw()
        {
            opened = Offer != null || opened == null ? null : Listed(opened) ?? opened;
            bool detail = opened != null;
            if (detail || Offer != null || Kinds == null) hosting = false;
            Set(host, Buttons["host"], !detail && !hosting && Offer == null && Kinds != null && !Busy);
            Set(about, Buttons["join"], detail);
            Set(about, Buttons["close"], detail || hosting);
            Set(clothes, Buttons["clothes"], !detail && !hosting && Offer == null && AutoClothes != null);
            if (AutoClothes != null) Show(clothes, "Auto approve custom outfits: " + (AutoClothes.Value ? "on" : "off"));
            Show(about, hosting ? "" : !detail ? "" : opened.About == "" ? "The host wrote no description." : Plain(opened.About));
            Show(version, detail || hosting ? "" : "v" + RoomBrowser.OwnVersion);
            if (Offer != null) { DrawMods(); return; }
            if (detail)
            {
                bool gone = Listed(opened) == null;
                Show(title, Plain(opened.Name));
                Show(note, Busy ? Note : gone ? "This room is gone." : Facts(opened));
                Show(join, !gone && opened.Joinable ? "Join" : "Cannot join");
                foreach (string other in new[] { "room0", "room1", "room2", "room3", "back", "refresh", "more" }) Set(about, Buttons[other], false);
                return;
            }
            if (hosting)
            {
                Show(title, "Host a room");
                Show(note, Description == "" ? "Your room has no description. You can write one on the Hub's screen." : "Description: " + Plain(RoomAbout.Preview(Description, 70)));
                for (int i = 0; i < Rows; i++)
                {
                    shown[i] = null;
                    Set(rows[i], Buttons["room" + i], i < Kinds.Length);
                    if (i < Kinds.Length) Show(rows[i], Kinds[i].Text);
                }
                foreach (string other in new[] { "back", "refresh", "more" }) Set(about, Buttons[other], false);
                return;
            }
            Show(back, "Back");
            Show(again, "Refresh");
            Show(more, "More");
            Set(again, Buttons["refresh"], true);
            int count = Rooms?.Count ?? 0;
            first = Mathf.Clamp(first, 0, Mathf.Max(0, (count - 1) / Rows * Rows));
            Show(title, count > Rows ? $"Rooms, page {first / Rows + 1} of {(count + Rows - 1) / Rows}" : "Rooms");
            Show(note, Note);
            for (int i = 0; i < Rows; i++)
            {
                var room = shown[i] = first + i < count ? Rooms[first + i] : null;
                Set(rows[i], Buttons["room" + i], room != null);
                if (room == null) continue;
                // Other people choose these names.
                Show(rows[i], $"{Plain(room.Name)}\n<size=75%>{Facts(room)}{(room.About == "" ? "" : "\n" + Plain(RoomAbout.Preview(room.About, 50)))}</size>");
            }
            Set(back, Buttons["back"], first > 0);
            Set(more, Buttons["more"], first + Rows < count);
        }

        private void DrawMods()
        {
            int count = Offer.Lines.Count;
            if (firstMod >= count) firstMod = 0;
            Show(title, count > Rows ? $"Mods, {firstMod + 1} to {Mathf.Min(firstMod + Rows, count)} of {count}" : "Mods for the server");
            Show(note, Note);
            for (int i = 0; i < Rows; i++)
            {
                shown[i] = null;
                bool on = firstMod + i < count;
                Set(rows[i], Buttons["room" + i], on);
                if (on) Show(rows[i], $"<noparse>{Offer.Lines[firstMod + i].Name}</noparse>\n<size=75%><noparse>{Offer.Lines[firstMod + i].About}</noparse></size>");
            }
            Show(back, Offer.No);
            Show(again, "More");
            Show(more, Offer.Yes);
            Set(back, Buttons["back"], Offer.No != "");
            Set(again, Buttons["refresh"], count > Rows);
            Set(more, Buttons["more"], Offer.Yes != "");
        }
    }
}
