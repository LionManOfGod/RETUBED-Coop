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

namespace RetubedCoop
{
    // The Co-op tab while in a room. It sets this player's microphone, what clothes show, and how loud each other player sounds here.
    internal sealed class VoicePage : WristTab
    {
        private const int Rows = 3;

        private sealed class Row
        {
            internal TMP_Text Name, Volume, Mute, Clothes, Get, Remove, Friend;
            internal GameObject[] Parts;
            internal ulong Id;
        }

        private readonly PoseSession session;
        private ProximityVoice voice;
        internal void VoiceGone() => voice = null;
        private readonly ConfigEntry<MicMode> microphone;
        private readonly ConfigEntry<string> device;
        private readonly ConfigEntry<bool> printGear, custom, tags, body;
        private readonly Row[] rows = new Row[Rows];
        private readonly Func<string> roomText, leaveText;
        private readonly Action leave;
        private float sureUntil;
        private TMP_Text leaving;
        private TMP_Text question;
        private TMP_Text mic, source, gear, figure, clothes, names, note, room;
        // The button for more players than there are rows.
        private TMP_Text next;
        private int first;
        internal static bool TrialNext;
        internal static VoicePage Current { get; private set; }

        internal VoicePage(PoseSession session, ProximityVoice voice, ConfigEntry<MicMode> microphone, ConfigEntry<string> device, ConfigEntry<bool> printGear, ConfigEntry<bool> custom, ConfigEntry<bool> tags, ConfigEntry<bool> body, Func<string> roomText, Action leave, Func<string> leaveText)
        {
            this.body = body;
            this.printGear = printGear;
            this.custom = custom;
            this.tags = tags;
            this.roomText = roomText;
            this.leave = leave;
            this.leaveText = leaveText;
            this.session = session;
            this.voice = voice;
            this.microphone = microphone;
            this.device = device;
            Current = this;
        }

        protected override void Fill(ReactiveButton button, TextMeshProUGUI text, Transform canvas)
        {
            mic = Press(button, canvas, "mic", -14.5f, 38.5f, 57, 7, NextMode);
            mic.fontSizeMax = 5;
            leaving = Press(button, canvas, "leave", 29, 38.5f, 28, 7, AskLeave);
            leaving.fontSizeMax = 4.6f;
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
            room.enableAutoSizing = true;
            room.fontSizeMin = 2.8f;
            room.fontSizeMax = 4.5f;
            room.textWrappingMode = TextWrappingModes.Normal;
            question = Label(text, canvas, "", 0, 29.5f, 86, 11, 4.2f, TextAlignmentOptions.Center);
            question.enableAutoSizing = true;
            question.fontSizeMin = 2.8f;
            question.fontSizeMax = 4.2f;
            question.textWrappingMode = TextWrappingModes.Normal;
            Press(button, canvas, "keep", -21.75f, 18, 42.5f, 9, () => HubStation.Now?.Press(HubStation.KeepReward)).text = "Add to my save";
            Press(button, canvas, "refuse", 21.75f, 18, 42.5f, 9, () => HubStation.Now?.Press(HubStation.RefuseReward)).text = "Leave with host";
            next = Press(button, canvas, "next", 0, -46.5f, 60, 6, () => first += Rows);
            next.fontSizeMax = 4.4f;
            for (int i = 0; i < Rows; i++)
            {
                var row = rows[i] = new Row();
                float y = 1 - i * 17.5f;
                var name = Label(text, canvas, "", -24, y + 5, 38, 7, 5, TextAlignmentOptions.Left);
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
                row.Mute = Press(button, canvas, "mute" + i, 22.5f, y - 3.5f, 13, 9, () => session.ToggleVoiceMute(row.Id));
                row.Mute.fontSize = 3.6f;
                row.Clothes = Press(button, canvas, "clothes" + i, 33, y + 5, 22, 7, () => Clothes.Toggle(row.Id));
                row.Clothes.fontSize = 3.4f;
                row.Get = Press(button, canvas, "get" + i, 8.5f, y + 5, 24, 7, () => TakeOutfit(row.Id));
                row.Get.fontSize = 3.6f;
                row.Friend = Press(button, canvas, "friend" + i, 5.5f, y - 3.5f, 18, 9, () => Friendship.Toggle(session, row.Id));
                row.Friend.fontSize = 3.6f;
                row.Remove = Press(button, canvas, "remove" + i, 37, y - 3.5f, 14, 9, () => { if (EpicNet.Hosting) EpicNet.Remove(session.RouteOf(row.Id)); else session.PullLever(new PoseSession.LeverPull(PoseSession.Lever.Remove, (uint)row.Id, (uint)(row.Id >> 32))); });
                row.Remove.fontSize = 3.6f;
                row.Remove.text = "Remove";
                row.Parts = new[] { name.gameObject, Buttons["less" + i].gameObject, row.Volume.gameObject,
                    Buttons["more" + i].gameObject, Buttons["mute" + i].gameObject };
            }
        }

        // The first press keeps their outfit, the second puts it on.
        private static void TakeOutfit(ulong id)
        {
            string outfit = Clothes.IdOf(id);
            if (outfit == null || outfit == Clothes.OwnId) return;
            if (Clothes.IsSaved(outfit)) Clothes.Wear(outfit);
            else Clothes.Get(id);
        }

