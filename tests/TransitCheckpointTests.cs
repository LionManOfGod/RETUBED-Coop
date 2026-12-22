using System;
using System.IO;
using System.Linq;
using System.Text;
using RetubedCoop;

static partial class Program
{
    static void TransitCheckpoints()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var dir = root.FullName;
            var key = Guid.NewGuid();
            var other = Guid.NewGuid();
            var bytes = Encoding.UTF8.GetBytes("{\"Step\":2}");
            void Reject(Action act,string reason)
            {
                try { act(); }
                catch (InvalidDataException) { return; }
                throw new Exception(reason);
            }
            Reject(() => TransitCheckpoint.Stage(dir,key,Array.Empty<byte>()),"staged empty checkpoint");
            var stage = TransitCheckpoint.Stage(dir,key,bytes);
            var path = Directory.GetFiles(dir).Single();
            Reject(() => TransitCheckpoint.Find(dir,other),"accepted foreign transition");
            Reject(() => TransitCheckpoint.Stage(dir,key,bytes),"overwrote live checkpoint");
            File.WriteAllBytes(path,Array.Empty<byte>());
            Reject(stage.Promote,"promoted zero-length staged checkpoint");
            File.WriteAllBytes(path,bytes.Take(bytes.Length-1).ToArray());
            Reject(() => TransitCheckpoint.Find(dir,key).Read(),"accepted partial JSON");
            File.WriteAllText(path,"{\"Step\":3}");
            Reject(stage.Promote,"promoted altered but syntactically valid JSON");
            File.WriteAllBytes(path,bytes);
            File.WriteAllBytes(stage.Final,bytes);
            Reject(() => TransitCheckpoint.Find(dir,key),"accepted staged and final copies");
            Reject(stage.Promote,"overwrote existing destination");
            File.Delete(stage.Final);
            var otherStage = TransitCheckpoint.Stage(dir,other,bytes);
            Reject(() => TransitCheckpoint.Find(dir),"host guessed between transitions");
            var recovered = TransitCheckpoint.Find(dir,key);
            Check(recovered.Staged && recovered.Read().SequenceEqual(bytes),"exact-key staged recovery");
            recovered.Promote();
            var final = TransitCheckpoint.Find(dir,key);
            Check(!final.Staged && final.Read().SequenceEqual(bytes),"promoted once");
            TransitCheckpoint.Abandon(dir);
            Reject(() => TransitCheckpoint.Find(dir),"resurrected abandoned checkpoint");
            Reject(() => TransitCheckpoint.Stage(dir,key,bytes),"reused abandoned key");
            Check(!File.Exists(otherStage.Final) && !File.Exists(stage.Final),"abandoned both forms");
            string legacy = Path.Combine(dir,Guid.NewGuid().ToString("N")+".json");
            File.WriteAllBytes(legacy+".new",bytes);
            Reject(() => TransitCheckpoint.Find(dir).Read(),"unverified legacy staging accepted");
            File.Move(legacy+".new",legacy);
            Check(TransitCheckpoint.Find(dir).Read().SequenceEqual(bytes),"legacy final remains readable");
            File.WriteAllBytes(legacy,Array.Empty<byte>());
            Reject(() => TransitCheckpoint.Find(dir).Read(),"accepted zero-length final checkpoint");
            Console.WriteLine("PASS staged transit recovery, truncation, collision, abandonment and legacy final");
        }
        finally { root.Delete(true); }
    }
}
