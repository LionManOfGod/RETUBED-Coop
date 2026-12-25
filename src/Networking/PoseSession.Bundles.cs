using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // What goes to one player in one frame travels in as few packets as possible. The messages share the
        // start of their header, which names the version, session and room, and one seal.
        private const byte BundlePacket = 98;
        private const int Shared = 24, PartHead = 3, BundleLimit = 1080;

        private sealed class Bundle
        {
            internal readonly byte[] Data = new byte[BundleLimit];
            internal int Length;
        }

        private readonly Dictionary<IPEndPoint,Bundle> bundles = new Dictionary<IPEndPoint,Bundle>();
        private readonly byte[] bundled = new byte[1233];

        // Whoever turns this on calls Flush at the end of each frame.
        internal bool Bundling;
        internal long WirePackets { get; private set; }
        internal long WireBytes { get; private set; }

        private bool SharesHeader(byte[] data, int length)
        {
            if (length < Shared || data[0] != 'R' || data[1] != 'C' || data[2] != PosePacket.Version || PosePacket.Read(data,20) != room) return false;
            for (int i = 0; i < 16; i++) if (data[4+i] != session[i]) return false;
            return true;
        }

        private void Queue(byte[] data, int length, IPEndPoint target)
        {
            int part = PartHead+length-Shared;
            bool fits = Bundling && Shared+part <= BundleLimit && SharesHeader(data,length);
            if (!bundles.TryGetValue(target,out var bundle))
            {
                if (!fits) { Wire(data,length,target); return; }
                bundles.Add(target,bundle = new Bundle());
            }
            if (!fits || bundle.Length+part > BundleLimit) Flush(target,bundle);
            if (!fits) { Wire(data,length,target); return; }
            var into = bundle.Data;
            if (bundle.Length == 0)
            {
                Buffer.BlockCopy(data,0,into,0,Shared);
                into[3] = BundlePacket;
                bundle.Length = Shared;
            }
            int at = bundle.Length, size = length-Shared;
            into[at] = (byte)size;
            into[at+1] = (byte)(size >> 8);
            into[at+2] = data[3];
            Buffer.BlockCopy(data,Shared,into,at+PartHead,size);
            bundle.Length += part;
        }

        internal void Flush()
        {
            foreach (var entry in bundles) Flush(entry.Key,entry.Value);
            // A player who left or came back from another address.
            if (bundles.Count > MaxPeers*2) bundles.Clear();
        }

        private void Flush(IPEndPoint target, Bundle bundle)
        {
            if (bundle.Length == 0) return;
            Wire(bundle.Data,bundle.Length,target);
            bundle.Length = 0;
        }

        private void Wire(byte[] data, int length, IPEndPoint target)
        {
            WirePackets++;
            WireBytes += length+SecureLink.Overhead;
            if (!socket.TrySend(sealedOut,link.Seal(data,length,sealedOut),target)) Dropped++;
        }

        // Each message counts by itself. One that is refused does not hold back the rest.
        private void Take(IPEndPoint source, int length, long now)
        {
            if (length < 4 || incoming[3] != BundlePacket) { Judge(source,length,now); return; }
            if (!SharesHeader(incoming,length)) { Refuse(length); return; }
            Buffer.BlockCopy(incoming,0,bundled,0,length);
            for (int at = Shared; at < length;)
            {
                int size = at+PartHead <= length ? bundled[at] | bundled[at+1] << 8 : int.MaxValue;
                if (size > length-at-PartHead || bundled[at+2] == BundlePacket) { Refuse(length); return; }
                Buffer.BlockCopy(bundled,0,incoming,0,Shared);
                incoming[3] = bundled[at+2];
                Buffer.BlockCopy(bundled,at+PartHead,incoming,Shared,size);
                Judge(source,Shared+size,now);
                at += PartHead+size;
            }
        }

        private void Judge(IPEndPoint source, int length, long now)
        {
            if (length >= 0 && Process(source,length,now)) Accepted++;
            else Refuse(length);
        }

        private void Refuse(int length)
        {
            Rejected++;
            Refused[length > 3 ? incoming[3] : 0]++;
        }
    }
}
