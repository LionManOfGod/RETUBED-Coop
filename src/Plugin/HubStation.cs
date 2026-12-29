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
        private readonly Image[] buttons = new Image[SettingsBack + 1];
        private readonly TextMeshProUGUI status, header, networkLabel, openLabel, trust, nameLabel;
        private bool keypad;
        private readonly ScreenPointer pointer;
        private string digits = "";
        public const int Host = 12, Join = 13, Disconnect = 14, Rejoin = 15;
        public const int Network = 16, OpenTail = 17, RefreshTail = 18, Lan = 19;
        public const int FirstRoom = 20, RoomRows = 4, RoomBack = 24, EnterCode = 25;
        public const int KeepReward = 26, RefuseReward = 27;
        public const int Name = 28, FirstKey = 29;
        private const string Keys = "1234567890QWERTYUIOPASDFGHJKL-ZXCVBNM_.'";
        public const int CancelName = 69, ClearName = 70, ShiftKey = 71, SpaceKey = 72, DeleteKey = 73, SaveName = 74;
        public const int Newer = 75, Older = 76, Internet = 77, HostPublic = 78, HostCode = 79, HostBack = 80, Refresh = 81;
        public const int Friends = 82, FirstFriend = 83, FriendBack = 87, FriendsNewer = 88, FriendsOlder = 89, AddFriend = 90, HostFriends = 91, RoomJoin = 92, RoomClose = 93, Settings = 94, AllowClothes = 95, ForgetClothes = 96, SettingsBack = 97, FriendCode = 98, HostMatch = 99;
        private bool settingsPage;
        internal bool SettingsPage => settingsPage;
        internal bool AutoClothes { get; set; }
        internal int Outfits { get; set; }
        internal bool HasFriends { get; set; }
        private bool friendPage, codeTyping;
        internal bool FriendPage => friendPage;
        internal string TypedCode { get; private set; }
        private IReadOnlyList<FriendList.Friend> friends = Array.Empty<FriendList.Friend>();
        private string friendStatus = "";
        private int friendsPage, armed = -1;
        private readonly TextMeshProUGUI[] friendNotes = new TextMeshProUGUI[RoomRows];
        private int FriendPages => System.Math.Max(1, (friends.Count + RoomRows - 1) / RoomRows);
        internal FriendList.Friend FriendAt(int action)
        {
            int at = action - FirstFriend + friendsPage * RoomRows;
            return action >= FirstFriend && action < FirstFriend + RoomRows && at < friends.Count ? friends[at] : null;
        }
        // INTERNET, TAILSCALE or LAN.
        private string net;
        private bool hostPage;
        internal bool HostPage => hostPage;
        internal bool HasInternet { get; set; }
        private int page;
        private IReadOnlyList<RoomBrowser.Room> all = Array.Empty<RoomBrowser.Room>();
        private readonly TextMeshProUGUI[] rowNotes = new TextMeshProUGUI[RoomRows], rowAbouts = new TextMeshProUGUI[RoomRows];
        // The room whose page is open, and whether the list still has it.
        private RoomBrowser.Room opened;
        private bool gone;
        internal RoomBrowser.Room Opened => opened;
        private Image aboutBox;
        private TextMeshProUGUI aboutText, version;
        // Hosting asks for a description where a list shows it.
        internal bool Describes { get; set; }
        internal string About { get; set; } = "";
        private bool describing;
        private int hosting;
        internal bool Describing => namePage && describing;
        private int Pages => System.Math.Max(1, (all.Count + RoomRows - 1) / RoomRows);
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
            Now = this;
            this.net = net;
            codeLength = net == "LAN" ? 6 : 12;
            Machine = machine;
            var outlet = (Transform)AccessTools.Field(typeof(SosigExtruder), "extruderPosition").GetValue(machine);
            Vector3 forward = Vector3.ProjectOnPlane(outlet.forward, Vector3.up).normalized;
            Vector3 floor = outlet.position - Vector3.up * 1.9f;
            if (Physics.Raycast(outlet.position - Vector3.up, Vector3.down, out var hit, 10f,
                player.CharacterController.Motor.StableGroundLayers)) floor = hit.point;
            root = HubStyle.Screen("Hub multiplayer");
            pointer = ScreenPointer.On(root);
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_INVENTORY"))) root.gameObject.AddComponent<ScreenPointer.TrialRay>();
            root.SetPositionAndRotation(floor + Vector3.up * 1.32f + Vector3.Cross(Vector3.up, forward) * 1.05f +
                forward * .45f, Quaternion.LookRotation(-forward));
            version = HubStyle.Label(root, 124, 246, 200, 26, "v" + RoomBrowser.OwnVersion, 19, HubStyle.Soft, false, TextAlignmentOptions.Right);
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
            foreach (var (first, notes) in new[] { (FirstRoom, rowNotes), (FirstFriend, friendNotes) })
                for (int i = 0; i < RoomRows; i++)
                {
                    var name = Text(first + i, 0, 78 - i * 63, 448, 57, "", 24);
                    name.alignment = TextAlignmentOptions.Left;
                    name.rectTransform.anchoredPosition = new Vector2(-52, 0);
                    name.rectTransform.sizeDelta = new Vector2(316, 50);
                    notes[i] = HubStyle.Label(buttons[first + i].transform, 128, 0, 172, 50, "", 20, HubStyle.Soft, false, TextAlignmentOptions.Right);
                    foreach (var label in new[] { name, notes[i] }) { label.richText = false; label.enableAutoSizing = true; label.fontSizeMin = 13; label.fontSizeMax = label.fontSize; }
                }
            for (int i = 0; i < RoomRows; i++)
            {
                var about = rowAbouts[i] = HubStyle.Label(buttons[FirstRoom + i].transform, -78, -14, 264, 24, "", 18, HubStyle.Soft, false, TextAlignmentOptions.Left);
                about.textWrappingMode = TextWrappingModes.NoWrap;
                about.overflowMode = TextOverflowModes.Ellipsis;
            }
            aboutBox = HubStyle.Box(root, "Description", 0, -4, 440, 212, HubStyle.Off);
            aboutText = HubStyle.Label(aboutBox.transform, 0, 0, 408, 184, "", 27, Color.white, false, TextAlignmentOptions.TopLeft);
            Text(RoomJoin, 0, -164, 440, 84, "Join", 30);
            Text(Settings, 0, -156, 138, 84, "Settings", 26);
            Text(AllowClothes, 0, 30, 434, 84, "", 26);
            Text(ForgetClothes, 0, -63, 434, 84, "", 26);
            Text(SettingsBack, 0, -156, 434, 84, "Back", 26);
            Text(RoomClose, 206, 236, 52, 52, "X", 26);
            foreach (var label in new[] { status, aboutText }) { label.richText = false; label.enableAutoSizing = true; label.fontSizeMin = 13; label.fontSizeMax = label.fontSize; }
            Text(Friends, 0, -156, 138, 84, "Friends", 26);
            Text(FriendBack, -168, -178, 104, 58, "Back", 20);
            Text(FriendsNewer, -56, -178, 104, 58, "Previous", 18);
            Text(FriendsOlder, 56, -178, 104, 58, "Next", 20);
            Text(AddFriend, 168, -178, 104, 58, "Add friend", 18);
            Text(RoomBack, -182, -178, 84, 58, "Back", 20);
            Text(Newer, -91, -178, 84, 58, "Previous", 18);
            Text(Older, 0, -178, 84, 58, "Next", 20);
            Text(Refresh, 91, -178, 84, 58, "Refresh", 18);
            Text(EnterCode, 182, -178, 84, 58, "Code", 20);
            Text(Internet, 0, 50, 434, 84, "Use the internet", 28);
            Text(HostPublic, 0, 74, 434, 72, "Public: anyone can join", 26);
            Text(HostFriends, 0, -10, 434, 72, "Friends: only people you added", 26);
            Text(HostCode, 0, -94, 434, 72, "Private: whoever has the code", 26);
            Text(HostBack, 0, -178, 434, 72, "Back", 26);
            Text(KeepReward, 0, 50, 434, 84, "Add to my save", 28);
            Text(RefuseReward, 0, -53, 434, 84, "Leave with host", 28);
            nameLabel = Text(Name, -111, -156, 212, 84, "Name", 26);
            for (int i = 0; i < Keys.Length; i++)
                Text(FirstKey + i, (i % 10 - 4.5f) * 46, 72 - i / 10 * 62, 42, 56, Keys[i].ToString(), 27);
            for (int i = CancelName; i <= SaveName; i++)
                Text(i, (i - CancelName - 2.5f) * 76, -186, 72, 64, new[] { "Cancel", "Clear", "Shift", "Space", "Delete", "Save" }[i - CancelName], 20);
            // The host runs the shared campaign, so it decides what a guest earns.
            trust = Text(-1, 0, -234, 440, 56, "Only play with people you trust. Very large rewards from a host ask you first.", 20);
            trust.enableAutoSizing = true;
            trust.fontSizeMin = 13;
            trust.fontSizeMax = trust.fontSize;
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
            label.raycastTarget = false;
            if (index >= 0) pointer.Add(buttons[index], index);
            return label;
        }

        public void SetNetwork(string to)
        {
            NeedsRefresh = false;
            net = to;
            codeLength = net == "LAN" ? 6 : 12;
            hostPage = networkPage = keypad = roomPage = namePage = friendPage = settingsPage = false;
            NetworkMessage = null;
            digits = "";
            pressed = -1;
            Code = null;
            pointer.Clear();
            Draw(false, "");
        }

        internal void ShowRooms(IReadOnlyList<RoomBrowser.Room> rooms)
        {
            all = rooms ?? Array.Empty<RoomBrowser.Room>();
            page = System.Math.Min(page, Pages - 1);
            if (opened != null)
            {
                gone = true;
                foreach (var each in all) if (opened.Same(each)) { opened = each; gone = false; break; }
            }
            for (int i = 0; i < RoomRows; i++)
            {
                int at = page * RoomRows + i;
                var room = rows[i] = at < all.Count ? all[at] : null;
                if (room == null) continue;
                var name = buttons[FirstRoom + i].transform.GetChild(0).GetComponent<TextMeshProUGUI>();
                name.text = room.Name;
                name.rectTransform.anchoredPosition = new Vector2(-52, room.About == "" ? 0 : 12);
                name.rectTransform.sizeDelta = new Vector2(316, room.About == "" ? 50 : 30);
                rowAbouts[i].text = room.About;
                rowNotes[i].text = !room.Compatible ? (room.Other ?? "Other version") + "\n" + room.Runs : $"{(room.Friend ? "Friend, " : "")}{room.Count}, {room.Runs}{(room.Where == "" ? "" : "\n" + room.Where)}";
            }
        }

        internal void ShowFriends(IReadOnlyList<FriendList.Friend> list, string text)
        {
            friends = list ?? Array.Empty<FriendList.Friend>();
            friendStatus = text;
            friendsPage = System.Math.Min(friendsPage, FriendPages - 1);
            if (!friendPage) return;
            for (int i = 0; i < RoomRows; i++)
            {
                if (!(FriendAt(FirstFriend + i) is { } friend)) continue;
                string name = friend.Name == "" ? "Not met yet" : friend.Name;
                buttons[FirstFriend + i].transform.GetChild(0).GetComponent<TextMeshProUGUI>().text = armed == i ? "Press again to remove" : name;
                friendNotes[i].text = armed == i ? name : FriendIdentity.Show(friend.Code);
            }
        }

        // What the wrist menu's Co-op tab needs to be a second screen of this one.
        internal static HubStation Now { get; private set; }
        internal const int Words = 5;
        private int pressed = -1;
        private readonly bool[] usable = new bool[SettingsBack + 1];
        internal int Count => buttons.Length;
        // The same as a press on this screen. A button that is not there any more does nothing.
        internal void Press(int index) => pressed = index;
        internal string Status => status.text;

        private Rect Place(RectTransform item)
        {
            var middle = root.InverseTransformPoint(item.TransformPoint(item.rect.center));
            return new Rect((Vector2)middle - item.rect.size / 2, item.rect.size);
        }

        internal bool Word(int which, out string text, out Rect where, out float size, out TextAlignmentOptions align, out bool soft)
        {
            var label = which == 0 ? header : which == 1 ? status : which == 2 ? trust : which == 3 ? version : aboutText;
            text = label.text;
            where = Place(label.rectTransform);
            size = label.enableAutoSizing ? label.fontSizeMax : label.fontSize;
            align = label.alignment;
            soft = label.color == HubStyle.Soft;
            return label.gameObject.activeInHierarchy && text != "";
        }

        internal bool Button(int index, out string text, out string small, out bool can, out bool stop, out bool go, out Rect where)
        {
            var box = buttons[index];
            text = small = "";
            can = stop = go = false;
            where = default;
            if (!box || !box.gameObject.activeSelf) return false;
            text = box.transform.GetChild(0).GetComponent<TextMeshProUGUI>().text;
            if (index >= FirstRoom && index < RoomBack && rows[index - FirstRoom] is { } room)
                small = rowNotes[index - FirstRoom].text.Replace("\n", ", ") + (room.Compatible && !room.Joinable ? ", full" : "") + (room.About == "" ? "" : "\n" + RoomAbout.Preview(room.About, 50));
            else if (index >= FirstFriend && index < FriendBack) small = friendNotes[index - FirstFriend].text;
            can = usable[index] && !(index >= FirstRoom && index < RoomBack && RoomAt(index)?.Joinable == false);
            stop = Stops(index);
            go = Goes(index);
            where = Place(box.rectTransform);
            return true;
        }
        private bool Stops(int i) => i == Disconnect || i == FirstFriend + armed && armed >= 0;
        private bool Goes(int i) => i == Host || i == HostPublic || i == RoomJoin || i == AllowClothes && AutoClothes || i == AddFriend || i == Internet || i == 11 || i == SaveName || i == ShiftKey && upper;

        internal IReadOnlyList<RoomBrowser.Room> AllRooms => all;
        internal RoomBrowser.Room RoomAt(int action) =>
            action == RoomJoin ? opened : action >= FirstRoom && action < FirstRoom + RoomRows ? rows[action - FirstRoom] : null;

        internal bool Front => !settingsPage && !networkPage && !keypad && !roomPage && !namePage && !hostPage && !friendPage;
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
            if (index == RoomClose) return true;
            if (index == RoomJoin) return !online && !gone && opened?.Joinable == true;
            if (index == FriendsNewer) return friendsPage > 0;
            if (index == FriendsOlder) return friendsPage < FriendPages - 1;
            if (index == HostFriends) return HasFriends;
            if (index == Newer) return page > 0;
            if (index == Older) return page < Pages - 1;
            if (index >= Name) return true;
            if (index >= KeepReward) return online;
            if (index == Disconnect) return online;
            if (index >= FirstRoom && index < RoomBack) return !online && RoomAt(index) != null;
            if (NetworkBusy && (index == OpenTail || index == RefreshTail)) return false;
            if (NeedsRefresh && (index == Host || index == Join || index == Rejoin)) return false;
            return !online && (index != 11 || digits.Length == codeLength);
        }

        private void Draw(bool online, string message, bool canRejoin = false)
        {
            if (online || keypad) networkPage = roomPage = hostPage = friendPage = false;
            if (!friendPage) armed = -1;
            if (!roomPage) opened = null;
            if (online || Asking) settingsPage = false;
            bool detail = opened != null;
            aboutBox.gameObject.SetActive(detail);
            version.gameObject.SetActive(!detail);
            status.rectTransform.sizeDelta = new Vector2(448, Describing ? 72 : 50);
            if (detail) aboutText.text = opened.About == "" ? "The host wrote no description." : opened.About;
            aboutText.color = detail && opened.About == "" ? HubStyle.Soft : Color.white;
            bool showRejoin = !settingsPage && canRejoin && !online && !keypad && !networkPage && !roomPage && !hostPage && !friendPage;
            if (Asking) namePage = false;
            bool showName = !settingsPage && !online && !Asking && !keypad && !networkPage && !roomPage && !namePage && !hostPage && !friendPage;
            if (online) namePage = keypad = false;
            trust.gameObject.SetActive(online ? !Asking : !namePage);
            // Measured from its own place at the bottom. In a room there are no other buttons, so it gets the middle.
            trust.rectTransform.anchoredPosition = new Vector2(0, online ? 234 : 0);
            trust.rectTransform.sizeDelta = new Vector2(430, online ? 200 : 56);
            trust.text = online ? RoomNote : friendPage ? "Friends can join your friends rooms and use what you allow friends to use. Both add each other." : hostPage ? "Everybody can talk in public. You can mute or remove players." : "Only play with people you trust. Very large rewards from a host ask you first.";
            header.text = settingsPage ? "SETTINGS" : detail ? opened.Name : Describing ? "DESCRIPTION" : friendPage && !namePage ? "FRIENDS" : namePage ? codeTyping ? "FRIEND CODE" : "YOUR NAME" : networkPage ? "NETWORK" : hostPage ? "HOST A ROOM" : roomPage ? "OPEN ROOMS   /   " + net : "MULTIPLAYER   /   " + net;
            bool both = HasInternet;
            Move(OpenTail, both ? -111 : 0, both ? -53 : 50, both ? 212 : 434);
            Move(RefreshTail, both ? 111 : 0, -53, both ? 212 : 434);
            networkLabel.text = networkPage ? "Back" : "Network";
            // Name shares the bottom row: two buttons, or three with a level to rejoin.
            var bottom = new List<int> { Name };
            if (HasFriends) bottom.Add(Friends);
            if (showRejoin) bottom.Add(Rejoin);
            bottom.Add(Network);
            bottom.Add(Settings);
            buttons[AllowClothes].transform.GetChild(0).GetComponent<TextMeshProUGUI>().text = "Auto approve custom outfits: " + (AutoClothes ? "on" : "off");
            buttons[ForgetClothes].transform.GetChild(0).GetComponent<TextMeshProUGUI>().text = $"Forget approved outfits ({Outfits})";
            float step = (434 + 10) / (float)bottom.Count;
            for (int i = 0; i < bottom.Count; i++) Place(bottom[i], (i - (bottom.Count - 1) / 2f) * step, step - 10);
            if (networkPage) Place(Network, 111, 212);
            Place(Disconnect, 0, 434);
            nameLabel.text = PlayerName == "" ? "Set name" : PlayerName;
            var code = digits.PadRight(codeLength, '_');
            status.text = settingsPage ? AutoClothes ? "New outfits are approved as soon as you see them." : "New outfits stay hidden until you approve them on your wrist menu or beside the mirror." : detail ? gone ? "This room is gone." : (opened.Compatible ? $"{(opened.Friend ? "Friend, " : "")}{opened.Count} players{(opened.Joinable ? "" : ", full")}, {opened.Runs}" : (opened.Other ?? "Other version") + ", " + opened.Runs) + (opened.Where == "" ? "" : "\n" + opened.Where) :
                Describing && typed == "" ? "Tell others about your room, or just press Host." : namePage ? typed + "_" : friendPage ? friendStatus : networkPage ? NetworkMessage ?? (HasInternet ? "The internet needs no other app. Tailscale and LAN also work." : "Open the app, sign in, then select Use Tailscale.") : hostPage ? "Who can join?" : roomPage ? RoomMessage ?? "" : keypad ? (codeLength == 12 ? "Code   " + PrivateRoom.Group(code) : "Room code    " + code) : message;
            for (int i = 0; i < buttons.Length; i++)
            {
                var b = buttons[i];
                b.gameObject.SetActive(i == Settings ? showName : i >= Settings ? settingsPage : settingsPage ? false : i >= RoomJoin ? detail : detail ? false : i >= Friends ? i == Friends ? showName && HasFriends : i == HostFriends ? hostPage : friendPage && !namePage && (i >= FriendBack ? i != FriendsNewer && i != FriendsOlder || FriendPages > 1 : FriendAt(i) != null) :
                    friendPage && !namePage ? false : i >= Newer ? i == Internet ? networkPage && HasInternet : i >= HostPublic && i <= HostBack ? hostPage : roomPage && (i == Refresh ? net == "INTERNET" : Pages > 1) :
                    hostPage ? false : i > Name ? namePage : namePage ? false : i == Name ? showName : i >= KeepReward ? online && Asking : Asking && i != Disconnect ? false : i >= FirstRoom ? roomPage && (i >= RoomBack || RoomAt(i) != null) :
                    roomPage ? false : i == Network ? !online && !keypad :
                    i > Network ? networkPage : networkPage ? false :
                    i == Rejoin ? showRejoin : i == Disconnect ? online && !keypad :
                    i >= Host ? !keypad && !online : keypad);
                bool enabled = Enabled(i, online);
                usable[i] = enabled;
                b.color = !enabled ? HubStyle.Off : Stops(i) ? HubStyle.Stop : Goes(i) ? HubStyle.Go : Base;
                b.transform.GetChild(0).GetComponent<TextMeshProUGUI>().color = enabled && !(i >= FirstRoom && i < RoomBack && RoomAt(i)?.Joinable == false) ? Color.white : Color.gray;
            }
            if (!namePage) return;
            void Say(int key, string text) => buttons[key].transform.GetChild(0).GetComponent<TextMeshProUGUI>().text = text;
            Say(CancelName, describing ? "Back" : "Cancel");
            Say(SaveName, describing ? "Host" : "Save");
            foreach (char key in "-_") Say(KeyFor(key), Letter(KeyFor(key)).ToString());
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

        // A description needs other signs than a name.
        private char Letter(int key)
        {
            char letter = Keys[key - FirstKey];
            return !describing ? letter : letter == '-' ? upper ? '-' : ',' : letter == '_' ? upper ? '!' : '?' : letter;
        }

        private void Describe(int action)
        {
            hosting = action;
            hostPage = codeTyping = false;
            namePage = describing = true;
            typed = About;
            upper = typed == "";
        }

        // True once there is a new name to save.
        private bool Type(int key)
        {
            if (key == Name) { namePage = true; codeTyping = describing = false; typed = PlayerName; }
            else if (key == CancelName) { namePage = false; hostPage = describing && hosting != Host; }
            else if (key == ClearName) typed = "";
            else if (key == ShiftKey) { upper = !upper; return false; }
            else if (key == DeleteKey) typed = typed.Length == 0 ? "" : typed.Substring(0, typed.Length - 1);
            else if (key == SaveName && describing)
            {
                About = RoomAbout.Clean(typed);
                namePage = false;
                return true;
            }
            else if (key == SaveName && codeTyping)
            {
                TypedCode = typed;
                namePage = false;
                return true;
            }
            else if (key == SaveName)
            {
                PlayerName = RetubedCoop.PlayerName.Clean(typed);
                namePage = false;
                return true;
            }
            else if (typed.Length < (describing ? RoomAbout.Max : RetubedCoop.PlayerName.Max))
            {
                char letter = key == SpaceKey ? ' ' : Letter(key);
                typed += upper ? letter : char.ToLowerInvariant(letter);
            }
            // Each word starts with a capital unless Shift says otherwise.
            string end = typed.TrimEnd();
            upper = describing ? end == "" || ".!?".IndexOf(end[end.Length - 1]) >= 0 : codeTyping || typed.Length == 0 || typed[typed.Length - 1] == ' ';
            return false;
        }

        internal void ShowShopWait(string text)
        {
            pointer.Clear();
            status.text = text;
            foreach (var button in buttons) if (button) button.gameObject.SetActive(false);
        }

        public int Input(Player player, bool online, string message, int simulate = -1, bool canRejoin = false)
        {
            Draw(online, message, canRejoin);
            if (simulate >= 0 && !buttons[simulate].gameObject.activeSelf) return -1;
            if (simulate >= 0 && Enabled(simulate, online) && !ScreenPointer.TrialClick(buttons[simulate])) throw new InvalidOperationException("The ray missed the multiplayer screen.");
            int taken = pointer.Take();
            if (taken < 0) taken = pressed;
            pressed = -1;
            for (int i = 0; i < buttons.Length; i++)
            {
                var b = buttons[i];
                if (!b.gameObject.activeSelf || !Enabled(i, online)) continue;
                if (pointer.Over(i)) b.color = HubStyle.Hover;
                if (i != taken) continue;
                if (i == Friends) { friendPage = true; friendsPage = 0; break; }
                if (i == FriendBack) { friendPage = false; break; }
                if (i == FriendsNewer || i == FriendsOlder) { friendsPage += i == FriendsOlder ? 1 : -1; armed = -1; break; }
                if (i == AddFriend) { namePage = codeTyping = upper = true; describing = false; typed = ""; armed = -1; break; }
                if (i >= FirstFriend && i < FriendBack)
                {
                    if (armed != i - FirstFriend) { armed = i - FirstFriend; break; }
                    armed = -1;
                    return i;
                }
                if (i >= FirstRoom && i < RoomBack) { opened = RoomAt(i); gone = false; break; }
                if (i == Settings || i == SettingsBack) { settingsPage = i == Settings; break; }
                if (i == AllowClothes || i == ForgetClothes) return i;
                if (i == RoomClose) { opened = null; break; }
                if (i == RoomJoin) return i;
                if (Describes && (i == HostFriends || i == HostPublic || i == HostCode || i == Host && net != "INTERNET")) { Describe(i); break; }
                if (i == HostFriends) { hostPage = false; return i; }
                if (i == HostBack) { hostPage = false; break; }
                if (i == Newer || i == Older) { page += i == Older ? 1 : -1; ShowRooms(all); break; }
                if (i == HostPublic || i == HostCode) { hostPage = false; return i; }
                if (i >= Newer) return i;
                if (i >= Name)
                {
                    if (Type(i)) return describing ? hosting : codeTyping ? FriendCode : i;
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
                if (i == RoomBack) { roomPage = false; opened = null; break; }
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

        public void Dispose() { if (Now == this) Now = null; if (root) UnityEngine.Object.Destroy(root.gameObject); }
    }
}
