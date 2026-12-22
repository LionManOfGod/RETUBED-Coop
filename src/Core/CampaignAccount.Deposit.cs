using System;
using System.IO;
using System.Linq;

namespace RetubedCoop
{
    public sealed partial class CampaignAccount
    {
        private const uint DepositFormat = 0x31504544; // DEP1

        private const uint ExtractionFormat = 0x32504544; // DEP2, uses an independent stage.

        // Only the host supplies this record. A failed ordinary save must not
        // depend on the same locked temporary file to record recovery.
        internal void SaveExtraction(string record, Action staged = null)
        {
            CheckDepositBase();
            var additions = new[] { record };
            try
            {
                Save(Balance,additions);
                return;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                // Refuse to replace an account that changed during the failed attempt.
                CheckDepositBase();
            }
            CommitDeposit(ExtractionFormat,Balance,additions,staged,out _);
        }

        internal FileStream LockExtractionTrial(bool alternate) =>
            new FileStream(path + (alternate ? ".extract" : ".new"),FileMode.CreateNew,
                FileAccess.Write,FileShare.None,4096,FileOptions.DeleteOnClose);

        // A failed stage leaves the physical coin available. Publishing the
        // decision commits it to this holder even if replacement must wait.
        internal void CreditDeposit(int balance, Action staged, out bool committed)
        {
            committed = false;
            if (balance <= Balance) throw new InvalidDataException("Invalid deposit amount.");
            CheckDepositBase();
            CommitDeposit(DepositFormat,balance,Array.Empty<string>(),staged,out committed);
        }

        private void CheckDepositBase()
        {
            RequireSettledCheckout();
            if (TradePending(path)) throw new IOException("Unfinished trade in this slot.");
            RecoverDeposit();
            if (Exists) VerifyCheckout(Balance,false);
            else if (Balance != 0 || stash.Count != 0 || receipts.Count != 0 || File.Exists(path+".bak"))
                throw new InvalidDataException("Missing deposit account.");
        }

        private void CommitDeposit(uint format,int balance,string[] additions,Action staged,out bool committed)
        {
            committed = false;
            string marker = path+".deposit";
            string stage = path + (format == ExtractionFormat ? ".extract" : ".new");
            WriteAccount(stage,balance,additions);
            if (stash.Capacity < stash.Count + additions.Length) stash.Capacity = stash.Count + additions.Length;
            using (var output = new FileStream(marker+".new",FileMode.Create,FileAccess.Write,FileShare.None))
            using (var writer = new BinaryWriter(output))
            {
                writer.Write(format);
                writer.Write(profile.ToByteArray());
                writer.Write(Fingerprint(path));
                writer.Write(Fingerprint(stage));
                writer.Flush();
                output.Flush(true);
            }
            File.Move(marker+".new",marker);
            // Recovery will pay this holder even if the interruption hook throws
            // before replacement. Keep the live account in agreement with it.
            committed = true;
            Balance = balance;
            stash.AddRange(additions);
            staged?.Invoke();
            try { PromoteDeposit(stage); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Irrevocable. The next open or write finishes the replacement.
                // Reporting failure would allow the same coin to be spent twice.
            }
        }

        private void PromoteDeposit(string stage)
        {
            ReplaceAccount(stage,path);
            File.Delete(path+".deposit");
        }

        private void RecoverDeposit()
        {
            string marker = path+".deposit";
            if (!File.Exists(marker)) return;
            if (TradePending(path)) throw new InvalidDataException("Conflicting account decisions.");
            byte[] before, after;
            string stage;
            using (var input = File.OpenRead(marker))
            using (var reader = new BinaryReader(input))
            {
                if (input.Length != 84) throw new InvalidDataException("Invalid deposit length.");
                uint format = reader.ReadUInt32();
                stage = path + (format == ExtractionFormat ? ".extract" : ".new");
                if ((format != DepositFormat && format != ExtractionFormat) ||
                    new Guid(reader.ReadBytes(16)) != profile)
                    throw new InvalidDataException("Wrong deposit decision or holder.");
                before = reader.ReadBytes(32);
                after = reader.ReadBytes(32);
            }
            var current = Fingerprint(path);
            if (after.All(b => b == 0) || before.SequenceEqual(after))
                throw new InvalidDataException("Invalid deposit update.");
            if (current.SequenceEqual(after)) File.Delete(marker);
            else if (current.SequenceEqual(before) && Fingerprint(stage).SequenceEqual(after))
                PromoteDeposit(stage);
            else throw new InvalidDataException("Deposit conflicts with saved account.");
        }
    }
}
