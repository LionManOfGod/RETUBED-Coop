using System;

namespace RetubedCoop
{
    internal enum KnockKind : byte { Player, Enemy, Hurt, Wake, Shove, Throw }

    // A blow that landed on a player. Whoever saw it land measures it, and the
    // player it landed on applies it. Hurt is the victim's answer to the host.
    // Wake is a blow on somebody who is down. Shove is a hand that keeps pushing.
    // Throw is the Berserker's fist. It counts whatever the victim's settings are.
    internal struct Knock
    {
        internal const int Size = 80;
        internal const byte Stab = 4, Slash = 5;
        internal ulong Victim;
        internal KnockKind Kind;
        // How it sounds: small, medium, large, punch, stab, slash.
        internal byte Sound;
        // The point is relative to the victim's head.
        internal float X, Y, Z, Ix, Iy, Iz, Strength, Damage;

        private static bool Bound(float value, float limit) => Math.Abs(value) <= limit;

        internal bool Valid => Victim != 0 && Kind <= KnockKind.Throw && Sound <= Slash && Bound(X,4) && Bound(Y,4) && Bound(Z,4) &&
            Bound(Ix,500) && Bound(Iy,500) && Bound(Iz,500) && Strength >= 0 && Strength <= 2000 && Damage >= 0 && Damage <= 1000;

        internal void Write(byte[] b, uint sequence)
        {
            PosePacket.Write(b,32,sequence);
            PosePacket.Write(b,36,(uint)Victim);
            PosePacket.Write(b,40,(uint)(Victim >> 32));
            PosePacket.Write(b,44,(uint)Kind | (uint)Sound << 8);
            var values = new[] { X,Y,Z,Ix,Iy,Iz,Strength,Damage };
            for (int i = 0; i < values.Length; i++) PosePacket.WriteFloat(b,48+i*4,values[i]);
        }

        internal static Knock Read(byte[] b)
        {
            float At(int i) => PosePacket.ReadFloat(b,48+i*4);
            uint kind = PosePacket.Read(b,44);
            return new Knock
            {
                Victim = PosePacket.Read(b,36) | (ulong)PosePacket.Read(b,40) << 32, Kind = (KnockKind)(byte)kind, Sound = (byte)(kind >> 8),
                X = At(0), Y = At(1), Z = At(2), Ix = At(3), Iy = At(4), Iz = At(5), Strength = At(6), Damage = At(7)
            };
        }
    }
}
