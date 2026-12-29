using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The station's second page: the outfits in the room and the ones this player saved, approved or hid.
    internal sealed partial class ClothesStation
    {
        internal const int ShowOutfits = 2, FirstRow = 10; // Three buttons a row: approve or hide, get or wear, delete.
        private const int Leave = 3, Next = 4, Switch = 5, Rows = 3;
        private readonly Dictionary<int, Image> keys = new Dictionary<int, Image>();
        private readonly RawImage[] small = new RawImage[Rows];
        private readonly TextMeshProUGUI[] about = new TextMeshProUGUI[Rows], approve = new TextMeshProUGUI[Rows], take = new TextMeshProUGUI[Rows];
        private readonly string[] row = new string[Rows], drawn = new string[Rows];
        private TextMeshProUGUI empty, auto, next;
        private int first;
        internal PoseSession Session;
        internal BepInEx.Configuration.ConfigEntry<bool> Auto;

        private void BuildOutfits()
        {
            HubStyle.Label(looking, 0, 280, Wide - 50, 54, "OUTFITS", 40, Color.white, true, TextAlignmentOptions.Left);
            for (int i = 0; i < Rows; i++)
            {
                float y = 180 - i * 142;
                small[i] = new GameObject("Picture", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
                small[i].rectTransform.SetParent(looking, false);
                small[i].rectTransform.sizeDelta = new Vector2(256, 114);
                small[i].rectTransform.anchoredPosition = new Vector2(-184, y);
                small[i].raycastTarget = false;
                about[i] = HubStyle.Label(looking, 34, y, 166, 120, "", 21, Color.white, false, TextAlignmentOptions.Left);
                about[i].textWrappingMode = TextWrappingModes.Normal;
                about[i].overflowMode = TextOverflowModes.Ellipsis;
                about[i].richText = false;
                Button(looking, "Approve", 216, y + 31, 192, 54, FirstRow + i * 3, out approve[i]);
                Button(looking, "Get", 181, y - 31, 122, 54, FirstRow + i * 3 + 1, out take[i]);
                Button(looking, "X", 281, y - 31, 62, 54, FirstRow + i * 3 + 2, out _);
            }
            empty = HubStyle.Label(looking, 0, 40, 560, 120, "No outfits yet. Outfits with pictures of their own show up here when somebody in your room wears one.", 26, HubStyle.Soft);
            empty.textWrappingMode = TextWrappingModes.Normal;
            Button(looking, "Back", -212, -258, 200, 76, Leave, out _);
            Button(looking, "Next", 0, -258, 200, 76, Next, out next);
            Button(looking, "Auto", 212, -258, 200, 76, Switch, out auto);
        }

        // Whom in the room wears it. The ones in the room come first, then the saved ones.
        private string Wearers(string id) => Session == null ? "" : string.Join(", ", Session.Tracks.Keys.Where(p => Clothes.IdOf(p) == id).Select(p => Session.NameOf(p) ?? "Another player"));
        private List<string> Ids()
        {
            var here = Session == null ? Enumerable.Empty<string>() : Session.Tracks.Keys.Select(Clothes.IdOf).Where(id => id != null);
            var known = Clothes.List.Entries.Where(e => e.Key != Clothes.OwnId).OrderByDescending(e => e.Value.At).Select(e => e.Key);
            return here.Concat(Clothes.Saved.OrderBy(id => id)).Concat(known).Distinct().ToList();
        }

        // True while this page shows.
        private bool UpdateOutfits(int pressed)
        {
            if (pressed == ShowOutfits || pressed == Leave)
            {
                making.gameObject.SetActive(pressed == Leave);
                looking.gameObject.SetActive(pressed == ShowOutfits);
                first = 0;
                pressed = -1;
            }
            if (!looking.gameObject.activeSelf) return false;
            if (pressed == Next) first += Rows;
            if (pressed == Switch && Auto != null) Auto.Value = !Auto.Value;
            if (pressed >= FirstRow && pressed < FirstRow + Rows * 3 && row[(pressed - FirstRow) / 3] is { } chosen) Press(chosen, (pressed - FirstRow) % 3);
            var ids = Ids();
            if (first >= ids.Count) first = 0;
            empty.enabled = ids.Count == 0;
            for (int i = 0; i < Rows; i++)
            {
                string id = row[i] = first + i < ids.Count ? ids[first + i] : null;
                if (id != drawn[i])
                {
                    if (small[i].texture) Object.Destroy(small[i].texture);
                    small[i].texture = id == null ? null : Clothes.Small(id);
                    drawn[i] = id;
                }
                small[i].enabled = small[i].texture;
                about[i].enabled = id != null;
                string wearers = id == null ? "" : Wearers(id);
                bool saved = id != null && Clothes.IsSaved(id), worn = id != null && Clothes.OwnId == id;
                Turn(FirstRow + i * 3, id != null);
                Turn(FirstRow + i * 3 + 1, id != null && (saved || wearers != "" && !worn));
                Turn(FirstRow + i * 3 + 2, id != null && wearers == "");
                if (id == null) continue;
                bool approved = Clothes.List.Approves(id);
                string from = Clothes.List.Entries.TryGetValue(id, out var entry) ? entry.From : "";
                Show(about[i], (wearers != "" ? wearers : from != "" ? "From " + from : "Outfit") + "\n" + OutfitList.Code(id) + "\n" + (worn ? "You wear it" : saved ? "Saved" : approved ? "Approved" : "Hidden"));
                Show(approve[i], approved ? "Hide" : "Approve");
                Show(take[i], !saved ? "Get" : Clothes.Wearing == id ? "Take off" : "Wear");
            }
            Turn(Next, ids.Count > Rows);
            Show(next, $"Next ({first / Rows + 1}/{(ids.Count + Rows - 1) / Rows})");
            Show(auto, Auto?.Value != false ? "Auto approve: on" : "Auto approve: off");
            foreach (var key in keys) if (key.Key >= Leave) key.Value.color = pointer.Over(key.Key) ? HubStyle.Hover : key.Key == Switch && Auto?.Value != false ? HubStyle.Go : HubStyle.Row;
            return true;
        }

        private void Press(string id, int what)
        {
            if (what == 0) Clothes.Approve(id, !Clothes.List.Approves(id));
            else if (what == 2) { if (Wearers(id) == "") Clothes.Forget(id); }
            else if (Clothes.IsSaved(id)) Clothes.Wear(Clothes.Wearing == id ? null : id);
            else if (Session != null)
                foreach (ulong player in Session.Tracks.Keys)
                    if (Clothes.IdOf(player) == id) { Clothes.Get(player); break; }
        }

        private void Turn(int key, bool on) { if (keys[key].gameObject.activeSelf != on) keys[key].gameObject.SetActive(on); }
        private void ClearSmall() { foreach (var picture in small) if (picture && picture.texture) Object.Destroy(picture.texture); }
        internal void TrialPress(int key) { if (!ScreenPointer.TrialClick(keys[key])) throw new System.InvalidOperationException("No ray reaches the button " + keys[key].name + "."); }
    }
}
