using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    // Short events between players that nobody has to confirm: sounds and wounds.
    public sealed partial class PoseSession
    {
        internal event Action<ulong,SoundCue> SoundReceived;
        // Player, a point relative to the head, and the damage.
        internal event Action<ulong,float,float,float,float> Wounded;
        private const int WoundSize = 52;
        private readonly byte[] cuePacket = new byte[SoundCue.MaxSize];
        private readonly Dictionary<(ulong,byte),EventWindow> eventWindows = new Dictionary<(ulong,byte),EventWindow>();
        private readonly List<(byte[] Data, ulong Except)> repeats = new List<(byte[],ulong)>();
        // A player who rejoins keeps the id. Counting on from the clock keeps the numbers new.
        private uint cueSequence = (uint)Environment.TickCount, woundSequence = (uint)Environment.TickCount;
        private long nextRepeat;

        private bool Fresh(ulong player, byte type, uint sequence)
        {
            if (!eventWindows.TryGetValue((player,type),out var window)) eventWindows.Add((player,type),window = new EventWindow());
            return window.Admit(sequence);
        }

        private void Tell(byte[] buffer, int length, ulong except, bool important)
        {
            if (host != null) Send(buffer,host,length); else Broadcast(buffer,except,length);
            if (!important || repeats.Count >= 64) return;
            var copy = new byte[length];
            Buffer.BlockCopy(buffer,0,copy,0,length);
            repeats.Add((copy,except));
        }

        private void RepeatEvents(long now)
        {
            if (repeats.Count == 0) { nextRepeat = now+30; return; }
            if (now < nextRepeat) return;
            nextRepeat = now+30;
            foreach (var (data,except) in repeats)
                if (host != null) Send(data,host,data.Length); else Broadcast(data,except,data.Length);
            repeats.Clear();
        }

        internal bool PublishSound(SoundCue cue, bool important)
        {
            if (LocalId == 0 || tracks.Count == 0 || !cue.Valid) return false;
            PosePacket.WriteHeader(cuePacket,session,room,76,LocalId);
            Tell(cuePacket,cue.Write(cuePacket,++cueSequence),0,important);
            return true;
        }

        private bool ReceiveSound(IPEndPoint source, int length)
        {
            if (length < SoundCue.Fixed || !PosePacket.ReadHeader(incoming,length,session,room,76,length,out ulong player) || player == LocalId ||
                host == null && (!routes.TryGetValue(player,out var route) || !route.Equals(source))) return false;
            var cue = SoundCue.Read(incoming,length);
            if (cue == null) return false;
            if (!Fresh(player,76,PosePacket.Read(incoming,32))) return true;
            if (host == null)
            {
                Buffer.BlockCopy(incoming,0,cuePacket,0,length);
                Tell(cuePacket,length,player,cue.Kind is CueKind.Gunshot or CueKind.Flash);
            }
            SoundReceived?.Invoke(player,cue);
            return true;
        }

        // An amount below zero heals: that share of what still shows goes away, -1 is all of it.
        internal void PublishWound(ulong player, float x, float y, float z, float amount)
        {
            if (host != null || !WoundValid(x,y,z,amount)) return;
            var data = new byte[WoundSize];
            PosePacket.WriteHeader(data,session,room,78,player);
            PosePacket.Write(data,32,++woundSequence);
            PosePacket.WriteFloat(data,36,x); PosePacket.WriteFloat(data,40,y); PosePacket.WriteFloat(data,44,z); PosePacket.WriteFloat(data,48,amount);
            Tell(data,data.Length,0,true);
            Wounded?.Invoke(player,x,y,z,amount);
        }

        private static bool WoundValid(float x, float y, float z, float amount) =>
            Math.Abs(x) <= 4 && Math.Abs(y) <= 4 && Math.Abs(z) <= 4 && (amount > 0 && amount <= 100000 || x == 0 && y == 0 && z == 0 && amount >= -1 && amount < 0);

        private bool ReceiveWound(int length)
        {
            if (host == null || !PosePacket.ReadHeader(incoming,length,session,room,78,WoundSize,out ulong player)) return false;
            float x = PosePacket.ReadFloat(incoming,36), y = PosePacket.ReadFloat(incoming,40), z = PosePacket.ReadFloat(incoming,44), amount = PosePacket.ReadFloat(incoming,48);
            if (!WoundValid(x,y,z,amount)) return false;
            // The host numbers all wounds in one row, whoever has them.
            if (Fresh(0,78,PosePacket.Read(incoming,32))) Wounded?.Invoke(player,x,y,z,amount);
            return true;
        }
    }
}
