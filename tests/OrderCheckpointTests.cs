using System;
using System.IO;
using RetubedCoop;

static partial class Program
{
    static void OrderCheckpointTests()
    {
        string folder = Path.Combine(Path.GetTempPath(), "orders-" + Guid.NewGuid().ToString("N"));
        string stem = Path.Combine(folder, "WorkOrders");
        string primary = stem + OrderCheckpoint.Extension;
        string backup = primary + ".bak";
        string Load(string path)
        {
            string value = File.ReadAllText(path + OrderCheckpoint.Extension);
            if (value == "broken") throw new InvalidDataException();
            if (value == "future") throw new InvalidOperationException();
            if (value == "busy") throw new IOException();
            return value;
        }
        void Reject<T>(string contents) where T : Exception
        {
            File.WriteAllText(primary, contents);
            try { OrderCheckpoint.Read(stem, Load, out _); }
            catch (Exception ex) when (ex is T)
            {
                Check(File.ReadAllText(primary) == contents, "failed load changed primary");
                return;
            }
            throw new Exception("unexpected work order rollback");
        }
        Directory.CreateDirectory(folder);
        try
        {
            Check(OrderCheckpoint.Read(stem, Load, out bool recovered) == null && !recovered, "fresh slot");
            Reject<InvalidDataException>("broken");
            File.Delete(primary);
            File.WriteAllText(backup, "previous");
            Check(OrderCheckpoint.Read(stem, Load, out recovered) == "previous" && recovered &&
                File.ReadAllText(primary) == "previous", "missing primary recovery");
            File.WriteAllText(primary, "current");
            Check(OrderCheckpoint.Read(stem, Load, out recovered) == "current" && !recovered, "prefer current");
            Reject<InvalidOperationException>("future");
            Reject<IOException>("busy");
            File.WriteAllText(primary, "broken");
            Check(OrderCheckpoint.Read(stem, Load, out recovered) == "previous" && recovered &&
                File.ReadAllText(primary) == "previous" && File.ReadAllText(backup) == "previous", "repair primary");
            var preserved = Directory.GetFiles(folder, "WorkOrders.corrupt.*");
            Check(preserved.Length == 1 && File.ReadAllText(preserved[0]) == "broken", "preserve damaged save");
            File.WriteAllText(backup, "broken");
            Reject<InvalidDataException>("broken");
            Check(File.ReadAllText(backup) == "broken" && Directory.GetFiles(folder, "*.restore.*").Length == 0,
                "failed recovery cleanup");
            Console.WriteLine("PASS work order checkpoint recovery");
        }
        finally { Directory.Delete(folder, true); }
    }
}
