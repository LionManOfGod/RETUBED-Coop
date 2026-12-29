using System;
using System.Collections.Generic;
using Footlong;
using UnityEngine;
using Object = UnityEngine.Object;
using Math = System.Math;
using Input = Footlong.Input;

namespace RetubedCoop
{
    internal enum MicMode { Off, HoldLeftStick, AlwaysOn }

    internal sealed partial class ProximityVoice : IDisposable
    {
        private sealed partial class Speaker : IDisposable
        {
            public readonly VoiceStream Stream = new VoiceStream();
            private readonly Transform mouth;
            private VoiceLine line;
            private AudioSource source;
            private AudioClip clip;
            public long Last;

            public Speaker(Transform head, bool trial)
            {
                if (trial) return;
                var anchor = new GameObject("Co-op speech");
                anchor.transform.SetParent(head, false);
                mouth = anchor.transform;
                line = VoiceLine.Start();
                if (line == null) OpenUnity();
            }

            private void OpenUnity()
            {
                source = mouth.gameObject.AddComponent<AudioSource>();
                try { Initialize(); }
                catch { Dispose(); throw; }
            }

            private void Initialize()
            {
                source.playOnAwake = false;
                source.spatialBlend = 1;
                source.dopplerLevel = 0;
                // Direction comes from Unity. Loudness is set in Hear.
                source.minDistance = 100;
                // A voice from the side still reaches the other ear a little.
                source.spread = 60;
                source.loop = true;
                clip = AudioClip.Create("Remote voice", VoicePlayer.Length, 1, VoicePacket.Rate, false);
                if (!clip) throw new InvalidOperationException("Unity audio output unavailable.");
                source.clip = clip;
                source.Play();
            }

            public void Dispose()
            {
                Stream.Reset();
                line?.Dispose();
                line = null;
                if (source) source.Stop();
                if (mouth) Object.Destroy(mouth.gameObject);
                if (clip) Object.Destroy(clip);
            }
        }

