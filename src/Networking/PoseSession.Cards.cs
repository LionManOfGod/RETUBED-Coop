using System;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        public readonly struct ReaderState
        {
            public readonly bool Accepted, Rejected;
            public readonly uint Content, LooseId;
            public ReaderState(bool accepted, bool rejected, uint content = 0, uint looseId = 0)
            {
                Accepted = accepted;
                Rejected = rejected;
                Content = content;
                LooseId = looseId;
            }
        }

        public const int MaxReaders = 128;
        private const int ReaderHeader = 36, ReaderSize = 9;
        private readonly byte[] readerPacket = new byte[ReaderHeader + ReaderSize * MaxReaders];
        private readonly ReaderState[] readers = new ReaderState[MaxReaders];
        private uint readerSequence;
        private bool receivedReaders;
        // Borrowed until the callback returns.
        public event Action<ReaderState[],int> ReadersReceived;

        public void PublishReaders(ReaderState[] snapshot)
        {
            if (host != null || !Playing || snapshot.Length == 0 || snapshot.Length > MaxReaders) return;
            PosePacket.WriteHeader(readerPacket, session, room, 37, LocalId);
            PosePacket.Write(readerPacket, 32, ++readerSequence);
            int at = ReaderHeader;
            foreach (var reader in snapshot)
            {
                readerPacket[at] = (byte)(reader.Accepted ? 1 : reader.Rejected ? 2 : 0);
                PosePacket.Write(readerPacket, at+1, reader.Content);
                PosePacket.Write(readerPacket, at+5, reader.LooseId);
                at += ReaderSize;
            }
            Broadcast(readerPacket, 0, at);
        }

        private bool ReceiveReaders(int length)
        {
            if (host == null || !Playing || length <= ReaderHeader || length > readerPacket.Length ||
                (length - ReaderHeader) % ReaderSize != 0 ||
                !PosePacket.ReadHeader(incoming, length, session, room, 37, length, out var owner) ||
                owner != leader) return false;
            uint seq = PosePacket.Read(incoming, 32);
            if (receivedReaders && unchecked((int)(seq-readerSequence)) <= 0) return false;
            int count = 0;
            for (int at = ReaderHeader; at < length; at += ReaderSize)
            {
                byte phase = incoming[at];
                uint content = PosePacket.Read(incoming, at+1);
                uint id = PosePacket.Read(incoming, at+5);
                if (phase > 2 || (phase != 1 && (content != 0 || id != 0))) return false;
                readers[count++] = new ReaderState(phase == 1, phase == 2, content, id);
            }
            receivedReaders = true;
            readerSequence = seq;
            ReadersReceived?.Invoke(readers, count);
            return true;
        }
    }
}
