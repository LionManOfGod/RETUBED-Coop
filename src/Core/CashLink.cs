using System;
using System.IO;

namespace RetubedCoop
{
    // A player's own save supplies the money for a co-op account. The host
    // keeps a base so (balance - base) is everything co-op has ever paid or
    // charged that player. The player's save remembers how much of that total
    // it has applied. A crash or a lost packet on either side settles later.
    internal static class CashLink
    {
        private const int Magic = 0x31484343, Size = 40;
        internal const int MaxMoney = 1000000000;

        private static string FilePath(string folder, Guid owner) => Path.Combine(folder, owner.ToString("N") + ".cash");

        internal static int Open(CampaignAccount account, string folder, int money, int applied)
        {
            string path = FilePath(folder, account.Owner);
            int before = account.Balance;
            if (File.Exists(path))
            {
                using var reader = new BinaryReader(File.OpenRead(path));
                if (reader.BaseStream.Length != Size || reader.ReadInt32() != Magic ||
                    new Guid(reader.ReadBytes(16)) != account.Owner) throw new InvalidDataException("Invalid cash record.");
                bool pending = reader.ReadInt32() != 0;
                int oldBase = reader.ReadInt32();
                reader.ReadInt32();
                int newBase = reader.ReadInt32(), newBalance = reader.ReadInt32();
                // An interrupted update left either the old or new balance.
                before = pending && account.Balance != newBalance ? oldBase : newBase;
            }
            money = Math.Max(0, Math.Min(MaxMoney, money));
            long net = (long)account.Balance - before;
            int balance = (int)Math.Max(0, Math.Min(MaxMoney, money + net - applied));
            int opened = checked((int)(balance - net));
            Write(path, account.Owner, true, before, account.Balance, opened, balance);
            if (balance != account.Balance) account.Save(balance);
            Write(path, account.Owner, false, before, account.Balance, opened, balance);
            return opened;
        }

        private static void Write(string path, Guid owner, bool pending, int oldBase, int oldBalance, int newBase, int newBalance)
        {
            using (var output = new FileStream(path + ".new", FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(output))
            {
                writer.Write(Magic);
                writer.Write(owner.ToByteArray());
                writer.Write(pending ? 1 : 0);
                writer.Write(oldBase);
                writer.Write(oldBalance);
                writer.Write(newBase);
                writer.Write(newBalance);
                writer.Flush();
                output.Flush(true);
            }
            if (File.Exists(path)) File.Replace(path + ".new", path, null);
            else File.Move(path + ".new", path);
        }
    }
}
