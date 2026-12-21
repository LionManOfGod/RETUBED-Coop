namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private readonly byte[] scorePacket = new byte[RangeScore.Size];
        private uint scoreSequence;
        public RangeScore? LatestScore { get; private set; }

        public bool PublishScore(RangeScore score)
        {
            if (!Sandbox || !Playing || host != null || !score.Valid) return false;
            PosePacket.WriteHeader(scorePacket, session, room, 32, LocalId);
            PosePacket.Write(scorePacket, 32, ++scoreSequence);
            score.Write(scorePacket);
            Broadcast(scorePacket, 0, scorePacket.Length);
            return true;
        }

        private bool ReceiveScore(int length)
        {
            if (!Sandbox || !Playing || host == null || !PosePacket.ReadHeader(incoming, length,
                session, room, 32, RangeScore.Size, out var owner) || owner != leader) return false;
            uint seq = PosePacket.Read(incoming, 32);
            if (LatestScore.HasValue && unchecked((int)(seq - scoreSequence)) <= 0) return false;
            var score = RangeScore.Read(incoming);
            if (!score.Valid || (LatestScore.HasValue &&
                unchecked((int)(score.Revision - LatestScore.Value.Revision)) < 0)) return false;
            scoreSequence = seq;
            LatestScore = score;
            return true;
        }
    }
}
