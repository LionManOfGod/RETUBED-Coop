using System;
using System.Collections.Generic;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Two parity rows per outfit. The token fits in 16 bits, so its unused
        // upper half carries the length XOR without increasing the packet MTU.
        private sealed class PersonalRepairRow
        {
            internal readonly byte[] Data = new byte[ExtractedItem.Maximum];
            internal readonly byte[] Weighted = new byte[ExtractedItem.Maximum];
            internal bool HavePlain, HaveWeighted, Recovered;
            internal uint Sequence, Stamp, Seen, Expected;
            internal int Longest, RepairLength;
            internal long Started;

            internal void Begin(uint sequence, uint stamp, long now)
            {
                Array.Clear(Data,44,Data.Length-44);
                Array.Clear(Weighted,44,Weighted.Length-44);
                HavePlain = HaveWeighted = Recovered = false;
                Sequence = sequence;
                Stamp = stamp;
                Started = now;
                Seen = Expected = 0;
                Longest = RepairLength = 0;
            }

            internal void Add(byte[] packet,int length,int index)
            {
                Seen |= 1u << index;
                Longest = Math.Max(Longest,length);
                PersonalParity.Add(Data,Weighted,packet,length,index);
            }
        }

        private readonly byte[] firstRepair = new byte[ExtractedItem.Maximum];
        private readonly byte[] secondRepair = new byte[ExtractedItem.Maximum];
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
            row.Add(personalPacket,length,index);
        }

        internal void PublishPersonalRepair(Appearance look)
        {
            var row = outgoingRepair;
            if (host == null || !Playing || row.Seen == 0 || row.Seen == uint.MaxValue ||
                row.Sequence != look.Sequence[0] || row.Stamp != localFrame.TimeMilliseconds) return;
            void PublishRow(byte[] buffer,byte kind)
            {
                PosePacket.WriteHeader(buffer,session,room,kind,LocalId);
                PosePacket.Write(buffer,32,row.Sequence);
                PosePacket.Write(buffer,36,row.Stamp);
                PosePacket.Write(buffer,40,row.Seen);
                Send(buffer,host,row.Longest);
            }
            PublishRow(row.Data,57);
            if ((row.Seen & (row.Seen-1)) != 0) PublishRow(row.Weighted,58);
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
            if (row.Recovered) return false;
            if (parity)
            {
                bool plain = incoming[3] == 57;
                if ((plain ? row.HavePlain : row.HaveWeighted) ||
                    (row.Expected != 0 && (row.Expected != field || row.RepairLength != length)) ||
                    (row.Seen & ~field) != 0 || length < row.Longest) return false;
                track.ObserveOutfit(sequence);
                row.Expected = field;
                row.RepairLength = length;
                if (plain) row.HavePlain = true;
                else row.HaveWeighted = true;
                var buffer = plain ? row.Data : row.Weighted;
                for (int i=44;i<length;i++) buffer[i] ^= incoming[i];
            }
            else
            {
                if ((row.Seen & (1u << (int)field)) != 0) return false;
                row.Add(incoming,length,(int)field);
            }
            uint missing = row.Expected & ~row.Seen;
            if (missing == 0) return true;
            if ((row.Seen & ~row.Expected) != 0 || row.Longest > row.RepairLength) return false;
            uint rest = missing & (missing-1);
            if (rest != 0 && (!row.HavePlain || !row.HaveWeighted || (rest & (rest-1)) != 0)) return true;
            int first = 0;
            while ((missing & (1u << first)) == 0) first++;
            int second = -1;
            if (rest != 0)
            {
                second = first+1;
                while ((rest & (1u << second)) == 0) second++;
            }
            PersonalParity.Recover(row.Data,row.Weighted,row.RepairLength,row.HavePlain,
                first,second,firstRepair,secondRepair);
            int a = PrepareRecord(firstRepair,first,row), b = second < 0 ? 0 : PrepareRecord(secondRepair,second,row);
            if (a == 0 || (second >= 0 && b == 0) || Math.Max(row.Longest,Math.Max(a,b)) != row.RepairLength)
                return false;
            // Direct records remain eligible if a reconstructed record fails
            // ordinary token, ownership, outfit, hand or item validation.
            row.Recovered = true;
            bool accepted = AcceptPersonal(firstRepair,id,track,a,now);
            if (second >= 0) accepted |= AcceptPersonal(secondRepair,id,track,b,now);
            return accepted;
        }

        private static int PrepareRecord(byte[] packet,int index,PersonalRepairRow row)
        {
            int size = packet[46] | packet[47] << 8;
            if (size < ExtractedItem.Header || size > row.RepairLength) return 0;
            for (int i=size;i<row.RepairLength;i++) if (packet[i] != 0) return 0;
            packet[46] = packet[47] = 0;
            PosePacket.Write(packet,32,row.Sequence);
            PosePacket.Write(packet,36,row.Stamp);
            PosePacket.Write(packet,40,(uint)index);
            return size;
        }
    }
}
