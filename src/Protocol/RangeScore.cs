namespace RetubedCoop
{
    public enum RangePhase : uint { Idle, Running, Failed, Completed, Practical }

    public struct RangeScore
    {
        public uint Revision;
        public RangePhase Phase;
        public int Points, Total, Bronze, Silver, Gold;
        public int Shots, Missed, AHits, CHits, DHits, Reactive, NoShoot, MissedTargets, Outside;
        public int HitPoints, Penalties, APoints, CPoints, DPoints;
        public float Time, APercent, CPercent, DPercent;

        internal const int Size = 136;
        private static bool Score(int value) => value >= -100000000 && value <= 100000000;
        private static bool Count(int value) => value >= 0 && value <= 100000;
        private static bool Percent(float value) => value >= 0 && value <= 100.01f;
        public bool Valid => Phase <= RangePhase.Practical && Time >= 0 && Time <= 86400 &&
            Score(Points) && Score(Total) && Score(Bronze) && Score(Silver) && Score(Gold) &&
            Count(Shots) && Count(Missed) && Count(AHits) && Count(CHits) && Count(DHits) &&
            Count(Reactive) && Count(NoShoot) && Count(MissedTargets) && Count(Outside) &&
            Score(HitPoints) && Score(Penalties) && Count(APoints) && Count(CPoints) && Count(DPoints) &&
            APoints <= 10000 && CPoints <= 10000 && DPoints <= 10000 &&
            Percent(APercent) && Percent(CPercent) && Percent(DPercent);

        internal void Write(byte[] b)
        {
            PosePacket.Write(b, 36, Revision);
            PosePacket.Write(b, 40, (uint)Phase);
            PosePacket.Write(b, 44, unchecked((uint)Points));
            PosePacket.WriteFloat(b, 48, Time);
            PosePacket.Write(b, 52, unchecked((uint)Total));
            PosePacket.Write(b, 56, unchecked((uint)Bronze));
            PosePacket.Write(b, 60, unchecked((uint)Silver));
            PosePacket.Write(b, 64, unchecked((uint)Gold));
            PosePacket.Write(b, 68, unchecked((uint)Shots));
            PosePacket.Write(b, 72, unchecked((uint)Missed));
            PosePacket.Write(b, 76, unchecked((uint)AHits));
            PosePacket.Write(b, 80, unchecked((uint)CHits));
            PosePacket.Write(b, 84, unchecked((uint)DHits));
            PosePacket.Write(b, 88, unchecked((uint)Reactive));
            PosePacket.Write(b, 92, unchecked((uint)NoShoot));
            PosePacket.Write(b, 96, unchecked((uint)MissedTargets));
            PosePacket.Write(b, 100, unchecked((uint)Outside));
            PosePacket.Write(b, 104, unchecked((uint)HitPoints));
            PosePacket.Write(b, 108, unchecked((uint)Penalties));
            PosePacket.Write(b, 112, unchecked((uint)APoints));
            PosePacket.Write(b, 116, unchecked((uint)CPoints));
            PosePacket.Write(b, 120, unchecked((uint)DPoints));
            PosePacket.WriteFloat(b, 124, APercent);
            PosePacket.WriteFloat(b, 128, CPercent);
            PosePacket.WriteFloat(b, 132, DPercent);
        }

        internal static RangeScore Read(byte[] b) => new RangeScore
        {
            Revision = PosePacket.Read(b, 36),
            Phase = (RangePhase)PosePacket.Read(b, 40),
            Points = unchecked((int)PosePacket.Read(b, 44)),
            Time = PosePacket.ReadFloat(b, 48),
            Total = unchecked((int)PosePacket.Read(b, 52)),
            Bronze = unchecked((int)PosePacket.Read(b, 56)),
            Silver = unchecked((int)PosePacket.Read(b, 60)),
            Gold = unchecked((int)PosePacket.Read(b, 64)),
            Shots = unchecked((int)PosePacket.Read(b, 68)),
            Missed = unchecked((int)PosePacket.Read(b, 72)),
            AHits = unchecked((int)PosePacket.Read(b, 76)),
            CHits = unchecked((int)PosePacket.Read(b, 80)),
            DHits = unchecked((int)PosePacket.Read(b, 84)),
            Reactive = unchecked((int)PosePacket.Read(b, 88)),
            NoShoot = unchecked((int)PosePacket.Read(b, 92)),
            MissedTargets = unchecked((int)PosePacket.Read(b, 96)),
            Outside = unchecked((int)PosePacket.Read(b, 100)),
            HitPoints = unchecked((int)PosePacket.Read(b, 104)),
            Penalties = unchecked((int)PosePacket.Read(b, 108)),
            APoints = unchecked((int)PosePacket.Read(b, 112)),
            CPoints = unchecked((int)PosePacket.Read(b, 116)),
            DPoints = unchecked((int)PosePacket.Read(b, 120)),
            APercent = PosePacket.ReadFloat(b, 124),
            CPercent = PosePacket.ReadFloat(b, 128),
            DPercent = PosePacket.ReadFloat(b, 132),
        };
    }
}
