using System;
using System.IO;

namespace RetubedCoop
{
    internal static class OrderCheckpoint
    {
        internal const string Extension = ".json.gz";

        // A denied read must never look like a new slot.
        private static bool Present(string file)
        {
            try { File.GetAttributes(file); return true; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        internal static T Read<T>(string stem, Func<string, T> load, out bool recovered) where T : class
        {
            recovered = false;
            string primary = stem + Extension;
            string backup = primary + ".bak";
            bool exists = Present(primary);
            if (exists)
            {
                try { return load(stem); }
                catch (InvalidDataException)
                {
                    if (!Present(backup)) throw;
                }
            }
            else if (!Present(backup)) return null;

            // Native saves require the extension. Validate a detached copy first,
            // then repair the primary before autosave can rotate it over the backup.
            string id = Guid.NewGuid().ToString("N");
            string stage = stem + ".restore." + id;
            string file = stage + Extension;
            File.Copy(backup, file);
            try
            {
                T restored = load(stage);
                if (exists) File.Replace(file, primary, stem + ".corrupt." + id + Extension);
                else File.Move(file, primary);
                recovered = true;
                return restored;
            }
            finally { File.Delete(file); }
        }
    }
}
