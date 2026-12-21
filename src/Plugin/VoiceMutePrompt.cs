using System;
using System.Collections.Generic;
using Footlong;
using Footlong.PortCompat;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Input = Footlong.Input;

namespace RetubedCoop
{
    internal sealed class VoiceMutePrompt : IDisposable
    {
        private readonly VoiceMutePress press = new VoiceMutePress();
        private RectTransform panel;
        private TextMeshProUGUI label;

        internal void Update(PoseSession session, Dictionary<ulong, Transform[]> avatars,
            Transform head, InteractionHand right, long now)
        {
            var controller = right && !right.IsHoldingSomething ? right.ControllerRefTransform() : null;
            var input = Singleton<Input>.I;
            Vector3 ear = head.position + head.right * .18f;
            if (!controller || !input || (controller.position - ear).sqrMagnitude > .15f * .15f)
            {
                Hide();
                return;
            }

            ulong target = 0;
            Vector3 offset = default;
            float best = .985f; // About ten degrees from head forward.
            foreach (var pair in avatars)
            {
                if (!pair.Value[0] || !session.Tracks.TryGetValue(pair.Key, out var track) ||
                    now - track.ReceivedAt > 500) continue;
                Vector3 delta = pair.Value[0].position - head.position;
                float alignment = Vector3.Dot(head.forward, delta.normalized);
                if (alignment <= best) continue;
                target = pair.Key;
                offset = delta;
                best = alignment;
            }
            if (target == 0)
            {
                Hide();
                return;
            }

            if (!panel) CreatePanel();
            if (press.Toggle(target, input.GetButton(Input.XRKeyCode.Primary, right.xrHand)))
                session.ToggleVoiceMute(target);
            bool muted = session.IsVoiceMuted(target);
            label.text = muted ? "Muted   /   Primary to unmute" : "Voice on   /   Primary to mute";
            label.color = muted ? new Color(1f, .72f, .35f) : Color.white;
            float distance = offset.magnitude;
            panel.localScale = Vector3.one * (.0007f * distance);
            panel.SetPositionAndRotation(head.position + offset + Vector3.up * (.2f + .04f * distance),
                Quaternion.LookRotation(offset));
            panel.gameObject.SetActive(true);
        }

        private void CreatePanel()
        {
            var go = new GameObject("Local voice mute", typeof(RectTransform), typeof(Canvas), typeof(Image));
            panel = (RectTransform)go.transform;
            panel.sizeDelta = new Vector2(410, 48);
            go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            go.GetComponent<Image>().color = new Color(.025f, .05f, .075f);
            label = new GameObject("Voice", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            label.rectTransform.SetParent(panel, false);
            label.rectTransform.sizeDelta = panel.sizeDelta;
            label.fontSize = 26;
            label.alignment = TextAlignmentOptions.Center;
        }

        internal void Hide()
        {
            press.Toggle(0, false);
            if (panel && panel.gameObject.activeSelf) panel.gameObject.SetActive(false);
        }

        public void Dispose()
        {
            if (panel) UnityEngine.Object.Destroy(panel.gameObject);
        }
    }
}
