using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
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
    // A Co-op tab in the wrist menu, copied from the game's own tab, page and buttons.
    // It sets this player's microphone, what clothes show, and how loud each other player sounds here.
    internal sealed class VoicePage : IDisposable
    {
        private const State Voice = (State)40;
        private const int Rows = 3;

        private sealed class Row
        {
            internal TMP_Text Name, Volume, Mute, Clothes, Remove, Friend;
            internal GameObject[] Parts;
            internal ulong Id;
        }

        private readonly PoseSession session;
        private readonly ProximityVoice voice;
        private readonly ConfigEntry<MicMode> microphone;
        private readonly ConfigEntry<string> device;
        private readonly ConfigEntry<bool> printGear, custom, tags, body;
        private readonly Row[] rows = new Row[Rows];
        private WristMenuStateHandler handler;
        private WristMenuPage page;
        private WristMenuStateButton tab;
        private GameObject divider;
        private readonly Func<string> roomText;
        private TMP_Text mic, source, gear, figure, clothes, names, note, room;
        private TMP_Text[] crowded = new TMP_Text[0];
        private long nextLook;
        private bool failed;
        internal WristMenuStateHandler Handler => handler;
        internal WristMenuPage Page => page;
        internal readonly Dictionary<string, ReactiveButton> Buttons = new Dictionary<string, ReactiveButton>();
        internal static VoicePage Current { get; private set; }

        internal VoicePage(PoseSession session, ProximityVoice voice, ConfigEntry<MicMode> microphone, ConfigEntry<string> device, ConfigEntry<bool> printGear, ConfigEntry<bool> custom, ConfigEntry<bool> tags, ConfigEntry<bool> body, Func<string> roomText)
        {
            this.body = body;
            this.printGear = printGear;
            this.custom = custom;
            this.tags = tags;
            this.roomText = roomText;
            this.session = session;
            this.voice = voice;
            this.microphone = microphone;
            this.device = device;
            Current = this;
        }

        internal void Update(long now)
        {
            if (failed) return;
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
                page.State = Voice;
                var layout = copy.GetComponentInChildren<VerticalLayoutGroup>(true);
                var canvas = layout.transform.parent;
                Object.DestroyImmediate(layout.gameObject);

                mic = Press(button, canvas, "mic", 0, 38.5f, 86, 7, NextMode);
                source = Press(button, canvas, "device", 0, 31, 86, 7, NextDevice);
                gear = Press(button, canvas, "gear", -21.75f, 23, 42.5f, 7, () => printGear.Value = !printGear.Value);
                figure = Press(button, canvas, "figure", 21.75f, 23, 42.5f, 7, () => body.Value = !body.Value);
                clothes = Press(button, canvas, "clothes", -21.75f, 15.5f, 42.5f, 7, () => custom.Value = !custom.Value);
                names = Press(button, canvas, "names", 21.75f, 15.5f, 42.5f, 7, () => tags.Value = !tags.Value);
                gear.fontSize = figure.fontSize = clothes.fontSize = names.fontSize = 4.6f;
                // Windows names run long, such as "Headset Microphone (Oculus Virtual Audio Device)".
                source.enableAutoSizing = true;
                source.fontSizeMin = 3;
                source.fontSizeMax = 5.5f;
                source.textWrappingMode = TextWrappingModes.NoWrap;
                source.overflowMode = TextOverflowModes.Ellipsis;
                note = Label(text, canvas, "", 0, 9.5f, 88, 4, 3.6f, TextAlignmentOptions.Center);
                // The last row is free whenever somebody can still join.
                room = Label(text, canvas, "", 0, 2 - (Rows - 1) * 17.5f, 88, 8, 4.5f, TextAlignmentOptions.Center);
                for (int i = 0; i < Rows; i++)
                {
                    var row = rows[i] = new Row();
                    float y = 1 - i * 17.5f;
                    var name = Label(text, canvas, "", -14, y + 5, 58, 7, 5, TextAlignmentOptions.Left);
                    row.Name = name;
                    name.enableAutoSizing = true;
                    name.fontSizeMin = 3;
                    name.fontSizeMax = 5;
                    name.textWrappingMode = TextWrappingModes.NoWrap;
                    var less = Press(button, canvas, "less" + i, -38, y - 3.5f, 10, 9, () => session.StepVoiceVolume(row.Id, -1));
                    less.text = "-";
                    row.Volume = Label(text, canvas, "", -24, y - 3.5f, 17, 9, 5, TextAlignmentOptions.Center);
                    var more = Press(button, canvas, "more" + i, -10, y - 3.5f, 10, 9, () => session.StepVoiceVolume(row.Id, 1));
                    more.text = "+";
                    row.Mute = Press(button, canvas, "mute" + i, 30, y - 3.5f, 28, 9, () => session.ToggleVoiceMute(row.Id));
                    row.Clothes = Press(button, canvas, "clothes" + i, 30, y + 5, 28, 7, () => Clothes.TogglePlain(row.Id));
                    row.Clothes.fontSize = 3.8f;
                    row.Friend = Press(button, canvas, "friend" + i, 5.5f, y - 3.5f, 18, 9, () => Friendship.Toggle(session, row.Id));
                    row.Friend.fontSize = 3.6f;
                    row.Remove = Press(button, canvas, "remove" + i, 5, y + 5, 18, 7, () => EpicNet.Remove(session.RouteOf(row.Id)));
                    row.Remove.fontSize = 3.8f;
                    row.Remove.text = "Remove";
                    row.Parts = new[] { name.gameObject, Buttons["clothes" + i].gameObject, Buttons["less" + i].gameObject, row.Volume.gameObject,
                        Buttons["more" + i].gameObject, Buttons["mute" + i].gameObject };
                }

                var bar = original.transform.parent;
                tab = Object.Instantiate(original, shelf.transform);
                tab.name = "Co-op voice tab";
                AccessTools.Field(typeof(WristMenuStateButton), "_wristMenuState").SetValue(tab, Voice);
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
            Debug.Log("[Voice] Wrist menu page ready.");
        }

        // A copied button must not keep the job the original had. Its hover effect may stay.
        private static void Quiet(ReactiveButton button)
        {
            button.OnClick = new UnityEvent();
            if (button.TryGetComponent<Button>(out var plain)) plain.onClick = new Button.ButtonClickedEvent();
        }

        // Keeps the look, drops whatever would translate the text back.
        private static void Plain(TMP_Text label)
        {
            foreach (var extra in label.GetComponents<MonoBehaviour>())
                if (extra != label) Object.DestroyImmediate(extra);
        }

        private static void Place(Transform item, Transform parent, float x, float y, float w, float h)
        {
            var rect = (RectTransform)item;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = new Vector2(w, h);
            rect.localPosition = new Vector3(x, y, -3);
        }

        private static TMP_Text Label(TextMeshProUGUI source, Transform parent, string value, float x, float y, float w, float h,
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

        private TMP_Text Press(ReactiveButton source, Transform parent, string key, float x, float y, float w, float h, UnityAction act)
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
            label.enableAutoSizing = false;
            label.fontSize = 5.5f;
            label.alignment = TextAlignmentOptions.Center;
            Place(copy.transform, parent, x, y, w, h);
            return label;
        }

        private void NextMode()
        {
            voice.Retry();
            microphone.Value = microphone.Value == MicMode.HoldLeftStick ? MicMode.AlwaysOn :
                microphone.Value == MicMode.AlwaysOn ? MicMode.Off : MicMode.HoldLeftStick;
        }

        // The Windows default comes first, then each microphone Windows lists.
        private void NextDevice()
        {
            // Two of the same model can share a name, which Unity cannot tell apart.
            var devices = Microphone.devices.Distinct().ToArray();
            int next = Array.IndexOf(devices, device.Value) + 1;
            device.Value = next < devices.Length ? devices[next] : "";
            voice.Retry();
        }

        private static void Show(TMP_Text label, string value) { if (label.text != value) label.text = value; }

        internal void Draw()
        {
            var mode = microphone.Value;
            Show(mic, mode == MicMode.HoldLeftStick ? "Mic: hold left stick to talk" : mode == MicMode.AlwaysOn ? "Mic: always on" : "Mic: off");
            Show(source, device.Value == "" ? "Windows default microphone" : device.Value);
            Show(gear, printGear.Value ? "Outfit on rigs, packs: on" : "Outfit on rigs, packs: off");
            Show(figure, body.Value ? "See own body: on" : "See own body: off");
            Show(clothes, custom.Value ? "All custom clothes: shown" : "All custom clothes: hidden");
            Show(names, tags.Value ? "Name tags: on" : "Name tags: off");
            Show(note, voice.Broken ? "Microphone not working. Try another." : voice.Sending ? "<color=#5CF08A>They can hear you</color>" :
                mode == MicMode.Off ? "Nobody can hear you" : voice.DeviceMissing ? "Not connected. Using the Windows default." : "Not sending");
            Show(room, session.Tracks.Count < Rows ? roomText() : "");
            int count = 0;
            foreach (ulong id in session.Tracks.Keys.Where(session.Teammate).OrderBy(k => k))
            {
                if (count == Rows) break;
                var row = rows[count++];
                row.Id = id;
                bool muted = session.IsVoiceMuted(id);
                string name = session.NameOf(id) ?? (session.Tracks.Count == 1 ? "Other player" : "Player " + (count + 1));
                Show(row.Name, voice.Level(id) > .008f ? "<color=#5CF08A>" + name + " (talking)</color>" : name);
                Show(row.Volume, muted ? "Muted" : session.VoiceVolume(id) + "%");
                Show(row.Mute, muted ? "Unmute" : "Mute");
                bool known = session.CodeOf(id) != null;
                var add = Buttons["friend" + (count - 1)].gameObject;
                if (add.activeSelf != known) add.SetActive(known);
                Show(row.Friend, Friendship.Is(session, id) ? "Friend" : "Add friend");
                bool host = EpicNet.Hosting;
                var kick = Buttons["remove" + (count - 1)].gameObject;
                if (kick.activeSelf != host) kick.SetActive(host);
                float width = host ? 38 : 58;
                if (row.Name.rectTransform.sizeDelta.x != width) Place(row.Name.transform, row.Name.transform.parent, host ? -24 : -14, 6 - (count - 1) * 17.5f, width, 7);
                Show(row.Clothes, !custom.Value ? "All hidden" : Clothes.IsPlain(id) ? "Default outfit" : "Own outfit");
            }
            for (int i = count; i < Rows; i++) { Buttons["remove" + i].gameObject.SetActive(false); Buttons["friend" + i].gameObject.SetActive(false); }
            for (int i = 0; i < Rows; i++)
                foreach (var part in rows[i].Parts)
                    if (part.activeSelf != i < count) part.SetActive(i < count);
        }

        private void Remove()
        {
            if (handler)
            {
                // The menu outlives the room, so it must forget the tab first.
                if (tab)
                {
                    var follow = (Action<State>)Delegate.CreateDelegate(typeof(Action<State>), tab,
                        AccessTools.Method(typeof(WristMenuStateButton), "HandleStateChange"));
                    handler.OnStateChange = (Action<State>)Delegate.Remove(handler.OnStateChange, follow);
                }
                if (handler.CurrentState == Voice) handler.CurrentState = State.Wearables;
                if (page) Field<List<WristMenuPage>>(handler, "_pages").Remove(page);
            }
            foreach (var each in crowded) if (each) each.textWrappingMode = TextWrappingModes.Normal;
            crowded = new TMP_Text[0];
            if (tab) Object.Destroy(tab.gameObject);
            if (divider) Object.Destroy(divider);
            if (page) Object.Destroy(page.gameObject);
            Buttons.Clear();
        }

        public void Dispose()
        {
            if (Current == this) Current = null;
            Remove();
        }
    }
}