        private readonly PoseSession session;
        private readonly Dictionary<ulong, Transform[]> avatars;
        private readonly Dictionary<ulong, Speaker> speakers = new Dictionary<ulong, Speaker>();
        private readonly List<ulong> removed = new List<ulong>();
        private readonly bool trial, guest;
        private readonly VoiceFocusGate focus;
        private readonly VoiceMutePrompt mute = new VoiceMutePrompt();
        private readonly Func<MicMode> mode;
        private readonly Func<string> device;
        private string wantedDevice, openDevice;
        private long openAt;
        private const int DeviceSettleMs = 1000;
        private readonly bool audible;
        private bool broken, openReady;
        private long loudUntil;
        // An open microphone sends nothing until somebody speaks, and a little longer.
        private readonly VoiceGate gate = new VoiceGate();
        internal static BepInEx.Configuration.ConfigEntry<bool> Cleaning;
        // It keeps what it learned about this headset for the next room or level.
        private static VoiceCleaner cleaner = new VoiceCleaner();
        private readonly float[] played = new float[VoicePacket.Samples];
        private int lastPosition = -1, sleeps, tries;
        private long movedAt, retryAt, spokeAt;
        private string state;
        // In VR another window may be in front on the PC, for one Discord. Whoever wears the headset still plays.
        private static bool Here => Application.isFocused || Worn;
        private static bool Worn
        {
            get
            {
                if (!UnityEngine.XR.XRSettings.isDeviceActive) return false;
                var head = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.Head);
                return head.isValid && (!head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.userPresence, out bool worn) || worn);
            }
        }
        // For the log, when somebody's voice was gone.
        private void Say(string now)
        {
            if (state == now) return;
            state = now;
            Debug.Log("[Voices] Microphone: " + now);
        }
        private const int SpeechHoldMs = 600;
        // The start of a word is quieter than the rest of it, so what came just before goes along.
        private readonly float[][] before = { new float[VoicePacket.Samples], new float[VoicePacket.Samples], new float[VoicePacket.Samples] };
        private int kept;
        internal static ProximityVoice Current { get; private set; }
        internal bool Broken => broken;
        internal void Retry() => broken = false;
        internal bool Sending { get; private set; }
        internal Func<float[], long, bool> TrialSource;
        internal int TrialFrames { get; private set; }
        internal bool TrialOpen => mic;
        internal string TrialOpenDevice => openDevice;
        // The chosen microphone is not connected, so the Windows default is in use.
        internal bool DeviceMissing { get; private set; }
        // Runs the real microphone code. A trial counts the frames and sends none.
        internal void TrialMic(long now, bool speak)
        {
            if (!mic) OpenMic(now);
            if (speak) Capture(now, false); else Rest();
        }
        internal float Level(ulong id) => speakers.TryGetValue(id, out var speaker) ? speaker.Stream.Level : 0;
        internal float TrialGain(ulong id) => speakers.TryGetValue(id, out var speaker) ? speaker.Stream.Gain / VoiceStream.Boost : -1;
        private readonly float[] pcm = new float[VoicePacket.Samples];
        private VoiceEncoder encoder;
        private AudioClip mic;
        private int cursor;
        private long started, nextTone;
        private AudioListener listener;
        private bool checkedListener;
        private int goodFrames;
        private bool passed;
        public bool Verified => passed;

        public ProximityVoice(PoseSession session, Dictionary<ulong, Transform[]> avatars,
            Func<MicMode> mode, Func<string> device, bool trial, bool guest, bool audible = false)
        {
            this.session = session;
            focus = session.BeginVoice();
            this.avatars = avatars;
            this.mode = mode;
            this.device = device;
            wantedDevice = device();
            this.audible = audible;
            Current = this;
            this.trial = trial;
            this.guest = guest;
            session.VoiceReceived += Receive;
        }

        private void Receive(ulong id, uint sequence, byte[] data, int offset, long now)
        {
            if (!trial) focus.SetFocused(Here);
            if (!trial && !focus.CanListen(Here))
            {
                Suspend();
                return;
            }
            try { Queue(id, sequence, data, offset, now); }
            catch (Exception error) when (!trial)
            {
                session.VoiceReceived -= Receive;
                Debug.LogWarning("Co-op voice playback disabled. " + error.Message);
            }
        }

        private void Queue(ulong id, uint sequence, byte[] data, int offset, long now)
        {
            if (!avatars.TryGetValue(id, out var avatar)) return;
            if (!speakers.TryGetValue(id, out var speaker))
            {
                speaker = new Speaker(avatar[0], trial && !audible);
                speakers.Add(id, speaker);
            }
            speaker.Last = now;
            speaker.Stream.Insert(sequence, data, offset, now);
        }

        private long clock, tellAt;
        public void Update(Transform head, bool allowed, long now, InteractionHand right = null)
        {
            clock = now;
            if (mic && now >= tellAt) { tellAt = now + 60000; Debug.Log("[Voices] " + CleanText); }
            if (!trial) focus.SetFocused(Here);
            if (!trial && !focus.CanListen(Here))
            {
                Say("off, the game is not in front and no headset is worn");
                Suspend();
                return;
            }
            if (!trial && !checkedListener)
            {
                checkedListener = true;
                if (!Object.FindFirstObjectByType<AudioListener>())
                    listener = head.gameObject.AddComponent<AudioListener>();
            }
            if (!trial) mute.Update(session, avatars, head, right, now);
            removed.Clear();
            foreach (var pair in speakers)
            {
                if (!session.Tracks.TryGetValue(pair.Key, out var track) ||
                    now - pair.Value.Last > 1000 ||
                    !VoicePacket.Audible(PresencePlugin.Capture(head), track.Latest.Head))
                {
                    pair.Value.Dispose();
                    removed.Add(pair.Key);
                    continue;
                }
                var stream = pair.Value.Stream;
                stream.Gain = session.VoiceGain(pair.Key) * VoiceStream.Boost * (pair.Value.Mixed ? 1 : VoiceStream.Mixed);
                stream.Update(now);
                pair.Value.Hear(head.position, now);
                if (trial && !audible && !passed)
                {
                    stream.Read(pcm);
                    int crossings = 0;
                    float peak = 0;
                    for (int i = 1; i < pcm.Length; i++)
                    {
                        peak = Mathf.Max(peak, pcm[i]);
                        if (pcm[i - 1] <= 0 && pcm[i] > 0) crossings++;
                    }
                    if (peak > .05f && System.Math.Abs(crossings - (guest ? 8 : 14)) <= 2) goodFrames++;
                    if (goodFrames >= 15 && stream.Decoded >= 15 && stream.Invalid == 0)
                    {
                        Debug.Log("[CoopTrial] PASS received and decoded remote Opus tone");
                        passed = true;
                    }
                }
            }
            foreach (ulong id in removed) speakers.Remove(id);
            if (trial)
            {
                if (now - nextTone > 100) nextTone = now;
                while (now >= nextTone && session.Tracks.Count > 0)
                {
                    if (encoder == null) encoder = new VoiceEncoder();
                    if (TrialSource != null)
                    {
                        if (TrialSource(pcm, now)) session.SendVoice(encoder.Encode(pcm), now);
                        nextTone += VoicePacket.Milliseconds;
                        continue;
                    }
                    for (int i = 0; i < pcm.Length; i++)
                        pcm[i] = .2f * Mathf.Sin(2 * Mathf.PI * (guest ? 700 : 400) * i / VoicePacket.Rate);
                    session.SendVoice(encoder.Encode(pcm), now);
                    nextTone += VoicePacket.Milliseconds;
                }
                return;
            }
            // A headset that lost its connection for a moment comes back.
            if (broken && tries < 4 && now >= retryAt && mode() != MicMode.Off) { tries++; broken = false; }
            var wanted = broken ? MicMode.Off : mode();
            Sending = Sending && now < loudUntil;
            if (Cleaning != null && !Cleaning.Value) SpeakerTap.Stop();
            else if (mic) SpeakerTap.Start();
            if (wantedDevice != device())
            {
                // Each open stops the game for a moment, so stepping through the list opens only the last.
                wantedDevice = device();
                DeviceMissing = false;
                StopMic();
                openAt = now + DeviceSettleMs;
            }
            if (wanted == MicMode.Off) { Say(broken ? "not working" : "off"); StopMic(); return; }
            // Opening the device stops the game for up to a second, so it happens once,
            // while the room or level comes up, and not at each press. What it hears
            // between presses is never read or sent.
            if (!mic)
            {
                if (now < openAt) { Rest(); return; }
                try { OpenMic(now); }
                catch (Exception error) { Break(error); return; }
            }
            var input = Singleton<Input>.I;
            bool eligible = allowed && head && input;
            bool open = wanted == MicMode.AlwaysOn;
            bool speak = session.CanCaptureVoice(focus, Here, eligible, open ? openReady :
                eligible && input.GetButton(Input.XRKeyCode.StickButton, Input.XRHand.Left), now);
            // The gate wants a release before each press. An open microphone supplies both.
            openReady = open && (speak || !openReady);
            if (speak) spokeAt = now;
            if (open) Say(now - spokeAt < 1000 ? "open" : !eligible ? "waits, this player cannot speak now" : "waits for the other players");
            if (!speak)
            {
                Rest();
                return;
            }
            try { Capture(now, open); }
            catch (Exception error) { Break(error); }
        }

        private void Break(Exception error)
        {
            broken = true;
            retryAt = clock + 5000 * (1 << Math.Min(tries, 5));
            StopMic();
            Debug.LogWarning("Co-op microphone disabled. " + error.Message);
        }

        private void OpenMic(long now)
        {
            var devices = Microphone.devices;
            if (devices.Length == 0) throw new InvalidOperationException("No recording device.");
            string chosen = device();
            DeviceMissing = chosen != "" && Array.IndexOf(devices, chosen) < 0;
            openDevice = chosen == "" || DeviceMissing ? null : chosen;
            encoder = new VoiceEncoder();
            mic = Microphone.Start(openDevice, true, 1, VoicePacket.Rate);
            if (!mic || mic.channels != 1 || mic.frequency != VoicePacket.Rate)
                throw new InvalidOperationException("Expected 16 kHz mono capture.");
            started = movedAt = now;
            lastPosition = -1;
            if (Cleaning == null || Cleaning.Value) SpeakerTap.Start();
            Debug.Log($"[Voices] Microphone opened: {openDevice ?? "Windows default"}{(DeviceMissing ? ", the chosen one is missing" : "")}");
            Rest();
        }

        // The next press starts with what is said after it.
        private void Rest()
        {
            Sending = false;
            loudUntil = 0;
            kept = 0;
            cursor = -1;
            lastPosition = -1;
        }

        private void Capture(long now, bool open)
        {
            int position = Microphone.GetPosition(openDevice);
            if (position < 0 || (now - started > 1500 && !Microphone.IsRecording(openDevice)))
                throw new InvalidOperationException("Recording stopped.");
            // Some devices stop without an error, for one a wireless headset that slept.
            if (position != lastPosition) { if (lastPosition >= 0) { sleeps = 0; if (now - started > 30000) tries = 0; } lastPosition = position; movedAt = now; }
            else if (now - movedAt > 3000 + 5000 * Math.Min(sleeps, 6))
            {
                sleeps++;
                Say("stood still, opening it again");
                StopMic();
                return;
            }
            if (cursor < 0) { cursor = position % mic.samples; return; }
            int available = (position - cursor + mic.samples) % mic.samples;
            if (available > pcm.Length * 5)
            {
                cursor = (position - pcm.Length + mic.samples) % mic.samples;
                available = pcm.Length;
            }
            while (available >= pcm.Length)
            {
                if (!mic.GetData(pcm, cursor)) throw new InvalidOperationException("Microphone read failed.");
                bool clean = Cleaning == null || Cleaning.Value;
                if (clean)
                {
                    bool known = SpeakerTap.Sound?.Read(played, available) == true;
                    cleaner.Clean(pcm, known ? played : null);
                }
                if (!open || gate.Hear(VoiceStream.Loudness(pcm), clean && OthersTalk(), clean ? cleaner.Echo : 0)) loudUntil = now + SpeechHoldMs;
                Sending = now < loudUntil;
                TrialFrames++;
                if (Sending && !trial)
                {
                    for (int i = System.Math.Max(0, kept - before.Length); i < kept; i++) session.SendVoice(encoder.Encode(before[i % before.Length]), now);
                    kept = 0;
                    session.SendVoice(encoder.Encode(pcm), now);
                }
                else if (!Sending) Array.Copy(pcm, before[kept++ % before.Length], pcm.Length);
                cursor = (cursor + pcm.Length) % mic.samples;
                available -= pcm.Length;
            }
        }

        private bool OthersTalk()
        {
            foreach (var pair in speakers) if (pair.Value.Stream.Level > .004f && pair.Value.Stream.Gain > 0) return true;
            return false;
        }

        // How the cleaning goes, for the log.
        internal static string CleanText => $"echo after {cleaner.DelayMs} ms, alike {cleaner.Likeness:F2}, now {cleaner.Echo:P0}, speakers {SpeakerTap.Blocks} blocks";

        public void SetFocused(bool value)
        {
            value |= Here;
            focus.SetFocused(value);
            if (!value && !trial) Suspend();
        }

        public void SetPaused(bool value)
        {
            focus.SetPaused(value);
            if (value && !trial) Suspend();
        }

        private void Suspend()
        {
            focus.Disarm();
            Rest();
            mute.Hide();
            foreach (var speaker in speakers.Values) speaker.Dispose();
            speakers.Clear();
        }

        private void StopMic()
        {
            Sending = false;
            if (ReferenceEquals(mic,null)) return;
            var clip = mic;
            mic = null;
            encoder = null;
            Array.Clear(pcm, 0, pcm.Length);
            try { Microphone.End(openDevice); }
            catch (Exception error)
            {
                broken = true;
                Debug.LogWarning("Co-op voice transmission disabled after microphone shutdown failed. " + error.Message);
            }
            finally { if (clip) Object.Destroy(clip); }
        }

        public void Dispose()
        {
            if (Current == this) Current = null;
            session.VoiceReceived -= Receive;
            Suspend();
            StopMic();
            SpeakerTap.Stop();
            mute.Dispose();
            if (listener) Object.Destroy(listener);
        }
    }
}
