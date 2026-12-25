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
        private readonly Image[] buttons = new Image[RaidBots + 1];
        private readonly TextMeshProUGUI status, header, networkLabel, openLabel, trust, nameLabel, squadLabel, botLabel;
        private bool pressed, keypad;
        private string digits = "";
        public const int Host = 12, Join = 13, Disconnect = 14, Range = 15, LargeRange = 16, Rejoin = 17;
        public const int Network = 18, OpenTail = 19, RefreshTail = 20, Lan = 21;
        public const int FirstRoom = 22, RoomRows = 3, RoomBack = 25, EnterCode = 26;
        public const int KeepReward = 27, RefuseReward = 28;
        public const int Name = 29, FirstKey = 30;
        private const string Keys = "1234567890QWERTYUIOPASDFGHJKL-ZXCVBNM_.'";
        public const int CancelName = 70, ClearName = 71, ShiftKey = 72, SpaceKey = 73, DeleteKey = 74, SaveName = 75;
        public const int Raid = 76, RaidSquads = 77, RaidBots = 78;
        internal string SquadText { get; set; } = "";
        internal string BotText { get; set; } = "";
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
        private static readonly Color Base = new Color(.09f,.18f,.24f);

        public HubStation(SosigExtruder machine, Player player, bool trial, bool internet = false)
        {
            codeLength = internet ? 12 : 6;
            Machine = machine;
            var outlet = (Transform)AccessTools.Field(typeof(SosigExtruder), "extruderPosition").GetValue(machine);
            Vector3 forward = Vector3.ProjectOnPlane(outlet.forward, Vector3.up).normalized;
            Vector3 floor = outlet.position - Vector3.up * 1.9f;
            if (Physics.Raycast(outlet.position - Vector3.up, Vector3.down, out var hit, 10f,
                player.CharacterController.Motor.StableGroundLayers)) floor = hit.point;
            var go = new GameObject("Hub multiplayer", typeof(RectTransform), typeof(Canvas), typeof(Image));
            root = (RectTransform)go.transform;
            go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            go.GetComponent<Image>().color = new Color(.025f,.05f,.075f);
            root.sizeDelta = new Vector2(480, 540);
            root.localScale = Vector3.one * .0012f;
            root.SetPositionAndRotation(floor + Vector3.up * 1.32f + Vector3.Cross(Vector3.up, forward) * 1.05f +
                forward * .45f, Quaternion.LookRotation(-forward));
            header = Text(-1, 0, 191, 440, 50, internet ? "CO-OP   /   TAILSCALE" : "MULTIPLAYER   /   LAN", 30);
            status = Text(-1, 0, 137, 448, 50, "", 23);
            for (int i = 0; i < 12; i++)
                Text(i, (i % 3 - 1) * 148, 65 - i / 3 * 80, 136, 68,
                    i == 9 ? "Back" : i == 10 ? "0" : i == 11 ? "Join" : (i + 1).ToString(), 26);
            Text(Host, 0, 50, 434, 84, "Host", 30);
            Text(Join, 0, -53, 434, 84, "Join", 30);
            Text(Disconnect, 0, -156, 434, 84, "Disconnect", 30);
            Text(Range, -111, 50, 212, 84, "Range", 27);
            Text(LargeRange, 111, 50, 212, 84, "Large range", 27);
            Text(Raid, -147, -53, 140, 84, "Start raid", 24);
            squadLabel = Text(RaidSquads, 0, -53, 140, 84, "", 20);
            botLabel = Text(RaidBots, 147, -53, 140, 84, "", 20);
            Text(Rejoin, -111, -156, 212, 84, "Rejoin level", 26);
            networkLabel = Text(Network, 111, -156, 212, 84, "Network", 26);
            openLabel = Text(OpenTail, 0, 50, 434, 84, "Open Tailscale", 28);
            Text(RefreshTail, 0, -53, 434, 84, "Use Tailscale", 28);
            Text(Lan, -111, -156, 212, 84, "Use LAN", 26);
            for (int i = 0; i < RoomRows; i++) Text(FirstRoom + i, 0, 65 - i * 80, 434, 68, "", 25);
            Text(RoomBack, -111, -175, 212, 68, "Back", 26);
            Text(EnterCode, 111, -175, 212, 68, "Enter code", 26);
            Text(KeepReward, 0, 50, 434, 84, "Add to my save", 28);
            Text(RefuseReward, 0, -53, 434, 84, "Leave with host", 28);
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
            if (index >= 0) buttons[index] = node.AddComponent<Image>();
            var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            label.rectTransform.SetParent(rect, false);
            label.rectTransform.sizeDelta = rect.sizeDelta;
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = size;
            label.text = value;
            return label;
        }

        public void SetNetwork(bool internet)
        {
            NeedsRefresh = false;
            codeLength = internet ? 12 : 6;
            networkPage = keypad = roomPage = namePage = false;
            NetworkMessage = null;
            digits = "";
            Code = null;
            pressed = true;
            Draw(false, internet ? "Tailscale selected" : "LAN selected");
        }

        internal void ShowRooms(List<RoomBrowser.Room> rooms)
        {
            for (int i = 0; i < RoomRows; i++)
            {
                var room = rows[i] = rooms != null && i < rooms.Count ? rooms[i] : null;
                if (room != null) buttons[FirstRoom + i].transform.GetChild(0).GetComponent<TextMeshProUGUI>().text =
                    room.Compatible ? $"{room.Name}   /   {room.Players} of 4" : $"{room.Name}   /   Other version";
            }
        }

        internal RoomBrowser.Room RoomAt(int action) =>
            action >= FirstRoom && action < FirstRoom + RoomRows ? rows[action - FirstRoom] : null;

        internal bool Front => !networkPage && !keypad && !roomPage && !namePage;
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
            if (index >= Raid) return online;
            if (index >= Name) return true;
            if (index >= KeepReward) return online;
            if (index == Disconnect || index == Range || index == LargeRange) return online;
            if (index >= FirstRoom && index < RoomBack) return !online && RoomAt(index)?.Compatible == true;
            if (NetworkBusy && (index == OpenTail || index == RefreshTail)) return false;
            if (NeedsRefresh && (index == Host || index == Join || index == Rejoin)) return false;
            return !online && (index != 11 || digits.Length == codeLength);
        }

        private void Draw(bool online, string message, bool ranges = false, bool canRejoin = false)
        {
            if (online || ranges || keypad) networkPage = roomPage = false;
            bool showRejoin = canRejoin && !online && !keypad && !ranges && !networkPage && !roomPage;
            if (Asking) namePage = false;
            bool showName = !Asking && !keypad && !networkPage && !roomPage && !namePage;
            trust.gameObject.SetActive(!online && !namePage);
            header.text = namePage ? "YOUR NAME" : networkPage ? "NETWORK" : roomPage ? "OPEN ROOMS   /   TAILSCALE" : codeLength == 12 ? "CO-OP   /   TAILSCALE" : "MULTIPLAYER   /   LAN";
            networkLabel.text = networkPage ? "Back" : "Network";
            // Name shares the bottom row: two buttons, or three with a level to rejoin.
            float wide = showRejoin ? 140 : 212, side = showRejoin ? 147 : 111;
            Place(Network, side, wide);
            Place(Rejoin, 0, wide);
            Place(Name, -side, wide);
            Place(Disconnect, showName ? 111 : 0, showName ? 212 : 434);
            squadLabel.text = SquadText;
            botLabel.text = BotText;
            nameLabel.text = PlayerName == "" ? "Set name" : PlayerName;
            var code = digits.PadRight(codeLength, '_');
            status.text = namePage ? typed + "_" : networkPage ? NetworkMessage ?? "Open the app, sign in, then select Use Tailscale." : roomPage ? RoomMessage ?? "" : keypad ? (codeLength == 12 ? "Code   " + PrivateRoom.Group(code) : "Room code    " + code) : message;
            for (int i = 0; i < buttons.Length; i++)
            {
                var b = buttons[i];
                b.gameObject.SetActive(i >= Raid ? ranges && !namePage && !Asking : i > Name ? namePage : namePage ? false : i == Name ? showName : i >= KeepReward ? online && Asking : Asking && i != Disconnect ? false : i >= FirstRoom ? roomPage && (i >= RoomBack || RoomAt(i) != null) :
                    roomPage ? false : i == Network ? !online && !keypad && !ranges :
                    i > Network ? networkPage : networkPage ? false :
                    i == Rejoin ? showRejoin : i == Disconnect ? online && !keypad :
                    i >= Range ? ranges : i >= Host ? !keypad && !ranges : keypad);
                bool enabled = Enabled(i, online);
                b.color = !enabled ? new Color(.065f,.09f,.12f) : i == Disconnect ?
                    new Color(.54f,.14f,.13f) : i == Host || i == Raid || i == 11 || i == SaveName || i == ShiftKey && upper ? new Color(.015f,.39f,.32f) : Base;
                b.transform.GetChild(0).GetComponent<TextMeshProUGUI>().color = enabled ? Color.white : Color.gray;
            }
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

        public int Input(Player player, bool online, string message, int simulate = -1, bool ranges = false,
            bool canRejoin = false)
        {
            Draw(online, message, ranges, canRejoin);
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
                b.color = new Color(.11f,.38f,.64f);
                if (!click) break;
                if (i >= Raid) return i;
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
                    Draw(false,message,false,canRejoin);
                    return -1;
                }
                if (i == RoomBack) { roomPage = false; break; }
                if (i == Host || (i >= Disconnect && i != EnterCode)) return i;
                if (i == Join && Browse) { roomPage = true; RoomMessage = null; break; }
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
