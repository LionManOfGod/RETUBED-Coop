using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // One XOR row per outfit. The token fits in 16 bits, so its unused
        // upper half carries the length XOR without increasing the packet MTU.
        private sealed class PersonalRepairRow
        {
            internal readonly byte[] Data = new byte[ExtractedItem.Maximum];
            internal uint Sequence, Stamp, Seen, Expected;
            internal int Longest, RepairLength;
            internal long Started;

            internal void Begin(uint sequence, uint stamp, long now)
            {
                Array.Clear(Data,44,Data.Length-44);
                Sequence = sequence;
                Stamp = stamp;
                Started = now;
                Seen = Expected = 0;
                Longest = RepairLength = 0;
            }

            internal void Add(byte[] packet,int length,uint bit)
            {
                Seen |= bit;
                Longest = Math.Max(Longest,length);
                Fold(packet,length);
                Data[46] ^= (byte)length;
                Data[47] ^= (byte)(length >> 8);
            }

            internal void Fold(byte[] packet,int length)
            {
                for (int i=44;i<length;i++) Data[i] ^= packet[i];
            }
        }

        private readonly PersonalRepairRow outgoingRepair = new();
        private readonly Dictionary<ulong,PersonalRepairRow> repairs = new();

        private void RecordPersonal(uint sequence,uint stamp,int index,int length)
        {
            var row = outgoingRepair;
            if (row.Seen == 0 || sequence != row.Sequence || stamp != row.Stamp)
                row.Begin(sequence,stamp,0);
            // A slot must occur exactly once in a sender's snapshot.
            if ((uint)index >= Appearance.Capacity+2 || (row.Seen & (1u << index)) != 0)
            {
                row.Seen = uint.MaxValue;
                return;
            }
            row.Add(personalPacket,length,1u << index);
        }

        internal void PublishPersonalRepair(Appearance look)
        {
            var row = outgoingRepair;
            if (host == null || !Playing || row.Seen == 0 || row.Seen == uint.MaxValue ||
                row.Sequence != look.Sequence[0] || row.Stamp != localFrame.TimeMilliseconds) return;
            PosePacket.WriteHeader(row.Data,session,room,57,LocalId);
            PosePacket.Write(row.Data,32,row.Sequence);
            PosePacket.Write(row.Data,36,row.Stamp);
            PosePacket.Write(row.Data,40,row.Seen);
            Send(row.Data,host,row.Longest);
            row.Seen = 0;
        }

        // Called only for a validated guest route, pose age and live track.
        private bool TrackRepair(ulong id,RemoteTrack track,int length,long now,bool parity)
        {
            uint sequence = PosePacket.Read(incoming,32), stamp = PosePacket.Read(incoming,36);
            uint field = PosePacket.Read(incoming,40);
            if (parity && (field == 0 || field >> (Appearance.Capacity+2) != 0 ||
                (looks.TryGetValue(id,out var look) && look.Seen[0] &&
                (unchecked((int)(sequence-look.Sequence[0])) < 0 ||
                 (sequence == look.Sequence[0] && stamp != look.EquipmentStamp))))) return false;
            if (!repairs.TryGetValue(id,out var row))
            {
                repairs.Add(id,row = new PersonalRepairRow());
                row.Begin(sequence,stamp,now);
            }
            int delta = unchecked((int)(sequence-row.Sequence));
            if (delta > 0 || (delta < 0 && now-row.Started > 500)) row.Begin(sequence,stamp,now);
            if (sequence != row.Sequence || stamp != row.Stamp || now-row.Started > 500) return false;
            if (parity)
            {
                if (row.Expected != 0 || (row.Seen & ~field) != 0 || length < row.Longest) return false;
                row.Expected = field;
                row.RepairLength = length;
                row.Fold(incoming,length);
            }
            else
            {
                uint bit = 1u << (int)field;
                if ((row.Seen & bit) != 0) return false;
                row.Add(incoming,length,bit);
            }
            uint missing = row.Expected & ~row.Seen;
            if (missing == 0 || (missing & (missing-1)) != 0) return true;
            if ((row.Seen & ~row.Expected) != 0 || row.Longest > row.RepairLength) return false;
            int size = row.Data[46] | row.Data[47] << 8;
            if (size < ExtractedItem.Header || Math.Max(size,row.Longest) != row.RepairLength) return false;
            for (int i=size;i<row.RepairLength;i++) if (row.Data[i] != 0) return false;
            uint index = 0;
            while ((missing >> (int)index) != 1) index++;
            row.Data[46] = row.Data[47] = 0;
            PosePacket.Write(row.Data,32,sequence);
            PosePacket.Write(row.Data,36,stamp);
            PosePacket.Write(row.Data,40,index);
            // Reconstruct only the missing record, then apply the ordinary
            // token, ownership, outfit, hand and item validation.
            return AcceptPersonal(row.Data,id,track,size,now);
        }
    }
}