        // Two presses, so that nobody leaves by accident.
        private void AskLeave()
        {
            if (Time.unscaledTime < sureUntil) { sureUntil = 0; leave(); return; }
            sureUntil = Time.unscaledTime + 5;
        }

        private void NextMode()
        {
            voice?.Retry();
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
            voice?.Retry();
        }

        internal override void Draw()
        {
            bool sure = Time.unscaledTime < sureUntil;
            Show(leaving, sure ? "<color=#FF9A5C>Press again</color>" : "Leave room");
            var mode = microphone.Value;
            Show(mic, mode == MicMode.HoldLeftStick ? "Mic: hold left stick to talk" : mode == MicMode.AlwaysOn ? "Mic: always on" : "Mic: off");
            Show(source, device.Value == "" ? "Windows default microphone" : device.Value);
            Show(gear, printGear.Value ? "Outfit on gear: on" : "Outfit on gear: off");
            Show(figure, body.Value ? "See own body: on" : "See own body: off");
            Show(clothes, custom.Value ? "Auto approve outfits: on" : "Auto approve outfits: off");
            Show(names, tags.Value ? "Name tags: on" : "Name tags: off");
            Show(note, sure ? leaveText() : voice == null ? "Voice chat is not working. Join again to retry." : voice.Broken ? "Microphone not working. Try another." : voice.Sending ? "<color=#5CF08A>They can hear you</color>" :
                mode == MicMode.Off ? "Nobody can hear you" : voice.DeviceMissing ? "Not connected. Using the Windows default." : "Not sending");
            // The Hub's screen asks before a very large reward goes into this save. The answer counts from here too.
            var hub = HubStation.Now;
            bool asked = hub != null && hub.Visible && hub.Asking;
            foreach (string key in new[] { "keep", "refuse" }) if (Buttons[key].gameObject.activeSelf != asked) Buttons[key].gameObject.SetActive(asked);
            foreach (string key in new[] { "device", "gear", "figure", "clothes", "names" }) if (Buttons[key].gameObject.activeSelf == asked) Buttons[key].gameObject.SetActive(!asked);
            Show(question, asked ? hub.Status : "");
            Show(room, roomText());
            int count = 0;
            var people = session.Tracks.Keys.Where(id => session.Teammate(id) && !session.IsServer(id)).OrderBy(k => k).ToArray();
            if (first >= people.Length) first = 0;
            bool more = people.Length > Rows || TrialNext;
            var turn = Buttons["next"].gameObject;
            if (turn.activeSelf != more) turn.SetActive(more);
            if (more) Show(next, $"Players {first + 1} to {System.Math.Min(first + Rows, people.Length)} of {people.Length}. Next");
            // Below the players, or in one line at the very bottom.
            int used = System.Math.Min(people.Length, Rows);
            float top = used == Rows ? -49.5f : 9 - used * 17.5f - (used == 0 ? 2 : 0), low = used == Rows ? -54 : -43;
            Place(room.transform, room.transform.parent, 0, (top + low) / 2, 88, top - low);
            foreach (ulong id in people.Skip(first))
            {
                if (count == Rows) break;
                var row = rows[count++];
                row.Id = id;
                bool muted = session.IsVoiceMuted(id);
                string name = session.NameOf(id) ?? (session.Others == 1 ? "Other player" : "Player " + (first + count + 1));
                Show(row.Name, voice?.Level(id) > .004f ? "<color=#5CF08A>" + name + " (talking)</color>" : name);
                Show(row.Volume, muted ? "Muted" : session.VoiceVolume(id) + "%");
                Show(row.Mute, muted ? "Unmute" : "Mute");
                bool known = session.CodeOf(id) != null;
                var add = Buttons["friend" + (count - 1)].gameObject;
                if (add.activeSelf != known) add.SetActive(known);
                Show(row.Friend, Friendship.Is(session, id) ? "Friend" : "Add friend");
                bool host = EpicNet.Hosting ? id != session.LeaderId : session.MayPull && !session.Server && EpicNet.LobbyId != null && id != session.HostId;
                var kick = Buttons["remove" + (count - 1)].gameObject;
                if (kick.activeSelf != host) kick.SetActive(host);
                string outfit = Clothes.IdOf(id);
                foreach (string key in new[] { "clothes", "get" })
                {
                    var part = Buttons[key + (count - 1)].gameObject;
                    if (part.activeSelf != (outfit != null)) part.SetActive(outfit != null);
                }
                if (outfit == null) continue;
                Show(row.Clothes, Clothes.IsHidden(id) ? "Outfit: hidden" : "Outfit: shown");
                Show(row.Get, Clothes.OwnId == outfit ? "You wear it" : Clothes.IsSaved(outfit) ? "Wear outfit" : "Get outfit");
            }
            for (int i = count; i < Rows; i++) foreach (string key in new[] { "remove", "friend", "clothes", "get" }) Buttons[key + i].gameObject.SetActive(false);
            for (int i = 0; i < Rows; i++)
                foreach (var part in rows[i].Parts)
                    if (part.activeSelf != i < count) part.SetActive(i < count);
        }

        public override void Dispose()
        {
            if (Current == this) Current = null;
            base.Dispose();
        }
    }
}
