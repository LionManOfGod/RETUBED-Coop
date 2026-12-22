using Footlong;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RetubedCoop
{
    // A local wrist message only. No inventory actions, activity history or
    // dismiss button to interfere with freeing the original equipment.
    internal sealed class GearRecoveryPrompt : System.IDisposable
    {
        private RectTransform panel;

        private TextMeshProUGUI label;
        private const string GearText = "<color=#FFCA72><b>Reconnect paused</b></color>\n" +
            "Restore your original gear to reconnect.\n" +
            "Detach new accessories or free stuck gear.";
        private const string HostText = "<color=#FFCA72><b>Reconnecting to host</b></color>\n" +
            "Wait for the host before moving gear.\n" +
            "If the host stays offline, you'll return to the Hub.";
        internal bool HostNoticeVisible => panel && panel.gameObject.activeInHierarchy && label && label.text == HostText;

        internal void Update(Player player, bool blocked, bool desktopTrial, bool disconnected = false)
        {
            if ((!blocked && !disconnected) || !player || !player.Head || !player.LeftHand)
            {
                Hide();
                return;
            }

            var head = player.Head;
            var position = desktopTrial ? head.TransformPoint(new Vector3(-.20f,-.18f,.45f)) :
                player.LeftHand.position + head.up * .12f;
            var direction = position - head.position;
            float distance = direction.magnitude;
            if (distance < .15f || Vector3.Dot(direction, head.forward) <= 0)
            {
                Hide();
                return;
            }

            if (!panel) CreatePanel();
            string text = disconnected ? HostText : GearText;
            if (label.text != text) label.text = text;
            panel.localScale = Vector3.one * (.0007f * distance);
            panel.SetPositionAndRotation(position, Quaternion.LookRotation(direction, head.up));
            if (!panel.gameObject.activeSelf) panel.gameObject.SetActive(true);
        }

        private void CreatePanel()
        {
            var go = new GameObject("Co-op gear recovery", typeof(RectTransform), typeof(Canvas), typeof(Image));
            panel = (RectTransform)go.transform;
            panel.sizeDelta = new Vector2(580, 132);
            go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var background = go.GetComponent<Image>();
            background.color = new Color(.025f, .05f, .075f, .96f);
            background.raycastTarget = false;

            label = new GameObject("Reconnect", typeof(RectTransform), typeof(TextMeshProUGUI))
                .GetComponent<TextMeshProUGUI>();
            label.rectTransform.SetParent(panel, false);
            label.rectTransform.sizeDelta = panel.sizeDelta - new Vector2(28, 12);
            label.raycastTarget = false;
            label.fontSize = 24;
            label.alignment = TextAlignmentOptions.Center;
            label.color = Color.white;
        }

        private void Hide()
        {
            if (panel && panel.gameObject.activeSelf) panel.gameObject.SetActive(false);
        }

        public void Dispose()
        {
            Hide();
            if (panel) UnityEngine.Object.Destroy(panel.gameObject);
            panel = null;
            label = null;
        }
    }
}
