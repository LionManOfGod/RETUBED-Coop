using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.SharedUI;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using State = Footlong.WristMenuStateHandler.WristMenuState;

namespace RetubedCoop
{
    // The Co-op tab in the wrist menu, copied from the game's own tab, page and buttons.
    // In a room it is the VoicePage, otherwise the RoomPage.
    internal abstract class WristTab : IDisposable
    {
        private const State Own = (State)40;
        private static float stay;
        private static WristTab current;
        private WristMenuStateHandler handler;
        private WristMenuPage page;
        private WristMenuStateButton tab;
        private GameObject divider;
        private TMP_Text[] crowded = new TMP_Text[0];
        private long nextLook;
        private bool failed;
        internal WristMenuStateHandler Handler => handler;
        internal WristMenuPage Page => page;
        internal bool Open => page && page.gameObject.activeInHierarchy;
        internal readonly Dictionary<string, ReactiveButton> Buttons = new Dictionary<string, ReactiveButton>();
        protected abstract void Fill(ReactiveButton button, TextMeshProUGUI text, Transform canvas);
        internal abstract void Draw();

        internal void Update(long now)
        {
            if (failed || current != null && current != this) return; // The old tab has to be gone first.
            if (!page)
            {
                if (now < nextLook) return;
                nextLook = now + 1000;
                var menu = Object.FindFirstObjectByType<WristMenuManager>();
                if (!menu) return;
                try { Build(menu); }
                catch (Exception error)
                {
                    failed = true;
                    Debug.LogWarning("Co-op voice page unavailable. " + error);
                    Remove();
                    return;
                }
            }
            if (page.gameObject.activeInHierarchy) Draw();
        }

        private static T Field<T>(object owner, string name) => (T)AccessTools.Field(owner.GetType(), name).GetValue(owner);

        private void Build(WristMenuManager menu)
        {
            current = this;
            var open = Field<GameObject>(menu, "wristMenuOpen");
            handler = open.GetComponentInChildren<WristMenuStateHandler>(true);
            var pages = Field<List<WristMenuPage>>(handler, "_pages");
            var scene = pages.OfType<WristMenuScenePage>().First();
            var tabs = open.GetComponentsInChildren<WristMenuStateButton>(true);
            var original = tabs.First(t => Field<State>(t, "_wristMenuState") == State.Scene);
            var button = scene.GetComponentsInChildren<ReactiveButton>(true).First();
            var text = scene.GetComponentsInChildren<TextMeshProUGUI>(true).First(t => !t.GetComponentInParent<ReactiveButton>(true));

            // Nothing on the copy may run before it is stripped.
            var shelf = new GameObject("Co-op voice parts");
            shelf.SetActive(false);
            try
            {
                var copy = Object.Instantiate(scene.gameObject, shelf.transform);
                Object.DestroyImmediate(copy.GetComponent<WristMenuScenePage>());
                copy.name = "Co-op voice";
                copy.SetActive(false);
                page = copy.AddComponent<WristMenuPage>();
                page.State = Own;
                var layout = copy.GetComponentInChildren<VerticalLayoutGroup>(true);
                var canvas = layout.transform.parent;
                Object.DestroyImmediate(layout.gameObject);

                Fill(button, text, canvas);

                var bar = original.transform.parent;
                tab = Object.Instantiate(original, shelf.transform);
                tab.name = "Co-op voice tab";
                AccessTools.Field(typeof(WristMenuStateButton), "_wristMenuState").SetValue(tab, Own);
                Quiet(tab.GetComponent<ReactiveButton>());
                var label = tab.GetComponentInChildren<TMP_Text>(true);
                Plain(label);
                label.text = "Co-op";
                var line = bar.Cast<Transform>().LastOrDefault(t => t.name.StartsWith("Divider"));
                if (line) { divider = Object.Instantiate(line.gameObject, bar); divider.name = "Co-op voice divider"; }
                // Four tabs are narrower than three. Their one-word names must not wrap.
                crowded = bar.GetComponentsInChildren<TMP_Text>(true).Where(t => t.textWrappingMode == TextWrappingModes.Normal).ToArray();
                foreach (var each in crowded) each.textWrappingMode = TextWrappingModes.NoWrap;
                tab.transform.SetParent(bar, false);

                copy.transform.SetParent(scene.transform.parent, false);
                pages.Add(page);
            }
            finally { Object.Destroy(shelf); }
            // Whoever had this tab open when the room opened or closed still has it.
            if (Time.unscaledTime < stay) handler.CurrentState = Own;
            stay = 0;
            Debug.Log($"[Voice] Wrist menu page ready. {GetType().Name}");
        }

