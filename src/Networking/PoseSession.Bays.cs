namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Zero is the range lobby. Bay numbers are the native Bays value plus one.
        private readonly byte[] bayPacket = new byte[44];
        public const uint LastBay = 21;
        public uint BayRevision { get; private set; }
        public uint Bay { get; private set; }
        public int BaySlot { get; private set; }
        private long nextBay;

        public bool MoveToBay(uint bay)
        {
            if (!Sandbox || !Playing || host != null || bay > LastBay) return false;
            Bay = bay;
            if (++BayRevision == 0) BayRevision++;
            nextBay = 0;
            return true;
        }

        private void TickBay(long now)
        {
            if (!Sandbox || !Playing || host != null || BayRevision == 0 || now < nextBay) return;
            nextBay = now + 250;
            PosePacket.WriteHeader(bayPacket, session, room, 33, LocalId);
            PosePacket.Write(bayPacket, 32, BayRevision);
            PosePacket.Write(bayPacket, 36, Bay);
            foreach (var peer in party)
            {
                // Use the frozen roster so momentary tracking loss cannot shift a guest.
                uint slot = 1;
                foreach (var id in party.Keys) if (id < peer.Key) slot++;
                PosePacket.Write(bayPacket, 40, slot);
                Send(bayPacket, peer.Value, bayPacket.Length);
            }
        }

        private bool ReceiveBay(int length)
        {
            if (!Sandbox || !Playing || host == null || !PosePacket.ReadHeader(incoming, length,
                session, room, 33, bayPacket.Length, out var sender) || sender != leader) return false;
            uint revision = PosePacket.Read(incoming, 32);
            uint bay = PosePacket.Read(incoming, 36);
            uint slot = PosePacket.Read(incoming, 40);
            if (bay > LastBay || revision == 0 || slot == 0 || slot > MaxPeers) return false;
            if (revision == BayRevision) return bay == Bay && slot == BaySlot;
            if (BayRevision != 0 && unchecked((int)(revision - BayRevision)) < 0) return false;
            TargetCount = 0;
            BayRevision = revision;
            Bay = bay;
            BaySlot = (int)slot;
            return true;
        }
    }
}
