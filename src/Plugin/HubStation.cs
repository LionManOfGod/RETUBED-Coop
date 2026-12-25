using System;
using System.Collections.Generic;
using Footlong;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RetubedCoop
{
    internal sealed class HubStation : IDisposable
    {
        public readonly SosigExtruder Machine;
        private readonly RectTransform root;
        private readonly Image[] buttons = new Image[Refresh + 1];
        private readonly TextMeshProUGUI status, header, networkLabel, openLabel, trust, nameLabel;
        private bool pressed, keypad;
        private string digits = "";
        public const int Host = 12, Join = 13, Disconnect = 14, Rejoin = 15;
        public const int Network = 16, OpenTail = 17, RefreshTail = 18, Lan = 19;
        public const int FirstRoom = 20, RoomRows = 4, RoomBack = 24, EnterCode = 25;
        public const int KeepReward = 26, RefuseReward = 27;
        public const int Name = 28, FirstKey = 29;
        private const string Keys = "1234567890QWERTYUIOPASDFGHJKL-ZXCVBNM_.'";
        public const int CancelName = 69, ClearName = 70, ShiftKey = 71, SpaceKey = 72, DeleteKey = 73, SaveName = 74;
        public const int ShareYes = 75, ShareNo = 76;
        public const int Newer = 77, Older = 78, Internet = 79, HostPublic = 80, HostCode = 81, HostBack = 82, Refresh = 83;
        // INTERNET, TAILSCALE or LAN.
        private string net;
        private bool hostPage;
        internal bool HostPage => hostPage;
        internal bool HasInternet { get; set; }
        private int page;
        private IReadOnlyList<RoomBrowser.Room> all = Array.Empty<RoomBrowser.Room>();
        private readonly TextMeshProUGUI[] rowNotes = new TextMeshProUGUI[RoomRows];
        private int Pages => System.Math.Max(1, (all.Count + RoomRows - 1) / RoomRows);
        // Asked once, before this player joins anybody.
        internal bool AskShare { get; set; }
        private bool sharePage;
        internal bool SharePage => sharePage;
        // Shown while in a room. The game's own levers start everything.
        internal string RoomNote { get; set; } = "";
        internal static int KeyFor(char key) => FirstKey + Keys.IndexOf(key);
        // The saved name. Typing changes a copy until Save.
        internal string PlayerName { get; set; } = "";
        private bool namePage, upper;
        private string typed = "";
        internal bool Asking { get; set; }
        private readonly RoomBrowser.Room[] rows = new RoomBrowser.Room[RoomRows];
        private bool roomPage;
        internal bool RoomPage => roomPage;
        internal bool Browse { get; set; }
        internal string RoomMessage { get; set; }
        private int codeLength;
        private bool networkPage;
        internal bool NetworkPage => networkPage;
        internal string NetworkMessage { get; set; }
        public string Code { get; private set; }
        public bool Visible => root && Machine;
        public Transform Panel => root;
        private static readonly Color Base = HubStyle.Row;

        public HubStation(SosigExtruder machine, Player player, bool trial, string net)
        {
            this.net = net;
            codeLength = net == "LAN" ? 6 : 12;
            Machine = machine;
            var outlet = (Transform)AccessTools.Field(typeof(SosigExtruder), "extruderPosition").GetValue(machine);
            Vector3 forward = Vector3.ProjectOnPlane(outlet.forward, Vector3.up).normalized;
            Vector3 floor = outlet.position - Vector3.up * 1.9f;
            if (Physics.Raycast(outlet.position - Vector3.up, Vector3.down, out var hit, 10f,
                player.CharacterController.Motor.StableGroundLayers)) floor = hit.point;
            root = HubStyle.Screen("Hub multiplayer");
            root.SetPositionAndRotation(floor + Vector3.up * 1.32f + Vector3.Cross(Vector3.up, forward) * 1.05f +
                forward * .45f, Quaternion.LookRotation(-forward));
            header = Text(-1, 0, 191, 440, 50, "", 30);
            status = Text(-1, 0, 137, 448, 50, "", 23);
            for (int i = 0; i < 12; i++)
                Text(i, (i % 3 - 1) * 148, 65 - i / 3 * 80, 136, 68,
                    i == 9 ? "Back" : i == 10 ? "0" : i == 11 ? "Join" : (i + 1).ToString(), 26);
            Text(Host, 0, 50, 434, 84, "Host", 30);
            Text(Join, 0, -53, 434, 84, "Join", 30);
            Text(Disconnect, 0, -156, 434, 84, "Disconnect", 30);
            Text(Rejoin, -111, -156, 212, 84, "Rejoin level", 26);
            networkLabel = Text(Network, 111, -156, 212, 84, "Network", 26);
            openLabel = Text(OpenTail, 0, 50, 434, 84, "Open Tailscale", 28);
            Text(RefreshTail, 0, -53, 434, 84, "Use Tailscale", 28);
            Text(Lan, -111, -156, 212, 84, "Use LAN", 26);
            for (int i = 0; i < RoomRows; i++)
            {
                var name = Text(FirstRoom + i, 0, 78 - i * 63, 448, 57, "", 24);
                name.alignment = TextAlignmentOptions.Left;
                name.rectTransform.anchoredPosition = new Vector2(-52, 0);
                name.rectTransform.sizeDelta = new Vector2(316, 50);
                rowNotes[i] = HubStyle.Label(buttons[FirstRoom + i].transform, 128, 0, 172, 50, "", 20, HubStyle.Soft, false, TextAlignmentOptions.Right);
                foreach (var label in new[] { name, rowNotes[i] }) { label.richText = false; label.enableAutoSizing = true; label.fontSizeMin = 13; label.fontSizeMax = label.fontSize; }
            }
            Text(RoomBack, -182, -178, 84, 58, "Back", 20);
            Text(Newer, -91, -178, 84, 58, "Previous", 18);
            Text(Older, 0, -178, 84, 58, "Next", 20);
            Text(Refresh, 91, -178, 84, 58, "Refresh", 18);
            Text(EnterCode, 182, -178, 84, 58, "Code", 20);
            Text(Internet, 0, 50, 434, 84, "Use the internet", 28);
            Text(HostPublic, 0, 50, 434, 84, "Public: anyone can join", 27);
            Text(HostCode, 0, -53, 434, 84, "Private: friends with the code", 27);
            Text(HostBack, 0, -156, 434, 84, "Back", 27);
            Text(KeepReward, 0, 50, 434, 84, "Add to my save", 28);
            Text(RefuseReward, 0, -53, 434, 84, "Leave with host", 28);
            Text(ShareYes, 0, 0, 434, 84, "Yes, share", 28);
            Text(ShareNo, 0, -103, 434, 84, "No, keep them mine", 28);
            nameLabel = Text(Name, -111, -156, 212, 84, "Name", 26);
            for (int i = 0; i < Keys.Length; i++)
                Text(FirstKey + i, (i % 10 - 4.5f) * 46, 72 - i / 10 * 62, 42, 56, Keys[i].ToString(), 27);
            for (int i = CancelName; i <= SaveName; i++)
                Text(i, (i - CancelName - 2.5f) * 76, -186, 72, 64, new[] { "Cancel", "Clear", "Shift", "Space", "Delete", "Save" }[i - CancelName], 20);
            // The host runs the shared campaign, so it decides what a guest earns.
            trust = Text(-1, 0, -234, 440, 56, "Only play with people you trust. Very large rewards from a host ask you first.", 20);
            Draw(false, "Touch a button and pull the trigger");
            if (trial)
            {
                Debug.Log($"[Hub] Station at {root.position} outlet={outlet.position} forward={forward}");
                StashPanel.Capture(root.position + forward * 1.15f, root, "station.png");
            }
        }

        private TextMeshProUGUI Text(int index, float x, float y, float w, float h, string value, float size)
        {
            var node = new GameObject(value, typeof(RectTransform));
            var rect = (RectTransform)node.transform;
            rect.SetParent(root, false);
            rect.sizeDelta = new Vector2(w,h);
            rect.anchoredPosition = new Vector2(x,y);
            if (index >= 0) HubStyle.Paint(buttons[index] = node.AddComponent<Image>(), HubStyle.Row, HubStyle.Panel);
            var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            label.rectTransform.SetParent(rect, false);
            label.rectTransform.sizeDelta = rect.sizeDelta;
            if (HubStyle.Light) label.font = HubStyle.Light;
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = size * 1.12f; // The game's type is narrower.
            label.text = value;
            return label;
        }

        public void SetNetwork(string to)
        {
            NeedsRefresh = false;
            net = to;
            codeLength = net == "LAN" ? 6 : 12;
            hostPage = networkPage = keypad = roomPage = namePage = sharePage = false;
            NetworkMessage = null;
            digits = "";
            Code = null;
            pressed = true;
            Draw(false, "");
        }

        internal void ShowRooms(IReadOnlyList<RoomBrowser.Room> rooms)
        {
            all = rooms ?? Array.Empty<RoomBrowser.Room>();
            page = System.Math.Min(page, Pages - 1);
            for (int i = 0; i < RoomRows; i++)
            {
                int at = page * RoomRows + i;
                var room = rows[i] = at < all.Count ? all[at] : null;
                if (room == null) continue;
                buttons[FirstRoom + i].transform.GetChild(0).GetComponent<TextMeshProUGUI>().text = room.Name;
                rowNotes[i].text = !room.Compatible ? "Other version" : string.IsNullOrEmpty(room.Place) ? $"{room.Players} of 4" : $"{room.Players} of 4\n{room.Place}";
            }
        }

        internal RoomBrowser.Room RoomAt(int action) =>
            action >= FirstRoom && action < FirstRoom + RoomRows ? rows[action - FirstRoom] : null;

        internal bool Front => !networkPage && !keypad && !roomPage && !namePage && !sharePage && !hostPage;
        internal bool AppInstalled { get; private set; }
        internal bool NetworkBusy { get; set; }
        internal bool NeedsRefresh { get; set; }
        internal void RefreshAppLabel()
        {
            AppInstalled = TailnetClient.Installed;
            openLabel.text = AppInstalled ? "Open Tailscale" : "Get Tailscale";
        }

        private bool Enabled(int index, bool online)
        {
            if (index == Newer) return page > 0;
            if (index == Older) return page < Pages - 1;
            if (index >= ShareYes) return true;
            if (index >= Name) return true;
            if (index >= KeepReward) return online;
            if (index == Disconnect) return online;
            if (index >= FirstRoom && index < RoomBack) return !online && RoomAt(index) is { Compatible: true } room && room.Players < 4;
            if (NetworkBusy && (index == OpenTail || index == RefreshTail)) return false;
            if (NeedsRefresh && (index == Host || index == Join || index == Rejoin)) return false;
            return !online && (index != 11 || digits.Length == codeLength);
        }

        private void Draw(bool online, string message, bool canRejoin = false)
        {
            if (online || keypad) networkPage = roomPage = hostPage = false;
            bool showRejoin = canRejoin && !online && !keypad && !networkPage && !roomPage && !hostPage;
            if (Asking) namePage = false;
            if (online || !AskShare) sharePage = false;
            bool showName = !online && !sharePage && !Asking && !keypad && !networkPage && !roomPage && !namePage && !hostPage;
            if (online) namePage = keypad = false;
            trust.gameObject.SetActive(online ? !Asking : !namePage);
            trust.rectTransform.anchoredPosition = new Vector2(0, online ? 0 : -234);
            trust.text = online ? RoomNote : hostPage ? "In public, voices and pictures start off. You can remove players." : sharePage ? "This is for the Hub. In a run, what you put down is always there for everybody. You can change this later on the left." : "Only play with people you trust. Very large rewards from a host ask you first.";
            header.text = sharePage ? "SHARE YOUR ITEMS" : namePage ? "YOUR NAME" : networkPage ? "NETWORK" : hostPage ? "HOST A ROOM" : roomPage ? "OPEN ROOMS   /   " + net : "MULTIPLAYER   /   " + net;
            bool both = HasInternet;
            Move(OpenTail, both ? -111 : 0, both ? -53 : 50, both ? 212 : 434);
            Move(RefreshTail, both ? 111 : 0, -53, both ? 212 : 434);
            networkLabel.text = networkPage ? "Back" : "Network";
            // Name shares the bottom row: two buttons, or three with a level to rejoin.
            float wide = showRejoin ? 140 : 212, side = showRejoin ? 147 : 111;
            Place(Network, side, wide);
            Place(Rejoin, 0, wide);
            Place(Name, -side, wide);
            Place(Disconnect, 0, 434);
            nameLabel.text = PlayerName == "" ? "Set name" : PlayerName;
            var code = digits.PadRight(codeLength, '_');
            status.text = sharePage ? "Share what you put down in the Hub? Others can use and keep it." : namePage ? typed + "_" : networkPage ? NetworkMessage ?? (HasInternet ? "The internet needs no other app. Tailscale and LAN also work." : "Open the app, sign in, then select Use Tailscale.") : hostPage ? "Who can join?" : roomPage ? RoomMessage ?? "" : keypad ? (codeLength == 12 ? "Code   " + PrivateRoom.Group(code) : "Room code    " + code) : message;
            for (int i = 0; i < buttons.Length; i++)
            {
                var b = buttons[i];
                b.gameObject.SetActive(i >= Newer ? !sharePage && (i == Internet ? networkPage && HasInternet : i >= HostPublic && i <= HostBack ? hostPage : roomPage && (i == Refresh ? net == "INTERNET" : Pages > 1)) :
                    hostPage ? false : sharePage || i >= ShareYes ? sharePage && i >= ShareYes : i > Name ? namePage : namePage ? false : i == Name ? showName : i >= KeepReward ? online && Asking : Asking && i != Disconnect ? false : i >= FirstRoom ? roomPage && (i >= RoomBack || RoomAt(i) != null) :
                    roomPage ? false : i == Network ? !online && !keypad :
                    i > Network ? networkPage : networkPage ? false :
                    i == Rejoin ? showRejoin : i == Disconnect ? online && !keypad :
                    i >= Host ? !keypad && !online : keypad);
                bool enabled = Enabled(i, online);
                b.color = !enabled ? HubStyle.Off : i == Disconnect ?
                    HubStyle.Stop : i == Host || i == ShareYes || i == HostPublic || i == Internet || i == 11 || i == SaveName || i == ShiftKey && upper ? HubStyle.Go : Base;
                b.transform.GetChild(0).GetComponent<TextMeshProUGUI>().color = enabled ? Color.white : Color.gray;
            }
        }

        private void Move(int index, float x, float y, float width)
        {
            Place(index, x, width);
            buttons[index].rectTransform.anchoredPosition = new Vector2(x, y);
        }

        private void Place(int index, float x, float width)
        {
            var rect = buttons[index].rectTransform;
            rect.anchoredPosition = new Vector2(x, -156);
            var label = rect.GetChild(0).GetComponent<TextMeshProUGUI>();
            rect.sizeDelta = label.rectTransform.sizeDelta = new Vector2(width, 84);
            label.enableAutoSizing = true;
            label.fontSizeMin = 14;
            label.fontSizeMax = index == Disconnect ? 30 : 26;
        }

        // True once there is a new name to save.
        private bool Type(int key)
        {
            if (key == Name) { namePage = true; typed = PlayerName; }
            else if (key == CancelName) namePage = false;
            else if (key == ClearName) typed = "";
            else if (key == ShiftKey) { upper = !upper; return false; }
            else if (key == DeleteKey) typed = typed.Length == 0 ? "" : typed.Substring(0, typed.Length - 1);
            else if (key == SaveName)
            {
                PlayerName = RetubedCoop.PlayerName.Clean(typed);
                namePage = false;
                return true;
            }
            else if (typed.Length < RetubedCoop.PlayerName.Max)
            {
                char letter = key == SpaceKey ? ' ' : Keys[key - FirstKey];
                typed += upper ? letter : char.ToLowerInvariant(letter);
            }
            // Each word starts with a capital unless Shift says otherwise.
            upper = typed.Length == 0 || typed[typed.Length - 1] == ' ';
            return false;
        }

        internal void ShowShopWait(string text)
        {
            pressed = true; // Require a release before accepting a post-drain click.
            status.text = text;
            foreach (var button in buttons) if (button) button.gameObject.SetActive(false);
        }

        public int Input(Player player, bool online, string message, int simulate = -1, bool canRejoin = false)
        {
            Draw(online, message, canRejoin);
            if (simulate >= 0 && !buttons[simulate].gameObject.activeSelf) return -1;
            var hand = player.RightInteractionHand;
            if (!hand) return -1;
            var tip = hand.ControllerRefTransform(InteractionHand.ReferenceTransform.Tip);
            if (!tip) return -1;
            bool trigger = simulate >= 0 || hand.TriggerInputRaw;
            bool click = simulate >= 0 || (trigger && !pressed);
            pressed = trigger;
            Vector3 point = simulate >= 0 ? buttons[simulate].transform.position : tip.position;
            for (int i = 0; i < buttons.Length; i++)
            {
                var b = buttons[i];
                if (!b.gameObject.activeSelf || !Enabled(i, online)) continue;
                var p = b.rectTransform.InverseTransformPoint(point);
                if (Mathf.Abs(p.z) > 48 || !b.rectTransform.rect.Contains(p)) continue;
                b.color = HubStyle.Hover;
                if (!click) break;
                if (i == HostBack) { hostPage = false; break; }
                if (i == Newer || i == Older) { page += i == Older ? 1 : -1; ShowRooms(all); break; }
                if (i == HostPublic || i == HostCode) { hostPage = false; return i; }
                if (i >= Newer) return i;
                if (i >= ShareYes) { AskShare = sharePage = false; return i; }
                if (AskShare && (i == Join || i == Rejoin)) { sharePage = true; break; }
                if (i >= Name)
                {
                    if (Type(i)) return i;
                    break;
                }
                if (i == Network)
                {
                    networkPage = !networkPage;
                    NetworkMessage = null;
                    if (networkPage) RefreshAppLabel();
                    Draw(false,message,canRejoin);
                    return -1;
                }
                if (i == RoomBack) { roomPage = false; break; }
                if (i == Host && net == "INTERNET") { hostPage = true; break; }
                if (i == Host || (i >= Disconnect && i != EnterCode)) return i;
                if (i == Join && Browse) { roomPage = true; page = 0; RoomMessage = null; break; }
                if (i == Join || i == EnterCode) { roomPage = false; keypad = true; digits = ""; }
                else if (i == 9)
                {
                    if (digits.Length == 0) keypad = false;
                    else digits = digits.Substring(0, digits.Length - 1);
                }
                else if (i == 11)
                {
                    if (digits.Length != codeLength) break;
                    Code = digits;
                    keypad = false;
                    return Join;
                }
                else if (digits.Length < codeLength) digits += i == 10 ? "0" : (i + 1).ToString();
                break;
            }
            return -1;
        }

        public void Dispose() { if (root) UnityEngine.Object.Destroy(root.gameObject); }
    }
}
