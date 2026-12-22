using System;
using System.IO;
using System.Linq;
using RetubedCoop;

static partial class Program
{
    static void PersonalUploads()
    {
        string folder = Path.Combine(Path.GetTempPath(),"coop-uploads-"+Guid.NewGuid().ToString("N"));
        var owner = Guid.NewGuid();
        var slot = Guid.NewGuid();
        var other = Guid.NewGuid();
        const string first = "extref://footlong.base/Item/First", second = "extref://footlong.base/Item/Second";
        string PathFor(Guid id) => Path.Combine(folder,id.ToString("N")+"."+owner.ToString("N")+".uploads");
        UploadJournal Open(Guid id)
        {
            var journal = new UploadJournal();
            journal.Bind(folder,owner,id);
            return journal;
        }
        try
        {
            var early = new UploadJournal();
            early.Record(first);
            early.Flush();
            Check(!Directory.Exists(folder),"uploads wait for host campaign identity");
            bool invalid = false;
            try { early.Bind(folder,owner,Guid.Empty); } catch (InvalidOperationException) { invalid = true; }
            Check(invalid && early.Scope == Guid.Empty,"empty scope cannot claim pending uploads");
            early.Bind(folder,owner,slot);
            invalid = false;
            try { early.Bind(folder,owner,other); } catch (InvalidOperationException) { invalid = true; }
            Check(invalid && early.Scope == slot,"bound uploads cannot move to another campaign");
            early.Flush();
            Check(Open(slot).Items.Single() == first && Open(other).Items.Count == 0,
                "confirmed upload survives restart only for the owning slot");
            var active = Open(slot);
            active.Record(first);
            active.Record(second);
            using (File.Open(PathFor(slot)+".new",FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                bool blocked = false;
                try { active.Flush(); } catch (IOException) { blocked = true; }
                Check(blocked && Open(slot).Items.Single() == first,"blocked upload preserves previous file");
            }
            active.Flush();
            Check(Open(slot).Items.OrderBy(x => x).SequenceEqual(new[] { first,second }),
                "retry merges confirmed uploads exactly once");
            void Reject(Guid profile,Guid account)
            {
                var journal = new UploadJournal();
                bool failed = false;
                try { journal.Bind(folder,profile,account); } catch (InvalidDataException) { failed = true; }
                Check(failed && journal.Scope == Guid.Empty && journal.Items.Count == 0,
                    "mismatched or damaged upload file cannot grant partial unlocks");
            }
            var alternate = Guid.NewGuid();
            var alternatePath = Path.Combine(folder,slot.ToString("N")+"."+alternate.ToString("N")+".uploads");
            var separate = new UploadJournal();
            separate.Bind(folder,alternate,slot);
            Check(separate.Items.Count == 0,"another player on the same machine has a separate record");
            separate.Record(second);
            separate.Flush();
            Check(File.Exists(alternatePath) && Open(slot).Items.Count == 2,"second profile cannot overwrite first");
            File.Copy(PathFor(slot),alternatePath,true);
            Reject(alternate,slot);
            File.Copy(PathFor(slot),PathFor(other));
            Reject(owner,other);
            var bytes = File.ReadAllBytes(PathFor(slot));
            bytes[45] ^= 1;
            File.WriteAllBytes(PathFor(other),bytes);
            Reject(owner,other);
            File.WriteAllBytes(PathFor(slot),bytes.Take(bytes.Length-1).ToArray());
            Reject(owner,slot);
            Console.WriteLine("PASS personal VendOS uploads, delayed campaign scope, locked retry and isolated recovery");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder,true); }
    }
}
