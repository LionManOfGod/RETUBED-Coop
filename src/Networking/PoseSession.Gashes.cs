using System;
using System.Net;

namespace RetubedCoop
{
    internal enum GashKind : byte { Mark, Bleed }

    // What a hit leaves on an enemy or on the guide. Points are relative to a part of the body, so every game
    // paints it in the same place, whatever pose the body has there.
    internal struct Gash
    {
        internal ulong Target;
        internal GashKind Kind;
        // Part of the body for each end. A line goes from one to the other.
        internal byte Link, EndLink;
        internal bool Line, Spray;
        // From before this player came.
        internal bool Old;
        internal float X, Y, Z;
        // The other end, or which way it bleeds.
        internal float EndX, EndY, EndZ;
        internal float Radius, EndRadius, Damage, Deform, Char;

        private static bool Fine(float value, float most) => value >= -most && value <= most;
        internal bool Valid => Target != 0 && Kind <= GashKind.Bleed && Link < EnemySnapshot.LinkCount && EndLink < EnemySnapshot.LinkCount &&
            Fine(X, 5) && Fine(Y, 5) && Fine(Z, 5) && Fine(EndX, 5) && Fine(EndY, 5) && Fine(EndZ, 5) &&
            Radius >= 0 && Radius <= 10 && EndRadius >= 0 && EndRadius <= 10 && Damage >= 0 && Damage <= 100000 && Deform >= 0 && Deform <= 100000 && Char >= 0 && Char <= 100000;
    }

    public sealed partial class PoseSession
    {
        internal event Action<Gash> Gashed;
        private const int GashSize = 84;
        private uint gashSequence = (uint)Environment.TickCount;

        // To everybody, or to one newcomer.
        internal bool PublishGash(Gash gash, ulong only = 0)
        {
            IPEndPoint route = null;
            if (host != null || !gash.Valid || only != 0 && !routes.TryGetValue(only, out route)) return false;
            var data = new byte[GashSize];
            PosePacket.WriteHeader(data,session,room,101,gash.Target);
            PosePacket.Write(data,32,++gashSequence);
            PosePacket.Write(data,36,(uint)(gash.Link | gash.EndLink << 8 | (byte)gash.Kind << 16 | (gash.Line ? 1 : 0) << 24 | (gash.Spray ? 1 : 0) << 25 | (gash.Old ? 1 : 0) << 26));
            PosePacket.WriteFloat(data,40,gash.X); PosePacket.WriteFloat(data,44,gash.Y); PosePacket.WriteFloat(data,48,gash.Z);
            PosePacket.WriteFloat(data,52,gash.EndX); PosePacket.WriteFloat(data,56,gash.EndY); PosePacket.WriteFloat(data,60,gash.EndZ);
            PosePacket.WriteFloat(data,64,gash.Radius); PosePacket.WriteFloat(data,68,gash.EndRadius);
            PosePacket.WriteFloat(data,72,gash.Damage); PosePacket.WriteFloat(data,76,gash.Deform); PosePacket.WriteFloat(data,80,gash.Char);
            if (route != null) Send(data,route,data.Length); else Tell(data,data.Length,0,true);
            return true;
        }

        private bool ReceiveGash(IPEndPoint source, int length)
        {
            if (host == null || !host.Equals(source) || !PosePacket.ReadHeader(incoming,length,session,room,101,GashSize,out ulong target)) return false;
            uint word = PosePacket.Read(incoming,36);
            var gash = new Gash
            {
                Target = target, Link = (byte)word, EndLink = (byte)(word >> 8), Kind = (GashKind)(byte)(word >> 16), Line = (word & 1u << 24) != 0, Spray = (word & 1u << 25) != 0, Old = (word & 1u << 26) != 0,
                X = PosePacket.ReadFloat(incoming,40), Y = PosePacket.ReadFloat(incoming,44), Z = PosePacket.ReadFloat(incoming,48),
                EndX = PosePacket.ReadFloat(incoming,52), EndY = PosePacket.ReadFloat(incoming,56), EndZ = PosePacket.ReadFloat(incoming,60),
                Radius = PosePacket.ReadFloat(incoming,64), EndRadius = PosePacket.ReadFloat(incoming,68),
                Damage = PosePacket.ReadFloat(incoming,72), Deform = PosePacket.ReadFloat(incoming,76), Char = PosePacket.ReadFloat(incoming,80)
            };
            if (!gash.Valid) return false;
            if (Fresh(0,101,PosePacket.Read(incoming,32))) Gashed?.Invoke(gash);
            return true;
        }
    }
}
