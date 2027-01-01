using System;
using System.IO;
using System.Linq;

namespace RetubedCoop
{
    public sealed partial class CampaignAccount
    {
        // Keep an unanswered extraction separate from both blocked account stages.
        // The host can cancel it before returning the physical object to the world.
        private static string TubeHash(string file) =>
            Convert.ToBase64String(Fingerprint(file)).TrimEnd('=').Replace('/','_').Replace('+','.');

        internal string HoldTube(string slot, string record)
        {
            if (!InFolder(Path.Combine(slot,"guests"))) throw new InvalidDataException("Wrong tube slot.");
            CheckDepositBase();
            string name = Path.Combine(slot,"tube-" + profile.ToString("N") + "-");
            string temp = name + "writing";
            string before = TubeHash(path);
            WriteAccount(temp,Balance,new[] {record});
            string held = name + before + "-" + TubeHash(temp) + ".pending";
            if (Directory.GetFiles(slot,"tube-" + profile.ToString("N") + "-*.pending").Length != 0)
                throw new IOException("Unresolved extraction for this guest.");
            File.Move(temp,held);
            return held;
        }

        internal static int RecoverTubes(string slot)
        {
            int restored = 0;
            if (!Directory.Exists(slot)) return restored;
            foreach (var file in Directory.GetFiles(slot,"tube-*.pending"))
            {
                var parts = Path.GetFileNameWithoutExtension(file).Split('-');
                if (parts.Length != 4 || !Guid.TryParseExact(parts[1],"N",out var owner) || owner == Guid.Empty ||
                    (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0 ||
                    new FileInfo(file).Length > MaxBytes || parts[3] != TubeHash(file) || parts[2] == parts[3])
                    throw new InvalidDataException("Invalid held extraction.");
                var account = new CampaignAccount(Path.Combine(slot,"guests"),owner);
                var current = TubeHash(account.path);
                if (current == parts[3])
                {
                    File.Delete(file);
                    continue;
                }
                if (current != parts[2]) throw new InvalidDataException("Held extraction conflicts with the buyer account.");
                account.CheckDepositBase();
                var next = new CampaignAccount(slot,owner,false,file);
                if (next.Balance != account.Balance || next.RewardId != account.RewardId ||
                    next.Meat != account.Meat || next.Metal != account.Metal || next.Mustard != account.Mustard ||
                    next.Experience != account.Experience || !next.receipts.SetEquals(account.receipts) ||
                    next.stash.Count != account.stash.Count + 1 ||
                    !next.stash.Take(account.stash.Count).SequenceEqual(account.stash))
                    throw new InvalidDataException("Held extraction changed more than one stash item.");
                ReplaceAccount(file,account.path);
                restored++;
            }
            return restored;
        }
    }
}
