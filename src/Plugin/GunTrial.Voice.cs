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
            lowest = Mathf.Min(lowest, player.CurrentHealth);
            if (part == 5 && !hurt && !guest) { hurt = true; Handovers.TrialHurt?.Invoke(session.Tracks.Keys.First()); }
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
                    // One step per microphone, back to the default, then on to the first again.
                    var devices = Microphone.devices.Distinct().ToArray();
                    for (int i = 0; i <= devices.Length + 1; i++)
                    {
                        string expected = i % (devices.Length + 1) == 0 ? "" : devices[(i % (devices.Length + 1)) - 1];
                        if (PresencePlugin.TrialDevice != expected) throw new InvalidOperationException($"Microphone step {i} chose {PresencePlugin.TrialDevice}");
                        page.Buttons["device"].DebugClick();
                    }
                    page.Buttons["gear"].DebugClick();
                    if (PlayerView.PrintGear) throw new InvalidOperationException("The gear switch did nothing.");
                    page.Buttons["gear"].DebugClick();
                    if (!PlayerView.PrintGear) throw new InvalidOperationException("The gear switch stays off.");
                    page.Draw();
                    Debug.Log($"[Talk] PASS stepped through microphones={devices.Length}");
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
                    if (voice.TrialOpenDevice != Microphone.devices[0]) throw new InvalidOperationException("Opened " + voice.TrialOpenDevice);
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
                case 6:
                    if (!Reach(now)) return false;
                    if (!guest && RegenLoaded && PresencePlugin.Mended <= 0) throw new InvalidOperationException("Nobody was healed.");
                    if (guest && RegenLoaded && Mathf.Abs(player.CurrentHealth - player.MaxHealth * .5f) > .02f) throw new InvalidOperationException($"Healing stopped at {player.CurrentHealth} of {player.MaxHealth}.");
                    if (guest && lowest < player.MaxHealth && player.CurrentHealth <= lowest) throw new InvalidOperationException("The guest did not recover.");
                    Debug.Log($"[Hand] healing mended={PresencePlugin.Mended:F2} lowest={lowest:F2} now={player.CurrentHealth:F2}/{player.MaxHealth:F0}");
                    Next("hands met");
                    return false;
                default:
                    // The host also tests its microphone, and must be ready before the guest's next trial.
                    if (!guest && !CheckFading(now)) return false;
                    if (now - partAt < (guest ? 7000 : 1500)) return false;
                    if (guest && (PlayerView.Faded == 0 || player.CurrentHealth < player.MaxHealth)) throw new InvalidOperationException($"No marks faded here: {PlayerView.Faded}, health {player.CurrentHealth}.");
                    open.SetActive(false);
                    menu.enabled = true;
                    Debug.Log("[Hand] PASS voice, page and talking heads");
                    return true;
            }
        }

        private int fading;
        private float marks;

        // The host heals half of what the guest misses, then the rest, and looks at the guest's marks.
        private bool CheckFading(long now)
        {
            ulong other = session.Tracks.Keys.First();
            if (now - partAt < 1500 + fading * 900) return false;
            float shown = View().Marks;
            switch (fading)
            {
                case 0:
                    if (shown <= 1) throw new InvalidOperationException($"The guest shows no marks: {shown}.");
                    marks = shown;
                    Handovers.TrialHeal(other, .25f);
                    break;
                case 1:
                    if (shown > marks * .6f || shown < marks * .4f) throw new InvalidOperationException($"Half healed, the marks went from {marks} to {shown}.");
                    Debug.Log($"[Hand] marks {marks:F1}, half healed {shown:F1}");
                    Handovers.TrialHeal(other, 1);
                    break;
                case 2:
                    if (shown != 0) throw new InvalidOperationException($"Marks are left at full health: {shown}.");
                    Debug.Log("[Hand] PASS marks fade with healing and are gone at full health");
                    break;
                default: return true;
            }
            fading++;
            return false;
        }

        private long slowest;
        private bool hurt;
        private float lowest = float.MaxValue;
        private static bool RegenLoaded => BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("local.retubed.hitfeedback");

        // An empty hand waves through the other player's head, then their hand. Without a
        // headset the game's hand is switched off, so this steers it as the game does.
        private bool Reach(long now)
        {
            var hand = player.RightInteractionHand;
            if (!realFist)
            {
                AvatarSource.PrepareDesktopHands(player);
                realFist = hand.collider;
                if (!realFist) throw new InvalidOperationException("There is no hand to touch with.");
                realFist.transform.SetParent(null, true);
                realFist.gameObject.SetActive(true);
                PresencePlugin.TrialHeldBack = 0;
                PresencePlugin.Claps = PresencePlugin.Pats = 0;
                partAt = now;
                // It starts up in the next frame.
                return false;
            }
            float t = (now - partAt) / 1000f;
            var track = session.Tracks.First();
            session.Looks.TryGetValue(track.Key, out var look);
            Vector3 goal;
            if (t < 2.5f)
            {
                var head = track.Value.Latest.Head;
                goal = new Vector3(head.X, head.Y, head.Z);
            }
            else
            {
                Transform[] bones = null;
                if (look == null || !View().EmptyHand(1, track.Value.Latest, look, out bones) && !View().EmptyHand(0, track.Value.Latest, look, out bones))
                    throw new InvalidOperationException("The other player shows no empty hand.");
                goal = bones[12].position;
            }
            // Two passes a second, from half a metre above to half a metre below.
            goal += Vector3.up * (.5f * Mathf.Cos(t * 2 * Mathf.PI));
            realFist.isHoldingObject = false;
            realFist.MoveTo(goal, Quaternion.identity);
            realFist.ExecuteFixedUpdate();
            if (t < 5) return false;
            Debug.Log($"[Hand] touches pats={PresencePlugin.Pats} claps={PresencePlugin.Claps} heldBack={PresencePlugin.TrialHeldBack:F2}");
            if (PresencePlugin.Pats == 0 || PresencePlugin.Claps == 0 || PresencePlugin.TrialHeldBack < .02f) throw new InvalidOperationException("A hand went through the other player.");
            return true;
        }
    }
}
