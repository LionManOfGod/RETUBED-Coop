using System;

namespace RetubedCoop
{
    // Type 9 reserves bit 31 for sandbox, bit 30 for Shuffle and bit 0 for weather.
    // Each stage uses exactly its number of possible levels as its radix.
    internal static class CampaignRoute
    {
        internal const uint Shuffled = 1u << 30;
        private const uint Limit = Shuffled >> 1;

        internal static uint Pack(int campaign,int count,bool weather,int[] sizes,int[] selected,bool shuffled = false)
        {
            if (count < 1 || campaign < 0 || campaign >= count || sizes.Length != selected.Length)
                throw new ArgumentException("Invalid campaign selection.");
            ulong value = 0;
            for (int i=sizes.Length-1;i>=0;i--)
            {
                if (sizes[i]<1 || selected[i]<0 || selected[i]>=sizes[i])
                    throw new ArgumentException("Invalid stage variant.");
                value = value*(uint)sizes[i]+(uint)selected[i];
                if (value >= Limit) throw new OverflowException("Campaign route too large.");
            }
            value = value*(uint)count+(uint)campaign;
            if (value >= Limit) throw new OverflowException("Campaign route too large.");
            return ((uint)value<<1) | (weather ? 1u : 0u) | (shuffled ? Shuffled : 0u);
        }

        internal static int Index(uint options,int count)
        {
            if (count<1 || (options & 0x80000000u)!=0) throw new ArgumentException("Invalid campaign route.");
            return (int)(((options & ~Shuffled)>>1)%(uint)count);
        }

        internal static int[] Unpack(uint options,int count,int[] sizes)
        {
            Index(options,count);
            uint value = ((options & ~Shuffled)>>1)/(uint)count;
            var result = new int[sizes.Length];
            for (int i=0;i<sizes.Length;i++)
            {
                if (sizes[i]<1) throw new ArgumentException("Empty stage.");
                result[i] = (int)(value%(uint)sizes[i]);
                value /= (uint)sizes[i];
            }
            if (value!=0) throw new ArgumentException("Unknown campaign variant.");
            return result;
        }
    }
}
