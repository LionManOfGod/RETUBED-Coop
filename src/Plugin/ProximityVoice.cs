using System;
using System.Collections.Generic;
using Footlong;
using UnityEngine;
using Object = UnityEngine.Object;
using Input = Footlong.Input;

namespace RetubedCoop
{
    internal sealed class ProximityVoice : IDisposable
    {
        private sealed class Speaker : IDisposable
        {
            public readonly VoiceStream Stream = new VoiceStream();
            private readonly AudioSource source;
            private AudioClip clip;
            public long Last;

            public Speaker(Transform head, bool trial)
            {
                if (trial) return;
                var anchor = new GameObject("Co-op speech");
                anchor.transform.SetParent(head, false);
                source = anchor.AddComponent<AudioSource>();
                try { Initialize(); }
                catch { Dispose(); throw; }
            }

            private void Initialize()
            {
                source.playOnAwake = false;
                source.spatialBlend = 1;
                source.dopplerLevel = 0;
                source.rolloffMode = AudioRolloffMode.Linear;
                source.minDistance = 1.5f;
                source.maxDistance = VoicePacket.Range;
                source.loop = true;
                clip = AudioClip.Create("Remote voice", VoicePacket.Rate, 1, VoicePacket.Rate, true, Stream.Read);
                if (!clip) throw new InvalidOperationException("Unity audio output unavailable.");
                source.clip = clip;
                source.Play();
            }

            public void Dispose()
            {
                Stream.Reset();
                if (source)
                {
                    source.Stop();
                    Object.Destroy(source.gameObject);
                }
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
        private bool pushToTalk;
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
            bool pushToTalk, bool trial, bool guest)
        {
            this.session = session;
            focus = session.BeginVoice();
            this.avatars = avatars;
            this.pushToTalk = pushToTalk;
            this.trial = trial;
            this.guest = guest;
            session.VoiceReceived += Receive;
        }

        private void Receive(ulong id, uint sequence, byte[] data, int offset, long now)
        {
            if (!trial && !focus.CanListen(Application.isFocused))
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
                speaker = new Speaker(avatar[0], trial);
                speakers.Add(id, speaker);
            }
            speaker.Last = now;
            speaker.Stream.Insert(sequence, data, offset, now);
        }

        public void Update(Transform head, bool allowed, long now, InteractionHand right = null)
        {
            if (!trial && !focus.CanListen(Application.isFocused))
            {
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
                if (session.IsVoiceMuted(pair.Key) || !session.Tracks.TryGetValue(pair.Key, out var track) ||
                    now - pair.Value.Last > 1000 ||
                    !VoicePacket.Audible(PresencePlugin.Capture(head), track.Latest.Head))
                {
                    pair.Value.Dispose();
                    removed.Add(pair.Key);
                    continue;
                }
                var stream = pair.Value.Stream;
                stream.Update(now);
                if (trial && !passed)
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
                    for (int i = 0; i < pcm.Length; i++)
                        pcm[i] = .2f * Mathf.Sin(2 * Mathf.PI * (guest ? 700 : 400) * i / VoicePacket.Rate);
                    session.SendVoice(encoder.Encode(pcm), now);
                    nextTone += VoicePacket.Milliseconds;
                }
                return;
            }
            if (!pushToTalk) return;
            var input = Singleton<Input>.I;
            bool eligible = allowed && session.Tracks.Count != 0 && head && input;
            if (!focus.CanSpeak(Application.isFocused, eligible,
                eligible && input.GetButton(Input.XRKeyCode.StickButton, Input.XRHand.Left), now))
            {
                StopMic();
                return;
            }
            try { Capture(now); }
            catch (Exception error)
            {
                pushToTalk = false;
                StopMic();
                Debug.LogWarning("Co-op microphone disabled. " + error.Message);
            }
        }

        private void Capture(long now)
        {
            if (!mic)
            {
                if (Microphone.devices.Length == 0) throw new InvalidOperationException("No recording device.");
                encoder = new VoiceEncoder();
                mic = Microphone.Start(null, true, 1, VoicePacket.Rate);
                if (!mic || mic.channels != 1 || mic.frequency != VoicePacket.Rate)
                    throw new InvalidOperationException("Expected 16 kHz mono capture.");
                cursor = 0;
                started = now;
                return;
            }
            int position = Microphone.GetPosition(null);
            if (position < 0 || (now - started > 1500 && !Microphone.IsRecording(null)))
                throw new InvalidOperationException("Recording stopped.");
            int available = (position - cursor + mic.samples) % mic.samples;
            if (available > pcm.Length * 5)
            {
                cursor = (position - pcm.Length + mic.samples) % mic.samples;
                available = pcm.Length;
            }
            while (available >= pcm.Length)
            {
                if (!mic.GetData(pcm, cursor)) throw new InvalidOperationException("Microphone read failed.");
                session.SendVoice(encoder.Encode(pcm), now);
                cursor = (cursor + pcm.Length) % mic.samples;
                available -= pcm.Length;
            }
        }

        public void SetFocused(bool value)
        {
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
            StopMic();
            mute.Hide();
            foreach (var speaker in speakers.Values) speaker.Dispose();
            speakers.Clear();
        }

        private void StopMic()
        {
            if (ReferenceEquals(mic,null)) return;
            var clip = mic;
            mic = null;
            encoder = null;
            Array.Clear(pcm, 0, pcm.Length);
            try { Microphone.End(null); }
            catch (Exception error)
            {
                pushToTalk = false;
                Debug.LogWarning("Co-op voice transmission disabled after microphone shutdown failed. " + error.Message);
            }
            finally { if (clip) Object.Destroy(clip); }
        }

        public void Dispose()
        {
            session.VoiceReceived -= Receive;
            Suspend();
            mute.Dispose();
            if (listener) Object.Destroy(listener);
        }
    }
}
