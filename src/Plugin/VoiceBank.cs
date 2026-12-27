using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using Random = UnityEngine.Random;

namespace RetubedCoop
{
    // Recorded lines, by character and by what happens: timmy-1/pain.wav, timmy-1/pain-2.wav and so on.
    // They come with the mod, in a folder beside the plugin, and from a folder that players can put
    // recordings into, as files or as the zip that the recorder page makes. The players' replace the mod's.
    // Inside the plugin they made it too large for the launcher to read, which then refused its updates.
    internal static class VoiceBank
    {
        internal const int MaxTakes = 20;
        private const int MaxBytes = 12_000_000, MaxSeconds = 30;

        internal sealed class Take
        {
            // Character/line-number. Every game finds the same recording by it.
            internal string Name, Text;
            internal int Number;
            internal Func<byte[]> Read;
            private AudioClip clip;
            private bool bad;
            internal AudioClip Clip
            {
                get
                {
                    if (clip || bad) return clip;
                    try
                    {
                        clip = GuideVoice.Clip(Name, Read());
                        if (clip.length > MaxSeconds) throw new InvalidDataException($"longer than {MaxSeconds} seconds");
                    }
                    catch (Exception error)
                    {
                        bad = true;
                        clip = null;
                        Debug.LogWarning($"[Voices] Cannot use {Name}: {error.Message}");
                    }
                    return clip;
                }
            }
            // The same for the game's own sound. Unpacking a line takes several milliseconds and is done aside.
            internal sealed class Recording { internal byte[] Pcm; internal int Rate; internal float Length; }
            private System.Threading.Tasks.Task<Recording> loading;
            // Null while it is not there yet, or for good when it is no use.
            internal Recording Ready()
            {
                loading ??= System.Threading.Tasks.Task.Run(() =>
                {
                    var (samples, rate) = GuideVoice.Decode(Read());
                    if (samples.Length > (long)MaxSeconds * rate) throw new InvalidDataException($"longer than {MaxSeconds} seconds");
                    Loudness.Level(samples, rate);
                    return new Recording { Pcm = GameSound.Pcm(samples), Rate = rate, Length = samples.Length / (float)rate };
                });
                if (!loading.IsCompleted || bad) return null;
                if (loading.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) return loading.Result;
                bad = true;
                Debug.LogWarning($"[Voices] Cannot use {Name}: {loading.Exception?.GetBaseException().Message}");
                return null;
            }
            internal bool Bad => bad;
            internal void Drop() { if (clip) UnityEngine.Object.Destroy(clip); }
        }

        private static readonly Regex recording = new Regex(@"^(?:.*/)?([a-z]+(?:-\d)?)/([a-z]+(?:-[a-z]+)*?)(?:-(\d{1,2}))?\.wav$", RegexOptions.CultureInvariant),
            script = new Regex(@"^(?:.*/)?([a-z]+(?:-\d)?)/lines\.txt$", RegexOptions.CultureInvariant);
        private static readonly Dictionary<string, List<Take>> lines = new Dictionary<string, List<Take>>();
        private static readonly Dictionary<string, Take> last = new Dictionary<string, Take>();
        private static string stamp;
        internal static string Folder;
        internal static int Count => lines.Values.Sum(l => l.Count);

        internal static void Open(string folder)
        {
            Folder = folder;
            try
            {
                Directory.CreateDirectory(folder);
                byte[] help = GuideShirt.Resource("VOICES.txt");
                string path = Path.Combine(folder, "README.txt");
                if (help != null && (!File.Exists(path) || new FileInfo(path).Length != help.Length)) File.WriteAllBytes(path, help);
            }
            catch (Exception error) { Debug.LogWarning("[Voices] Cannot prepare the folder: " + error.Message); }
        }

        // The recordings that come with the mod.
        internal static string[] Own()
        {
            try
            {
                string folder = Path.Combine(Path.GetDirectoryName(typeof(VoiceBank).Assembly.Location), "Voices");
                if (Directory.Exists(folder)) return Directory.GetFiles(folder, "*.zip").OrderBy(f => f, StringComparer.Ordinal).ToArray();
                Debug.LogWarning("[Voices] The mod's own recordings are missing.");
            }
            catch (Exception error) { Debug.LogWarning("[Voices] Cannot read the mod's own recordings: " + error.Message); }
            return new string[0];
        }

