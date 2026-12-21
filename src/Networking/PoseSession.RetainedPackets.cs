using System;
using System.Net;
using System.Security.Cryptography;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private const int RetainedTag = 32;
        private uint? expectedGear;
        private readonly RetainedGear[] retained = new RetainedGear[Appearance.DropSlots];
        private uint receivedGear;
        private bool claimedGear;

        // Bind each page to the fresh post-load challenge, including retries.
        private byte[] GearProof(byte[] packet, int length, byte[] challenge, ulong owner)
        {
            using var mac = new HMACSHA256(routeKeys[owner]);
            mac.TransformBlock(challenge,32,16,null,0);
            mac.TransformFinalBlock(packet,0,length);
            return mac.Hash;
        }

        private void SendRetained(IPEndPoint source,ulong id,RetainedGear[] entries,uint mask)
        {
            var packet = new byte[ExtractedItem.Maximum+RetainedTag];
            PosePacket.WriteHeader(packet,session,room,54,id);
            PosePacket.Write(packet,32,mask);
            for (int i=0;i<entries.Length;i++)
            {
                var item = entries[i];
                if (item == null) continue;
                PosePacket.Write(packet,36,(uint)i);
                PosePacket.Write(packet,40,item.Token);
                PosePacket.Write(packet,44,item.Content);
                PosePacket.Write(packet,48,(uint)(item.Carrier+1) | (item.Grid ? 256u : 0));
                int length = (item.Snapshot ?? new ExtractedItem(item.Seed)).Write(packet);
                GearProof(packet,length,incoming,id).CopyTo(packet,length);
                Send(packet,source,length+RetainedTag);
            }
        }

        private bool ReceiveRetained(int length,long now)
        {
            if (host == null || probe == null || !layoutLoaded || TravelFailed || RejoinLayoutVerified ||
                now >= probeDeadline || length < ExtractedItem.Header+RetainedTag ||
                length > ExtractedItem.Maximum+RetainedTag ||
                !PosePacket.ReadHeader(incoming,length,session,room,54,length,out var id) || id != LocalId) return false;
            int size = length-RetainedTag;
            var proof = GearProof(incoming,size,probe,id);
            int diff = 0;
            for (int i=0;i<RetainedTag;i++) diff |= proof[i] ^ incoming[size+i];
            if (diff != 0) return false;
            uint mask = PosePacket.Read(incoming,32), index = PosePacket.Read(incoming,36);
            uint token = PosePacket.Read(incoming,40), content = PosePacket.Read(incoming,44);
            uint placement = PosePacket.Read(incoming,48);
            int carrier = (int)(placement & 255)-1;
            bool grid = (placement & 256) != 0;
            if (index >= retained.Length || (mask & (1u << (int)index)) == 0 ||
                token == 0 || token > 1024 || content == 0 || placement > 262 ||
                carrier >= Appearance.PhysicalSlots || (grid && carrier != 4) ||
                (index < Appearance.PhysicalSlots && placement != 0) ||
                (expectedGear.HasValue && mask != expectedGear.Value)) return false;
            var state = ExtractedItem.Read(incoming,size);
            if (state == null || (index < Appearance.PhysicalSlots && (state.Gun != null || state.Rounds != null)))
                return false;
            retained[index] = new RetainedGear {
                Token=token, Content=content, Seed=state.Seed, Carrier=carrier, Grid=grid,
                Snapshot=index < Appearance.PhysicalSlots ? null : state
            };
            receivedGear |= 1u << (int)index;
            CheckRetained(now);
            return true;
        }

        private void CheckRetained(long now)
        {
            if (!expectedGear.HasValue || (receivedGear & expectedGear.Value) != expectedGear.Value) return;
            for (int i=0;i<retained.Length;i++)
            {
                if ((expectedGear.Value & (1u<<i)) == 0) { retained[i] = null; continue; }
                lastGearToken = Math.Max(lastGearToken,retained[i].Token);
                for (int j=0;j<i;j++)
                    if (retained[j]?.Token == retained[i].Token) { TravelFailed = true; return; }
            }
            RejoinLayoutVerified = true;
            probeDeadline = now+15000;
        }

        // A host drop can happen after the last probe and before the first
        // accepted pose. Its receipt always wins, even on a repeated resume.
        private void ExcludeTransferred(uint token)
        {
            if (!restoringAnchor) return;
            for (int i=0;i<retained.Length;i++)
                if (retained[i]?.Token == token) retained[i] = null;
            lastGearToken = Math.Max(lastGearToken,token);
        }

        internal RetainedGear[] TakeRetained()
        {
            if (!Playing || !RejoinLayoutVerified || claimedGear) return null;
            claimedGear = true;
            return retained;
        }
    }
}
