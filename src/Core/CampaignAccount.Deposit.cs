using System;
using System.IO;
using System.Linq;

namespace RetubedCoop
{
    public sealed partial class CampaignAccount
    {
        private const uint DepositFormat = 0x31504544; // DEP1

        // A failed stage leaves the physical coin available. Publishing the
        // decision commits it to this holder even if replacement must wait.
        internal void CreditDeposit(int balance, Action staged, out bool committed)
        {
            committed = false;
            if (balance <= Balance) throw new InvalidDataException("Invalid deposit amount.");
            if (TradePending(path)) throw new IOException("Unfinished trade in this slot.");
            RecoverDeposit();
            if (Exists) VerifyCheckout(Balance,false);
            else if (Balance != 0 || stash.Count != 0 || receipts.Count != 0)
                throw new InvalidDataException("Missing deposit account.");
            string marker = path+".deposit";
            WriteAccount(path+".new",balance,Array.Empty<string>());
            using (var output = new FileStream(marker+".new",FileMode.Create,FileAccess.Write,FileShare.None))
            using (var writer = new BinaryWriter(output))
            {
                writer.Write(DepositFormat);
                writer.Write(profile.ToByteArray());
                writer.Write(Fingerprint(path));
                writer.Write(Fingerprint(path+".new"));
                writer.Flush();
                output.Flush(true);
            }
            File.Move(marker+".new",marker);
            // Recovery will pay this holder even if the interruption hook throws
            // before replacement. Keep the live account in agreement with it.
            committed = true;
            Balance = balance;
            staged?.Invoke();
            try { PromoteDeposit(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Irrevocable. The next open or write finishes the replacement.
                // Reporting failure would allow the same coin to be spent twice.
            }
        }

        private void PromoteDeposit()
        {
            ReplaceAccount(path+".new",path);
            File.Delete(path+".deposit");
        }

        private void RecoverDeposit()
        {
            string marker = path+".deposit";
            if (!File.Exists(marker)) return;
            if (TradePending(path)) throw new InvalidDataException("Conflicting account decisions.");
            byte[] before, after;
            using (var input = File.OpenRead(marker))
            using (var reader = new BinaryReader(input))
            {
                if (input.Length != 84 || reader.ReadUInt32() != DepositFormat ||
                    new Guid(reader.ReadBytes(16)) != profile)
                    throw new InvalidDataException("Wrong deposit decision or holder.");
                before = reader.ReadBytes(32);
                after = reader.ReadBytes(32);
            }
            var current = Fingerprint(path);
            if (after.All(b => b == 0) || before.SequenceEqual(after))
                throw new InvalidDataException("Invalid deposit update.");
            if (current.SequenceEqual(after)) File.Delete(marker);
            else if (current.SequenceEqual(before) && Fingerprint(path+".new").SequenceEqual(after))
                PromoteDeposit();
            else throw new InvalidDataException("Deposit conflicts with saved account.");
        }
    }
}