        // Before a level needs them. Does nothing while the folder is as it was.
        internal static void Refresh()
        {
            var files = new List<FileInfo>();
            try
            {
                if (Folder != null && Directory.Exists(Folder))
                    files = new DirectoryInfo(Folder).GetFiles("*", SearchOption.AllDirectories).Where(f => f.Extension.ToLowerInvariant() is ".wav" or ".zip" or ".txt")
                        .OrderBy(f => f.Extension.ToLowerInvariant() == ".zip" ? 0 : 1).ThenBy(f => f.LastWriteTimeUtc).ThenBy(f => f.FullName, StringComparer.Ordinal).ToList();
            }
            catch (Exception error) { Debug.LogWarning("[Voices] Cannot read the folder: " + error.Message); }
            string now = string.Join("|", files.Select(f => f.FullName + f.Length + "/" + f.LastWriteTimeUtc.Ticks));
            if (now == stamp) return;
            stamp = now;
            foreach (var list in lines.Values) foreach (var take in list) take.Drop();
            lines.Clear();
            last.Clear();
            var words = new Dictionary<string, string>();
            foreach (string path in Own()) Unpack(Path.GetFileName(path), () => File.OpenRead(path), words);
            foreach (var file in files)
            {
                if (file.Extension.ToLowerInvariant() == ".zip") { Unpack(file.Name, () => file.OpenRead(), words); continue; }
                Add(file.Directory.Name.ToLowerInvariant() + "/" + file.Name.ToLowerInvariant(), file.Length, () => File.ReadAllBytes(file.FullName), words);
            }
            foreach (var list in lines.Values)
            {
                list.Sort((a, b) => a.Number - b.Number);
                foreach (var take in list) if (words.TryGetValue(take.Name, out string text)) take.Text = text;
            }
            Debug.Log($"[Voices] {Count} recordings: " + string.Join(", ", lines.GroupBy(l => l.Key.Split('/')[0]).Select(g => $"{g.Key} {g.Sum(l => l.Value.Count)}")));
        }

        private static void Unpack(string label, Func<Stream> open, Dictionary<string, string> words)
        {
            byte[] Entry(string name)
            {
                using var zip = new ZipArchive(open(), ZipArchiveMode.Read);
                using var from = zip.GetEntry(name).Open();
                using var to = new MemoryStream();
                var part = new byte[65536];
                // The size that a zip states may be wrong.
                for (int got; (got = from.Read(part, 0, part.Length)) > 0;)
                {
                    to.Write(part, 0, got);
                    if (to.Length > MaxBytes) throw new InvalidDataException("too large");
                }
                return to.ToArray();
            }
            try
            {
                using var zip = new ZipArchive(open(), ZipArchiveMode.Read);
                foreach (var entry in zip.Entries.Take(5000))
                {
                    string name = entry.FullName;
                    Add(name.Replace('\\', '/').ToLowerInvariant(), entry.Length, () => Entry(name), words);
                }
            }
            catch (Exception error) { Debug.LogWarning($"[Voices] Cannot use {label}: {error.Message}"); }
        }

        private static void Add(string path, long size, Func<byte[]> read, Dictionary<string, string> words)
        {
            if (size <= 0 || size > MaxBytes) return;
            var text = script.Match(path);
            if (text.Success)
            {
                try
                {
                    // pain-2: What was really said.
                    foreach (string row in System.Text.Encoding.UTF8.GetString(read()).Split('\n'))
                    {
                        int at = row.IndexOf(':');
                        if (at > 0) words[text.Groups[1].Value + "/" + row.Substring(0, at).Trim()] = row.Substring(at + 1).Trim();
                    }
                }
                catch (Exception error) { Debug.LogWarning($"[Voices] Cannot read {path}: {error.Message}"); }
                return;
            }
            var found = recording.Match(path);
            int number = found.Groups[3].Success ? int.Parse(found.Groups[3].Value) : 1;
            if (!found.Success || number < 1 || number > MaxTakes) return;
            string line = found.Groups[1].Value + "/" + found.Groups[2].Value;
            if (!lines.TryGetValue(line, out var list)) lines[line] = list = new List<Take>();
            list.RemoveAll(t => t.Number == number);
            list.Add(new Take { Name = line + (number == 1 ? "" : "-" + number), Number = number, Read = read });
        }

        internal static List<Take> Takes(string character, string line) => lines.TryGetValue(character + "/" + line, out var list) ? list : none;
        private static readonly List<Take> none = new List<Take>();

        // Any of them, but not the same one twice in a row.
        internal static Take Next(string character, string line)
        {
            var list = Takes(character, line);
            if (list.Count == 0) return null;
            string key = character + "/" + line;
            last.TryGetValue(key, out var before);
            var choice = list.Where(t => t != before || list.Count == 1).ToArray();
            return last[key] = choice[Random.Range(0, choice.Length)];
        }

        // The one with this name, or another one for the same moment.
        internal static Take Find(string name)
        {
            var parts = recording.Match(name + ".wav");
            if (!parts.Success) return null;
            var list = Takes(parts.Groups[1].Value, parts.Groups[2].Value);
            return list.FirstOrDefault(t => t.Name == name) ?? list.FirstOrDefault();
        }
    }
}
