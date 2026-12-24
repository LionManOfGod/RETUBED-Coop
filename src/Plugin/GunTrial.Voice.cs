using System;
using System.Linq;
using Footlong;
using Footlong.SharedUI;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Both players talk by turns. Each uses the real Voice page to mute the other and
    // change the volume, and watches the other's head.
    internal sealed partial class GunTrial
    {
        private readonly bool talks = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUNS") == "voice";
        private int quarters, talkFrames;
        private float still, widest;
        private bool pageShown;
        internal Func<PlayerView> View;

        private bool CheckVoice(long now)
        {
            var voice = ProximityVoice.Current;
            var page = VoicePage.Current;
            if (thingsAt == 0)
            {
                thingsAt = partAt = now;
                PresencePlugin.TrialMicrophone();
                AudioListener.volume = 0;
                // Half a second of speech, short gaps, then a long silence.
                int sample = 0;
                voice.TrialSource = (pcm, at) =>
                {
                    long t = (at - thingsAt) % 12000;
                    if (part >= 5 || t > 9000 || t % 700 > 550) return false;
                    for (int i = 0; i < pcm.Length; i++, sample++)
                        pcm[i] = .15f * Mathf.Sin(2 * Mathf.PI * 300 * sample / VoicePacket.Rate);
                    return true;
                };
            }
            if (now - thingsAt > (page?.Page || part > 5 ? 60000 : 6000))
                throw new TimeoutException($"Voice trial stalled guest={guest} part={part} page={(bool)page?.Page} talk={talkFrames} still={still} quarters={quarters}");
            var view = View();
            if (view == null || !page?.Page && part < 6) return false;
            ulong other = session.Tracks.Keys.First();
            // Which ways the head has leaned, and whether it rests once the talking stops.
            var lean = view.Lean;
            if (voice.Level(other) > .02f && lean.magnitude > 5)
            {
                talkFrames++;
                quarters |= 1 << ((lean.x > 0 ? 1 : 0) + (lean.y > 0 ? 2 : 0));
                widest = Mathf.Max(widest, lean.magnitude);
            }
            still = voice.Level(other) > 0 || lean != Vector2.zero ? 0 : still + Time.unscaledDeltaTime;
            void Next(string what)
            {
                Debug.Log($"[Talk] PASS {what} frames={talkFrames} quarters={quarters} widest={widest:F1} gain={voice.TrialGain(other)}");
                part++;
                partAt = now;
                talkFrames = quarters = 0;
                widest = 0;
            }
            bool Shaken() => talkFrames > 20 && quarters == 15 && widest > 10 && widest < 30;
            var menu = Object.FindFirstObjectByType<WristMenuManager>(FindObjectsInactive.Include);
            var open = (GameObject)AccessTools.Field(typeof(WristMenuManager), "wristMenuOpen").GetValue(menu);
            switch (part)
            {
                case 0:
                    if (!Shaken() || voice.TrialGain(other) != 1) return false;
                    Next("the other player's head moves while they talk");
                    menu.enabled = false;
                    open.transform.SetParent(null, true);
                    open.transform.localScale = Vector3.one;
                    open.transform.SetPositionAndRotation(player.Head.position + Vector3.up * 1.2f, Quaternion.identity);
                    open.SetActive(true);
                    return false;
                case 1:
                    if (now - partAt < 700) return false;
                    if (!pageShown)
                    {
                        pageShown = true;
                        page.Handler.GetComponentsInChildren<WristMenuStateButton>(true).First(b => b.name == "Co-op voice tab")
                            .GetComponent<ReactiveButton>().DebugClick();
                        partAt = now;
                        return false;
                    }
                    if (!page.Page.gameObject.activeInHierarchy) throw new InvalidOperationException("The Voice tab opened nothing.");
                    var at = page.Page.transform;
                    StashPanel.Capture(at.position - at.forward * .33f, at, "voice-page.png");
                    page.Buttons["more0"].DebugClick();
                    page.Buttons["more0"].DebugClick();
                    page.Buttons["less0"].DebugClick();
                    if (session.VoiceVolume(other) != 125) throw new InvalidOperationException("Volume " + session.VoiceVolume(other));
                    Next("the page changes the volume");
                    return false;
                case 2:
                    if (voice.TrialGain(other) != 1.25f) return false;
                    page.Buttons["mute0"].DebugClick();
                    Next("playback follows the volume");
                    return false;
                case 3:
                    if (now - partAt < 300) { talkFrames = quarters = 0; return false; }
                    if (voice.TrialGain(other) > 0) throw new InvalidOperationException("Muted player still sounds.");
                    if (!Shaken()) return false;
                    var here = page.Page.transform;
                    StashPanel.Capture(here.position - here.forward * .33f, here, "voice-muted.png");
                    page.Buttons["mute0"].DebugClick();
                    Next("a muted player's head still moves");
                    return false;
                case 4:
                    if (still < .5f) return false;
                    Next("the head rests when the talking stops");
                    // Opens the real microphone for a moment. Nothing is kept or sent.
                    if (guest || Microphone.devices.Length == 0) return false;
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    voice.TrialMic(now, false);
                    Debug.Log($"[Talk] microphone devices={Microphone.devices.Length} open={voice.TrialOpen} ms={clock.ElapsedMilliseconds}");
                    return false;
                case 5:
                    if (voice.TrialOpen)
                    {
                        // One second of talking, half a second of rest, one more second.
                        long t = now - partAt - 1500;
                        if (t < 0) return false;
                        var press = System.Diagnostics.Stopwatch.StartNew();
                        voice.TrialMic(now, t < 1000 || t >= 1500);
                        slowest = System.Math.Max(slowest, press.ElapsedMilliseconds);
                        if (t < 2500) return false;
                        Debug.Log($"[Talk] microphone frames={voice.TrialFrames} slowest={slowest} ms");
                        if (voice.TrialFrames < 70 || voice.TrialFrames > 105 || slowest > 30) throw new InvalidOperationException("Microphone frames=" + voice.TrialFrames + " slowest=" + slowest);
                    }
                    else if (now - partAt < 1500) return false;
                    page.Dispose();
                    // The menu keeps working after the room closes.
                    if (page.Handler.CurrentState != WristMenuStateHandler.WristMenuState.Wearables) throw new InvalidOperationException("The menu stayed on Voice.");
                    page.Handler.CurrentState = WristMenuStateHandler.WristMenuState.Scene;
                    page.Handler.CurrentState = WristMenuStateHandler.WristMenuState.Wearables;
                    Next("the menu works after the tab is gone");
                    return false;
                default:
                    // The host also tests its microphone, and must be ready before the guest's next trial.
                    if (now - partAt < (guest ? 7000 : 1500)) return false;
                    open.SetActive(false);
                    menu.enabled = true;
                    Debug.Log("[Hand] PASS voice, page and talking heads");
                    return true;
            }
        }

        private long slowest;
    }
}
