using System;
using Concentus.Enums;
using Concentus.Structs;

namespace RetubedCoop
{
    public sealed class VoiceEncoder
    {
        private readonly OpusEncoder encoder;
        private readonly short[] pcm = new short[VoicePacket.Samples];
        private readonly byte[] encoded = new byte[VoicePacket.Payload];

        public VoiceEncoder()
        {
            encoder = OpusEncoder.Create(VoicePacket.Rate, 1, OpusApplication.OPUS_APPLICATION_VOIP);
            encoder.Bitrate = 24000;
            encoder.UseVBR = false;
            encoder.Complexity = 5;
        }

        public byte[] Encode(float[] samples)
        {
            for (int i = 0; i < pcm.Length; i++)
                pcm[i] = (short)(Math.Max(-1f, Math.Min(1f, samples[i])) * 32767);
            if (encoder.Encode(pcm, 0, pcm.Length, encoded, 0, encoded.Length) != encoded.Length)
                throw new InvalidOperationException("Unexpected Opus frame length.");
            return encoded;
        }
    }

    // Decode on the game thread. The mixer only drains a bounded PCM ring.
    public sealed class VoiceStream
    {
        private const int Slots = 16;
        private readonly OpusDecoder decoder = OpusDecoder.Create(VoicePacket.Rate, 1);
        private readonly byte[][] packets = new byte[Slots][];
        private readonly uint[] keys = new uint[Slots];
        private readonly bool[] filled = new bool[Slots];
        private readonly short[] frame = new short[VoicePacket.Samples];
        private readonly float[] ring = new float[VoicePacket.Samples * 10];
        private int read, queued;
        private uint next;
        private long playAt, lastPacket;
        private bool active, playing;
        public int Decoded { get; private set; }
        public int Concealed { get; private set; }
        public int Invalid { get; private set; }

        public VoiceStream()
        {
            for (int i = 0; i < Slots; i++) packets[i] = new byte[VoicePacket.Payload];
        }

        public void Insert(uint sequence, byte[] bytes, int offset, long now)
        {
            int ahead = unchecked((int)(sequence - next));
            if (!active || now - lastPacket > 300 || ahead >= Slots)
            {
                Reset();
                active = true;
                next = sequence;
                playAt = now + 60;
            }
            else if (ahead < 0)
            {
                if (playing || ahead < -2) return;
                next = sequence;
            }
            int slot = (int)(sequence % Slots);
            Buffer.BlockCopy(bytes, offset, packets[slot], 0, VoicePacket.Payload);
            filled[slot] = true;
            keys[slot] = sequence;
            lastPacket = now;
        }

        public void Reset()
        {
            active = playing = false;
            Array.Clear(filled, 0, Slots);
            decoder.ResetState();
            lock (ring) read = queued = 0;
        }

        public void Update(long now)
        {
            if (!active) return;
            if (now - playAt > 200) { Reset(); return; }
            while (now >= playAt)
            {
                int slot = (int)(next % Slots);
                bool present = filled[slot] && keys[slot] == next;
                if (!present && playAt - lastPacket >= 100 && Array.IndexOf(filled, true) < 0) { active = false; break; }
                playing = true;
                try
                {
                    int count = decoder.Decode(present ? packets[slot] : null, 0,
                        present ? VoicePacket.Payload : 0, frame, 0, frame.Length, false);
                    if (count != frame.Length) throw new InvalidOperationException("Unexpected frame duration.");
                    if (present) Decoded++;
                    else Concealed++;
                }
                catch (Exception)
                {
                    Invalid++;
                    decoder.ResetState();
                    Array.Clear(frame, 0, frame.Length);
                }
                filled[slot] = false;
                next++;
                playAt += VoicePacket.Milliseconds;
                lock (ring)
                {
                    if (queued + frame.Length > ring.Length)
                    {
                        read = (read + frame.Length) % ring.Length;
                        queued -= frame.Length;
                    }
                    for (int i = 0; i < frame.Length; i++)
                        ring[(read + queued++) % ring.Length] = frame[i] / 32768f;
                }
            }
        }

        public void Read(float[] output)
        {
            lock (ring)
            {
                int n = Math.Min(output.Length, queued);
                int first = Math.Min(ring.Length - read, n);
                Array.Copy(ring, read, output, 0, first);
                Array.Copy(ring, 0, output, first, n - first);
                read = (read + n) % ring.Length;
                queued -= n;
                Array.Clear(output, n, output.Length - n);
            }
        }
    }
}
