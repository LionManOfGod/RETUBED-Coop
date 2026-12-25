using System;
using System.Net;

namespace RetubedCoop
{
    // What the guide in the Hub does. The host decides, everybody shows it.
    internal struct GuideState
    {
        internal byte Line, Count, Shirt;
        // Who he holds his shirt out to.
        internal ulong For;
        internal bool Down;
        internal uint Progress;
    }

    public sealed partial class PoseSession
    {
        internal const byte GuideLines = 16, GuideChoices = 7, GuideShirts = 3;
        internal event Action<GuideState> GuideShown;
        internal event Action<ulong, byte> GuideAsked;
        private uint guideSequence = (uint)Environment.TickCount, guideSeen;
        private bool guideKnown;

        internal void PublishGuide(GuideState state)
        {
            if (LocalId == 0 || host != null || tracks.Count == 0) return;
            var data = new byte[52];
            PosePacket.WriteHeader(data,session,room,84,LocalId);
            PosePacket.Write(data,32,++guideSequence);
            data[36] = state.Line;
            data[37] = state.Count;
            data[38] = (byte)(state.Down ? 1 : 0);
            data[39] = state.Shirt;
            PosePacket.Write(data,40,state.Progress);
            PosePacket.Write(data,44,(uint)state.For);
            PosePacket.Write(data,48,(uint)(state.For >> 32));
            Tell(data,data.Length,0,false);
        }

        // Guest: this player picked something to say to the guide.
        internal bool AskGuide(byte choice)
        {
            if (LocalId == 0 || host == null || choice >= GuideChoices) return false;
            var data = new byte[40];
            PosePacket.WriteHeader(data,session,room,85,LocalId);
            PosePacket.Write(data,32,++guideSequence);
            data[36] = choice;
            Tell(data,data.Length,0,true);
            return true;
        }

        private bool ReceiveGuide(int length)
        {
            if (host == null || length != 52 || !PosePacket.ReadHeader(incoming,length,session,room,84,length,out ulong player) || player == LocalId ||
                incoming[36] >= GuideLines || incoming[38] > 1 || incoming[39] >= GuideShirts || PosePacket.Read(incoming,40) > Squad.WakeFull) return false;
            uint sequence = PosePacket.Read(incoming,32);
            if (guideKnown && unchecked((int)(sequence-guideSeen)) <= 0) return true;
            guideKnown = true;
            guideSeen = sequence;
            GuideShown?.Invoke(new GuideState { Line = incoming[36], Count = incoming[37], Down = incoming[38] == 1, Progress = PosePacket.Read(incoming,40),
                Shirt = incoming[39], For = PosePacket.Read(incoming,44) | (ulong)PosePacket.Read(incoming,48) << 32 });
            return true;
        }

        private bool ReceiveGuideAsk(IPEndPoint source, int length)
        {
            if (host != null || length != 40 || !PosePacket.ReadHeader(incoming,length,session,room,85,length,out ulong player) ||
                !routes.TryGetValue(player,out var route) || !route.Equals(source) || incoming[36] >= GuideChoices) return false;
            if (Fresh(player,85,PosePacket.Read(incoming,32))) GuideAsked?.Invoke(player,incoming[36]);
            return true;
        }
    }
}
