using System;

namespace RetubedCoop
{
    internal enum StrikeKind : byte { Blunt, CutStart, Cut, Sever, CutEnd, Shove, Lean, Bullet, Slit }

    // One contact of a guest's own fist or weapon with an enemy the host simulates.
    // The guest's game measures it with its own physics. The host's game applies it.
    internal struct Strike
    {
        internal const int Size = 100;
        internal ulong Target;
        internal byte Link, Style;
        internal StrikeKind Kind;
        // The weapon that struck. Zero is a bare hand.
        internal uint Weapon;
        internal float X, Y, Z, Nx, Ny, Nz, Vx, Vy, Vz;
        internal float Amount, Push;

        private static bool Bound(float value, float limit) => Math.Abs(value) <= limit;

        internal bool Valid => Target != 0 && Link < EnemySnapshot.LinkCount && Kind <= StrikeKind.Slit && Style <= 7 &&
            Bound(X,10000) && Bound(Y,10000) && Bound(Z,10000) && Bound(Nx,1.1f) && Bound(Ny,1.1f) && Bound(Nz,1.1f) &&
            Bound(Vx,200) && Bound(Vy,200) && Bound(Vz,200) && Amount >= 0 && Amount <= 2000 && Push >= 0 && Push <= 200;

        internal void Write(byte[] b, uint sequence)
        {
            PosePacket.Write(b,32,sequence);
            PosePacket.Write(b,36,(uint)Target);
            PosePacket.Write(b,40,(uint)(Target >> 32));
            PosePacket.Write(b,44,Link | (uint)Kind << 8 | (uint)Style << 16);
            PosePacket.Write(b,48,Weapon);
            var values = new[] { X,Y,Z,Nx,Ny,Nz,Vx,Vy,Vz,Amount,Push };
            for (int i = 0; i < values.Length; i++) PosePacket.WriteFloat(b,52+i*4,values[i]);
            PosePacket.Write(b,96,0);
        }

        internal static Strike Read(byte[] b)
        {
            float At(int i) => PosePacket.ReadFloat(b,52+i*4);
            uint parts = PosePacket.Read(b,44);
            return new Strike
            {
                Target = PosePacket.Read(b,36) | (ulong)PosePacket.Read(b,40) << 32,
                Link = (byte)parts, Kind = (StrikeKind)(byte)(parts >> 8), Style = (byte)(parts >> 16),
                Weapon = PosePacket.Read(b,48),
                X = At(0), Y = At(1), Z = At(2), Nx = At(3), Ny = At(4), Nz = At(5), Vx = At(6), Vy = At(7), Vz = At(8),
                Amount = At(9), Push = At(10)
            };
        }
    }

    // Accepts each numbered event once, in any order, within the last 64.
    internal sealed class EventWindow
    {
        private uint latest;
        private ulong seen;

        internal bool Admit(uint sequence)
        {
            int delta = unchecked((int)(sequence-latest));
            if (seen == 0 || delta > 0)
            {
                seen = seen == 0 || delta >= 64 ? 1 : seen << delta | 1;
                latest = sequence;
                return true;
            }
            // A player who restarted counts from one again.
            if (delta <= -64)
            {
                if (delta > -512) return false;
                latest = sequence;
                seen = 1;
                return true;
            }
            ulong bit = 1UL << -delta;
            if ((seen & bit) != 0) return false;
            seen |= bit;
            return true;
        }
    }
}
