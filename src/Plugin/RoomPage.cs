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
        private TMP_Text title, note, back, more, again;
        private RoomBrowser.Room picked;
        private int first;
        internal IReadOnlyList<RoomBrowser.Room> Rooms;
        internal string Note = "";
        internal bool Busy;
        internal Action Refresh;

        internal RoomBrowser.Room Take() { var room = picked; picked = null; return room; }

        private static bool Joins(RoomBrowser.Room room) => room != null && room.Compatible && room.Players <= PoseSession.MaxPeers;

        protected override void Fill(ReactiveButton button, TextMeshProUGUI text, Transform canvas)
        {
            title = Label(text, canvas, "Rooms", 0, 38.5f, 88, 8, 6, TextAlignmentOptions.Center);
            note = Label(text, canvas, "", 0, 30, 88, 9, 4, TextAlignmentOptions.Center);
            for (int i = 0; i < Rows; i++)
            {
                int row = i;
                rows[i] = Press(button, canvas, "room" + i, 0, 19 - i * 12.5f, 86, 11.5f, () => { if (!Busy && Joins(shown[row])) picked = shown[row]; });
                rows[i].fontSizeMax = 4.4f;
            }
            back = Press(button, canvas, "back", -29, -33, 27, 8, () => first -= Rows);
            again = Press(button, canvas, "refresh", 0, -33, 27, 8, () => Refresh?.Invoke());
            more = Press(button, canvas, "more", 29, -33, 27, 8, () => first += Rows);
            back.text = "Back";
            again.text = "Refresh";
            more.text = "More";
        }

        private static void Set(TMP_Text label, ReactiveButton button, bool on) { if (button.gameObject.activeSelf != on) button.gameObject.SetActive(on); }

        internal override void Draw()
        {
            int count = Rooms?.Count ?? 0;
            first = Mathf.Clamp(first, 0, Mathf.Max(0, (count - 1) / Rows * Rows));
            Show(title, count > Rows ? $"Rooms, page {first / Rows + 1} of {(count + Rows - 1) / Rows}" : "Rooms");
            Show(note, Note);
            for (int i = 0; i < Rows; i++)
            {
                var room = shown[i] = first + i < count ? Rooms[first + i] : null;
                Set(rows[i], Buttons["room" + i], room != null);
                if (room == null) continue;
                string about = !room.Compatible ? "Other version" : $"{(room.Friend ? "Friend, " : "")}{room.Players} of 4{(string.IsNullOrEmpty(room.Place) ? "" : ", " + room.Place)}{(Joins(room) ? "" : ", full")}";
                // Other people choose these names.
                Show(rows[i], $"<noparse>{room.Name?.Replace("<", "").Replace(">", "")}</noparse>\n<size=75%>{about}</size>");
            }
            Set(back, Buttons["back"], first > 0);
            Set(more, Buttons["more"], first + Rows < count);
        }
    }
}
