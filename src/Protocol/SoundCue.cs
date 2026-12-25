using System;
using System.Text;

namespace RetubedCoop
{
    internal enum CueKind : byte { Plain, Gunshot, ObjectImpact, ProjectileImpact, Flash, Voice }

    // A sound that one player's game made and the others have no cause for.
    internal sealed class SoundCue
    {
        internal const int MaxSize = 480, Fixed = 90, MaxParameters = 4, MaxText = 160;
        // On the source: 0 stays at the position, 1 to 3 are a player's head and hands.
        // On an enemy it is the limb.
        internal int A, B, C, D;
        internal float X, Y, Z;
        internal ulong Enemy;
        internal CueKind Kind;
        internal byte Part, Occlusion;
        internal float First, Second, Third;
        internal (string Name, float Value)[] Parameters = Array.Empty<(string, float)>();
        internal string Speech = "";

        internal bool Valid
        {
            get
            {
                if ((A | B | C | D) == 0 || Kind > CueKind.Voice || Occlusion > 3 || Part > 3 || Parameters.Length > MaxParameters ||
                    !Bound(X,10000) || !Bound(Y,10000) || !Bound(Z,10000) || !Bound(First,1000) || !Bound(Second,1000) || !Bound(Third,1000) ||
                    Encoding.UTF8.GetByteCount(Speech) > MaxText) return false;
                foreach (var entry in Parameters)
                    if (string.IsNullOrEmpty(entry.Name) || entry.Name.Length > 32 || !Bound(entry.Value,100000)) return false;
                return true;
            }
        }
        private static bool Bound(float value, float limit) => Math.Abs(value) <= limit;

        internal int Write(byte[] b, uint sequence)
        {
            PosePacket.Write(b,32,sequence);
            PosePacket.Write(b,36,(uint)A); PosePacket.Write(b,40,(uint)B); PosePacket.Write(b,44,(uint)C); PosePacket.Write(b,48,(uint)D);
            PosePacket.WriteFloat(b,52,X); PosePacket.WriteFloat(b,56,Y); PosePacket.WriteFloat(b,60,Z);
            PosePacket.Write(b,64,(uint)Enemy); PosePacket.Write(b,68,(uint)(Enemy >> 32));
            PosePacket.WriteFloat(b,72,First); PosePacket.WriteFloat(b,76,Second); PosePacket.WriteFloat(b,80,Third);
            b[84] = (byte)Kind; b[85] = Part; b[86] = Occlusion; b[87] = (byte)Parameters.Length;
            int speech = Encoding.UTF8.GetBytes(Speech,0,Speech.Length,b,Fixed);
            b[88] = (byte)speech; b[89] = 0;
            int at = Fixed+speech;
            foreach (var entry in Parameters)
            {
                int n = Encoding.ASCII.GetBytes(entry.Name,0,entry.Name.Length,b,at+1);
                b[at] = (byte)n;
                PosePacket.WriteFloat(b,at+1+n,entry.Value);
                at += n+5;
            }
            return at;
        }

        internal static SoundCue Read(byte[] b, int length)
        {
            if (length < Fixed || length > MaxSize || b[87] > MaxParameters || b[88] > MaxText || b[89] != 0 || Fixed+b[88] > length) return null;
            var cue = new SoundCue
            {
                A = (int)PosePacket.Read(b,36), B = (int)PosePacket.Read(b,40), C = (int)PosePacket.Read(b,44), D = (int)PosePacket.Read(b,48),
                X = PosePacket.ReadFloat(b,52), Y = PosePacket.ReadFloat(b,56), Z = PosePacket.ReadFloat(b,60),
                Enemy = PosePacket.Read(b,64) | (ulong)PosePacket.Read(b,68) << 32,
                First = PosePacket.ReadFloat(b,72), Second = PosePacket.ReadFloat(b,76), Third = PosePacket.ReadFloat(b,80),
                Kind = (CueKind)b[84], Part = b[85], Occlusion = b[86],
                Speech = Encoding.UTF8.GetString(b,Fixed,b[88]), Parameters = new (string,float)[b[87]]
            };
            int at = Fixed+b[88];
            for (int i = 0; i < cue.Parameters.Length; i++)
            {
                if (at >= length || at+5+b[at] > length) return null;
                int n = b[at];
                cue.Parameters[i] = (Encoding.ASCII.GetString(b,at+1,n),PosePacket.ReadFloat(b,at+1+n));
                at += n+5;
            }
            return at == length && cue.Valid ? cue : null;
        }
    }
}
