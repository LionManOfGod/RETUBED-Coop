using System;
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
        private readonly Image[] buttons = new Image[Rejoin + 1];
        private readonly TextMeshProUGUI status;
        private bool pressed, keypad;
        private string digits = "";
        public const int Host = 12, Join = 13, Disconnect = 14, Range = 15, LargeRange = 16, Rejoin = 17;
        private readonly int codeLength;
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
            root.sizeDelta = new Vector2(480, 480);
            root.localScale = Vector3.one * .0012f;
            root.SetPositionAndRotation(floor + Vector3.up * 1.32f + Vector3.Cross(Vector3.up, forward) * 1.05f +
                forward * .45f, Quaternion.LookRotation(-forward));
            Text(-1, 0, 191, 440, 50, internet ? "CO-OP   /   TAILSCALE" : "MULTIPLAYER   /   LAN", 30);
            status = Text(-1, 0, 137, 448, 50, "", 23);
            for (int i = 0; i < 12; i++)
                Text(i, (i % 3 - 1) * 148, 65 - i / 3 * 80, 136, 68,
                    i == 9 ? "Back" : i == 10 ? "0" : i == 11 ? "Join" : (i + 1).ToString(), 26);
            Text(Host, 0, 50, 434, 84, "Host", 30);
            Text(Join, 0, -53, 434, 84, "Join", 30);
            Text(Disconnect, 0, -156, 434, 84, "Disconnect", 30);
            Text(Range, 0, 50, 434, 84, "Sandbox   /   Range", 27);
            Text(LargeRange, 0, -53, 434, 84, "Sandbox   /   Large range", 27);
            Text(Rejoin, 0, -156, 434, 84, "Rejoin level", 30);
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

        private bool Enabled(int index, bool online)
        {
            if (index == Disconnect || index == Range || index == LargeRange) return online;
            return !online && (index != 11 || digits.Length == codeLength);
        }

        private void Draw(bool online, string message, bool ranges = false, bool canRejoin = false)
        {
            bool showRejoin = canRejoin && !online && !keypad && !ranges;
            var code = digits.PadRight(codeLength, '_');
            status.text = keypad ? (codeLength == 12 ? "Code   " + PrivateRoom.Group(code) : "Room code    " + code) : message;
            for (int i = 0; i < buttons.Length; i++)
            {
                var b = buttons[i];
                b.gameObject.SetActive(i == Rejoin ? showRejoin : i == Disconnect ? !keypad && !showRejoin :
                    i >= Range ? ranges : i >= Host ? !keypad && !ranges : keypad);
                bool enabled = Enabled(i, online);
                b.color = !enabled ? new Color(.065f,.09f,.12f) : i == Disconnect ?
                    new Color(.54f,.14f,.13f) : i == Host || i == 11 ? new Color(.015f,.39f,.32f) : Base;
                b.transform.GetChild(0).GetComponent<TextMeshProUGUI>().color = enabled ? Color.white : Color.gray;
            }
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
                if (i == Host || i >= Disconnect) return i;
                if (i == Join) { keypad = true; digits = ""; }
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
