namespace RetubedCoop
{
    // Two erasure rows for at most 26 equipment slots. Distinct nonzero
    // weights 1..26 and their pairwise XORs all fit in five bits.
    internal static class PersonalParity
    {
        private static readonly byte[] Products = new byte[32 * 256];
        private static readonly byte[] Quotients = new byte[32 * 256];

        static PersonalParity()
        {
            // GF(256), reduction polynomial x^8 + x^4 + x^3 + x^2 + 1.
            for (int weight=1; weight<32; weight++)
            for (int value=0; value<256; value++)
            {
                int product = 0, term = value;
                for (int bits=weight; bits!=0; bits>>=1)
                {
                    if ((bits & 1) != 0) product ^= term;
                    term <<= 1;
                    if (term >= 256) term ^= 0x11d;
                }
                Products[weight*256+value] = (byte)product;
                Quotients[weight*256+product] = (byte)value;
            }
        }

        internal static void Add(byte[] plain,byte[] weighted,byte[] record,int length,int slot)
        {
            int offset = (slot+1)*256;
            for (int i=44;i<length;i++)
            {
                byte value = i == 46 ? (byte)length : i == 47 ? (byte)(length >> 8) : record[i];
                plain[i] ^= value;
                weighted[i] ^= Products[offset+value];
            }
        }

        internal static void Recover(byte[] plain,byte[] weighted,int length,bool havePlain,
            int first,int second,byte[] a,byte[] b)
        {
            if (second < 0)
            {
                int divisor = (first+1)*256;
                for (int i=44;i<length;i++)
                    a[i] = havePlain ? plain[i] : Quotients[divisor+weighted[i]];
                return;
            }
            // Remove the second slot's contribution from the weighted sum
            // using the plain sum, then recover it from the first slot.
            int factor = (second+1)*256, difference = ((first+1) ^ (second+1))*256;
            for (int i=44;i<length;i++)
            {
                a[i] = Quotients[difference+(weighted[i] ^ Products[factor+plain[i]])];
                b[i] = (byte)(plain[i] ^ a[i]);
            }
        }
    }
}
