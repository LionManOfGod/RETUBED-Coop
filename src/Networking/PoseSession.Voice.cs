using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private readonly byte[] voiceBuffer = new byte[VoicePacket.Size];
        private uint voiceSequence;
        // Focus and listener mutes survive audio component recreation in this room.
        private VoiceFocusGate voiceFocus = new VoiceFocusGate();
        private const int VoiceFreshMs = 500;
        private long? lastVoiceContact;
        internal VoiceFocusGate BeginVoice()
        {
            lastVoiceContact = null;
            return voiceFocus = voiceFocus.Replacement();
        }

        // Tracks stay visible for three seconds. A stale route must not keep
        // recording or silently resume a held press when poses start again.
        internal bool CanCaptureVoice(VoiceFocusGate gate, bool focused, bool eligible, bool pressed, long now)
        {
            if (gate != voiceFocus) return false;
            long? newest = null;
            foreach (var peer in tracks)
            {
                // In the Hub all incoming poses travel through the host. Once
                // the level starts, require the identified host's own pose.
                if (host != null && Playing && peer.Key != leader) continue;
                if (!newest.HasValue || peer.Value.ReceivedAt > newest.Value)
                    newest = peer.Value.ReceivedAt;
            }
            // Pump can replace a stale pose before this input update observes it.
            if (newest.HasValue && lastVoiceContact.HasValue &&
                newest.Value - lastVoiceContact.Value > VoiceFreshMs) gate.Disarm();
            lastVoiceContact = newest;
            bool live = newest.HasValue && now >= newest.Value && now - newest.Value <= VoiceFreshMs;
            return gate.CanSpeak(focused, eligible && live && !Returning &&
                (!CampaignSeed.HasValue || Playing || Resting) && (AllowVoice == null || AllowVoice(LocalId)), pressed, now);
        }

        private readonly HashSet<ulong> mutedVoices = new HashSet<ulong>();
        internal bool IsVoiceMuted(ulong id) => mutedVoices.Contains(id) != Strangers;
        // In a public room everybody starts muted, and a press unmutes one.
        internal bool Strangers { get; set; }
        internal IPEndPoint RouteOf(ulong id) => host == null && routes.TryGetValue(id, out var route) ? route : null;

        internal void ToggleVoiceMute(ulong id)
        {
            if (!tracks.ContainsKey(id)) return;
            if (!mutedVoices.Add(id)) mutedVoices.Remove(id);
        }

        // How loud this player hears each other player, on this computer only.
        internal const int VolumeStep = 25, MaxVolume = 200;
        private readonly Dictionary<ulong, int> voiceVolumes = new Dictionary<ulong, int>();
        internal int VoiceVolume(ulong id) => voiceVolumes.TryGetValue(id, out int percent) ? percent : 100;
        internal void StepVoiceVolume(ulong id, int steps)
        {
            if (tracks.ContainsKey(id))
                voiceVolumes[id] = Math.Max(0, Math.Min(MaxVolume, VoiceVolume(id) + steps * VolumeStep));
        }
        internal float VoiceGain(ulong id) => IsVoiceMuted(id) ? 0 : VoiceVolume(id) / 100f;
        // Payload is borrowed from the receive buffer until the callback returns.
        public event Action<ulong, uint, byte[], int, long> VoiceReceived;
        public Func<ulong, bool> AllowVoice { get; set; }

        public bool SendVoice(byte[] payload, long now)
        {
            if (payload == null || payload.Length != VoicePacket.Payload ||
                !localFrame.Head.IsValid || (AllowVoice != null && !AllowVoice(LocalId))) return false;
            VoicePacket.Encode(voiceBuffer, session, room, LocalId, voiceSequence++, PacketTime(now), payload);
            if (host != null) Send(voiceBuffer, host, VoicePacket.Size);
            else RelayVoice(voiceBuffer, LocalId, localFrame.Head, now);
            return true;
        }

        private void RelayVoice(byte[] packet, ulong senderId, TrackedPose head, long now)
        {
            foreach (var pair in tracks)
            {
                if (pair.Key == senderId || now - pair.Value.ReceivedAt > VoiceFreshMs ||
                    !VoicePacket.Audible(head, pair.Value.Latest.Head)) continue;
                Send(packet, routes[pair.Key], VoicePacket.Size);
            }
        }

        private bool ReceiveVoice(IPEndPoint source, int length, long now)
        {
            if (!PosePacket.ReadHeader(incoming, length, session, room, 7, VoicePacket.Size, out var id) ||
                !tracks.TryGetValue(id, out var track) || now - track.ReceivedAt > VoiceFreshMs ||
                (host == null && !routes[id].Equals(source)) ||
                (AllowVoice != null && !AllowVoice(id))) return false;
            uint stamp = PosePacket.Read(incoming, 36);
            int age = unchecked((int)(track.Latest.TimeMilliseconds - stamp));
            uint sequence = PosePacket.Read(incoming, 32);
            if (age < -250 || age > VoiceFreshMs || track.PredatesResume(stamp) ||
                !track.Voice.Accept(sequence, now)) return false;
            if (host == null) RelayVoice(incoming, id, track.Latest.Head, now);
            // A muted voice still arrives, so that the speaker's head keeps moving.
            // Playback applies VoiceGain. The host's own mute never reaches other guests.
            if (VoicePacket.Audible(localFrame.Head, track.Latest.Head))
                VoiceReceived?.Invoke(id, sequence, incoming, VoicePacket.Offset, now);
            return true;
        }
    }
}