        // A copied button must not keep the job the original had. Its hover effect may stay.
        protected static void Quiet(ReactiveButton button)
        {
            button.OnClick = new UnityEvent();
            if (button.TryGetComponent<Button>(out var plain)) plain.onClick = new Button.ButtonClickedEvent();
        }

        // Keeps the look, drops whatever would translate the text back.
        protected static void Plain(TMP_Text label)
        {
            foreach (var extra in label.GetComponents<MonoBehaviour>())
                if (extra != label) Object.DestroyImmediate(extra);
        }

        protected static void Place(Transform item, Transform parent, float x, float y, float w, float h)
        {
            var rect = (RectTransform)item;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = new Vector2(w, h);
            rect.localPosition = new Vector3(x, y, -3);
        }

        protected static TMP_Text Label(TextMeshProUGUI source, Transform parent, string value, float x, float y, float w, float h,
            float size, TextAlignmentOptions align)
        {
            var label = Object.Instantiate(source, parent);
            Plain(label);
            label.gameObject.SetActive(true);
            label.raycastTarget = false;
            label.enableAutoSizing = false;
            label.fontSize = size;
            label.alignment = align;
            label.text = value;
            Place(label.transform, parent, x, y, w, h);
            return label;
        }

        protected TMP_Text Press(ReactiveButton source, Transform parent, string key, float x, float y, float w, float h, UnityAction act)
        {
            var copy = Object.Instantiate(source, parent);
            copy.name = "Co-op " + key;
            copy.gameObject.SetActive(true);
            var button = copy;
            Quiet(button);
            button.OnClick.AddListener(act);
            Buttons[key] = button;
            var label = copy.GetComponentInChildren<TMP_Text>(true);
            Plain(label);
            // Long text gets smaller. A second line would lie on the next button.
            label.enableAutoSizing = true;
            label.fontSizeMin = 3;
            label.fontSizeMax = 5.5f;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.alignment = TextAlignmentOptions.Center;
            Place(copy.transform, parent, x, y, w, h);
            return label;
        }

        protected static void Show(TMP_Text label, string value) { if (label.text != value) label.text = value; }

        private void Remove()
        {
            if (current == this) current = null;
            if (handler)
            {
                // The menu outlives the room, so it must forget the tab first.
                if (tab)
                {
                    var follow = (Action<State>)Delegate.CreateDelegate(typeof(Action<State>), tab,
                        AccessTools.Method(typeof(WristMenuStateButton), "HandleStateChange"));
                    handler.OnStateChange = (Action<State>)Delegate.Remove(handler.OnStateChange, follow);
                }
                if (handler.CurrentState == Own) { handler.CurrentState = State.Wearables; stay = Time.unscaledTime + 5; }
                if (page) Field<List<WristMenuPage>>(handler, "_pages").Remove(page);
            }
            foreach (var each in crowded) if (each) each.textWrappingMode = TextWrappingModes.Normal;
            crowded = new TMP_Text[0];
            if (tab) Object.Destroy(tab.gameObject);
            if (divider) Object.Destroy(divider);
            if (page) Object.Destroy(page.gameObject);
            Buttons.Clear();
        }

        public virtual void Dispose() => Remove();
    }
}
