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
        internal VoiceFocusGate BeginVoice() => voiceFocus = voiceFocus.Replacement();

        private readonly HashSet<ulong> mutedVoices = new HashSet<ulong>();
        internal bool IsVoiceMuted(ulong id) => mutedVoices.Contains(id);

        internal void ToggleVoiceMute(ulong id)
        {
            if (!tracks.ContainsKey(id)) return;
            if (!mutedVoices.Add(id)) mutedVoices.Remove(id);
        }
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
                if (pair.Key == senderId || now - pair.Value.ReceivedAt > 500 ||
                    !VoicePacket.Audible(head, pair.Value.Latest.Head)) continue;
                Send(packet, routes[pair.Key], VoicePacket.Size);
            }
        }

        private bool ReceiveVoice(IPEndPoint source, int length, long now)
        {
            if (!PosePacket.ReadHeader(incoming, length, session, room, 7, VoicePacket.Size, out var id) ||
                !tracks.TryGetValue(id, out var track) || now - track.ReceivedAt > 500 ||
                (host == null && !routes[id].Equals(source)) ||
                (AllowVoice != null && !AllowVoice(id))) return false;
            int age = unchecked((int)(track.Latest.TimeMilliseconds - PosePacket.Read(incoming, 36)));
            uint sequence = PosePacket.Read(incoming, 32);
            if (age < -250 || age > 500 || !track.Voice.Accept(sequence, now)) return false;
            if (host == null) RelayVoice(incoming, id, track.Latest.Head, now);
            // A host's personal mute must never silence a speaker for other guests.
            if (!IsVoiceMuted(id) && VoicePacket.Audible(localFrame.Head, track.Latest.Head))
                VoiceReceived?.Invoke(id, sequence, incoming, VoicePacket.Offset, now);
            return true;
        }
    }
}
