using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Mod = RetubedCoop.PoseSession.ModEntry;

namespace RetubedCoop
{
    // Guest: gets the mods that a server asks for, and only after the player said yes. Nothing comes from the server
    // itself: it only names mods. They are looked up in the launcher's public list, where Tim has accepted each version,
    // come from their authors' own GitHub releases, and have to match the size and SHA-256 written in that list.
    // Only new mods are added. One that is there in another version is loaded right now, and stays the launcher's business.
    internal sealed class ModFetch
    {
        internal const string List = "https://raw.githubusercontent.com/TimBuckrue/RETUBED-Mods/main/index.json";
        private const string Agent = "RETUBED-coop-mod"; // The same for everybody.
        private const long MostList = 4 << 20, MostFile = 256 << 20, MostInside = 512 << 20;
        private const int MostFiles = 5000, MostMods = 20, MostHops = 5;
        private static readonly HashSet<string> hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com", "github-releases.githubusercontent.com", "objects-origin.githubusercontent.com"
        };
        private static readonly Regex id = new Regex(@"^[A-Za-z0-9][A-Za-z0-9_.\-]{0,99}\z"), sha = new Regex(@"^[0-9a-f]{64}\z"),
            odd = new Regex("[\\\\/:*?\"<>|\\x00-\\x1f]"), device = new Regex(@"^(con|prn|aux|nul|com\d|lpt\d)(\.|\z)", RegexOptions.IgnoreCase);

        internal sealed class Item { internal string Id, Name, Author, Version, Url, File, Sha; internal long Size; }
        internal sealed class Refused : Exception { internal Refused(string why) : base(why) { } }
        internal enum Step { Looking, Asking, Getting, Done, Failed }

        internal volatile Step Now = Step.Looking;
        internal volatile string Why = "";
        internal IReadOnlyList<Item> Items { get; private set; } = new Item[0];
        internal long Bytes => Items.Sum(i => i.Size);
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly string plugins;
        private volatile bool placing;
        private readonly HashSet<string> have;
        internal static Action<string> Log = text => { };

        internal ModFetch(IEnumerable<Mod> wanted, IEnumerable<string> have, string plugins, string off)
        {
            this.plugins = plugins;
            this.have = new HashSet<string>(have, StringComparer.OrdinalIgnoreCase);
            var asked = wanted.ToList();
            Work(async () =>
            {
                var text = System.Text.Encoding.UTF8.GetString(await Get(List, MostList, -1, u => u.Host == "raw.githubusercontent.com"));
                Items = Plan(JObject.Parse(text), asked, this.have, name => TurnedOff(off, name));
                Now = Step.Asking;
            });
        }

        // The player said yes to exactly what Items shows.
        internal void Yes()
        {
            if (Now != Step.Asking) return;
            Now = Step.Getting;
            Work(async () =>
            {
                // Nothing is put in place until every file is here and right.
                var files = new List<(Item Mod, byte[] Data)>();
                foreach (var item in Items)
                {
                    var data = await Get(item.Url, MostFile, item.Size, u => hosts.Contains(u.Host));
                    if (Hash(data) != item.Sha) throw new Refused(item.Name + " is not the file from the list");
                    files.Add((item, data));
                }
                placing = true;
                foreach (var (item, data) in files)
                {
                    stop.Token.ThrowIfCancellationRequested();
                    Place(item, data, plugins);
                }
                Now = Step.Done;
            });
        }

        internal void Stop() => stop.Cancel();

        private void Work(Func<Task> what) => Task.Run(async () =>
        {
            try { await what(); }
            catch (Refused error) { Why = error.Message; Now = Step.Failed; }
            catch (Exception error)
            {
                Why = placing ? "the mod could not be saved" : error is HttpRequestException || error is TaskCanceledException || error is IOException ? "GitHub could not be reached" : "it did not work";
                Now = Step.Failed;
                Log("[Mods] " + error);
            }
        });

        // What to download, needed mods first.
        internal static List<Item> Plan(JObject list, IReadOnlyList<Mod> wanted, ICollection<string> have, Func<string, bool> off)
        {
            if ((int?)list["format"] != 1 || !(list["mods"] is JArray mods)) throw new Refused("the mod list has a newer format");
            var plan = new List<Item>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(string name, string version, string least)
            {
                if (!seen.Add(name)) return;
                string plugin = name;
                if (seen.Count > MostMods) throw new Refused("these are too many mods");
                var entry = mods.OfType<JObject>().FirstOrDefault(m => string.Equals((string)m["id"], name, StringComparison.OrdinalIgnoreCase)) ??
                    mods.OfType<JObject>().FirstOrDefault(m => (m["provides"] as JArray ?? new JArray()).Any(p => string.Equals((string)p, name, StringComparison.OrdinalIgnoreCase)));
                string shown = entry == null ? name : Plain((string)entry["name"], name);
                if (have.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    if (version == null) return; // Something else needs it, and it is there.
                    throw new Refused($"you have another version of {shown}. Update it in the RETUBED launcher");
                }
                if (off(plugin)) throw new Refused($"you have {shown}, but it is off. Turn it on in the RETUBED launcher");
                if (entry == null) throw new Refused(shown + " is not in the mod list");
                // One download can hold several plugins that the server names.
                if (plan.Any(p => p.Id == (string)entry["id"])) return;
                if ((string)entry["kind"] != "bepinex") throw new Refused(shown + " can only be installed with the RETUBED launcher");
                var versions = (entry["versions"] as JArray ?? new JArray()).OfType<JObject>().ToList();
                var pick = version != null ? versions.FirstOrDefault(v => Same((string)v["version"], version)) :
                    versions.Where(v => least == null || Number((string)v["version"]) >= Number(least)).OrderByDescending(v => Number((string)v["version"])).FirstOrDefault();
                if (pick == null) throw new Refused($"{shown} {version ?? least} is not in the mod list");
                foreach (var need in (pick["dependencies"] as JArray ?? new JArray()).OfType<JObject>()) Add((string)need["id"] ?? "", null, (string)need["min_version"]);
                var item = new Item
                {
                    Id = (string)entry["id"], Name = shown, Author = Plain((string)entry["author"], "?"), Version = (string)pick["version"], Url = (string)pick["url"] ?? "", File = (string)pick["file"] ?? "",
                    Sha = (string)pick["sha256"] ?? "", Size = (long?)pick["size"] ?? 0
                };
                bool zip = item.File.EndsWith(".zip", StringComparison.OrdinalIgnoreCase), dll = item.File.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
                if (!id.IsMatch(item.Id) || !Safe(item.Id) || !Safe(item.File) || !zip && !dll || !sha.IsMatch(item.Sha) || item.Size <= 0 || item.Size > MostFile ||
                    !Uri.TryCreate(item.Url, UriKind.Absolute, out var at) || at.Scheme != "https" || at.Host != "github.com") throw new Refused(shown + " has a faulty entry in the mod list");
                plan.Add(item);
            }
            foreach (var mod in wanted) Add(mod.Id, mod.Version, null);
            return plan;
        }

        // The launcher keeps mods that are off in a folder of their own. A second copy of one would only confuse it.
        internal static bool TurnedOff(string folder, string plugin)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return false;
            return Directory.EnumerateFiles(folder, "*.dll", SearchOption.AllDirectories).Any(f => new FileInfo(f).Length < 64 << 20 && Declares(File.ReadAllBytes(f), plugin));
        }

        // [BepInPlugin(id, name, version)] as it is written in the file: three texts. A mod that only needs the other one has fewer.
        internal static bool Declares(byte[] file, string plugin)
        {
            var name = System.Text.Encoding.UTF8.GetBytes(plugin);
            if (name.Length == 0 || name.Length > 127) return false;
            for (int i = 0; i + 3 + name.Length < file.Length; i++)
            {
                if (file[i] != 1 || file[i + 1] != 0 || file[i + 2] != name.Length) continue;
                int at = i + 3, k = 0;
                while (k < name.Length && Lower(file[at + k]) == Lower(name[k])) k++;
                if (k < name.Length) continue;
                at += k;
                bool texts = true;
                for (int t = 0; t < 2 && texts; t++)
                {
                    texts = at < file.Length && file[at] > 0 && file[at] < 128 && at + 1 + file[at] < file.Length;
                    if (texts) for (int c = 1; c <= file[at]; c++) texts &= file[at + c] >= 32;
                    if (texts) at += 1 + file[at];
                }
                if (texts && at + 1 < file.Length && file[at] == 0 && file[at + 1] == 0) return true;
            }
            return false;
        }
        private static int Lower(byte c) => c >= 'A' && c <= 'Z' ? c + 32 : c;

        private static string Plain(string text, string other)
        {
            text = new string((text ?? "").Where(c => c >= 32 && c != '<' && c != '>').Take(60).ToArray()).Trim();
            return text == "" ? other : text;
        }

        private static Version Number(string text)
        {
            var parts = (text ?? "").Split('.').Select(p => int.TryParse(p, out int n) ? n : 0).Concat(new[] { 0, 0, 0, 0 }).Take(4).ToArray();
            return new Version(parts[0], parts[1], parts[2], parts[3]);
        }
        private static bool Same(string a, string b) => a != null && Number(a) == Number(b);

        internal static bool Safe(string name) => name.Length > 0 && name.Length <= 120 && name != "." && name != ".." && !odd.IsMatch(name) && !device.IsMatch(name) && name == name.TrimEnd(' ', '.');

        internal static string Hash(byte[] data)
        {
            using (var one = SHA256.Create()) return string.Concat(one.ComputeHash(data).Select(b => b.ToString("x2")));
        }

        // Never more bytes than expected, and every hop of the way has to be a known one.
        private async Task<byte[]> Get(string url, long most, long exact, Func<Uri, bool> known)
        {
            using (var web = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromMinutes(5) })
            {
                web.DefaultRequestHeaders.UserAgent.ParseAdd(Agent);
                var at = new Uri(url);
                for (int hop = 0; hop <= MostHops; hop++)
                {
                    if (at.Scheme != "https" || !known(at)) throw new Refused("a download led somewhere unknown");
                    using (var answer = await web.GetAsync(at, HttpCompletionOption.ResponseHeadersRead, stop.Token))
                    {
                        int code = (int)answer.StatusCode;
                        if (code >= 300 && code < 400 && answer.Headers.Location != null) { at = new Uri(at, answer.Headers.Location); continue; }
                        if (answer.StatusCode != HttpStatusCode.OK) throw new HttpRequestException("HTTP " + code);
                        using (var from = await answer.Content.ReadAsStreamAsync())
                        using (var all = new MemoryStream())
                        {
                            var part = new byte[1 << 16];
                            for (int got; (got = await from.ReadAsync(part, 0, part.Length, stop.Token)) > 0;)
                            {
                                all.Write(part, 0, got);
                                if (all.Length > (exact >= 0 ? exact : most)) throw new Refused("a file is larger than the list says");
                            }
                            if (exact >= 0 && all.Length != exact) throw new Refused("a file did not come whole");
                            return all.ToArray();
                        }
                    }
                }
                throw new Refused("a download led in circles");
            }
        }

        // Into a folder of its own among the plugins, where the launcher finds it as well.
        internal static void Place(Item item, byte[] data, string plugins)
        {
            string home = Path.Combine(plugins, item.Id), made = Path.Combine(plugins, ".coop-" + Guid.NewGuid().ToString("N"));
            if (Directory.Exists(home) || File.Exists(home)) throw new Refused(item.Name + " is there already. Start RETUBED again");
            try
            {
                Directory.CreateDirectory(made);
                if (item.File.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) File.WriteAllBytes(Path.Combine(made, item.File), data);
                else Unpack(item, data, made);
                if (!Directory.EnumerateFiles(made, "*.dll", SearchOption.AllDirectories).Any()) throw new Refused(item.Name + " has no plugin in it");
                Directory.Move(made, home);
            }
            finally { if (Directory.Exists(made)) Directory.Delete(made, true); }
        }

        private static void Unpack(Item item, byte[] data, string into)
        {
            using (var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read))
            {
                if (zip.Entries.Count > MostFiles) throw new Refused(item.Name + " has too many files");
                var files = new List<(string[] Path, ZipArchiveEntry Entry)>();
                var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in zip.Entries)
                {
                    string name = entry.FullName.Replace('\\', '/');
                    if (name.EndsWith("/")) continue;
                    var parts = name.Split('/').Where(p => p != "" && p != ".").ToArray();
                    // 0xA000: a link.
                    if (name.StartsWith("/") || parts.Length == 0 || !parts.All(Safe) || name.Length > 180 || (entry.ExternalAttributes >> 16 & 0xF000) == 0xA000 ||
                        !taken.Add(string.Join("/", parts))) throw new Refused(item.Name + " has a faulty file name in it");
                    files.Add((parts, entry));
                }
                bool Layout(string p) => p.Equals("bepinex", StringComparison.OrdinalIgnoreCase) || p.Equals("plugins", StringComparison.OrdinalIgnoreCase) ||
                    p.Equals("patchers", StringComparison.OrdinalIgnoreCase) || p.Equals("config", StringComparison.OrdinalIgnoreCase);
                // Everything in one folder: without it.
                for (int i = 0; i < 2 && files.Count > 0 && files.All(f => f.Path.Length > 1 && f.Path[0].Equals(files[0].Path[0], StringComparison.OrdinalIgnoreCase)) && !Layout(files[0].Path[0]); i++)
                    files = files.Select(f => (f.Path.Skip(1).ToArray(), f.Entry)).ToList();
                long left = MostInside;
                foreach (var (path, entry) in files)
                {
                    var rest = path;
                    if (rest.Length > 1 && rest[0].Equals("bepinex", StringComparison.OrdinalIgnoreCase)) rest = rest.Skip(1).ToArray();
                    if (rest.Length > 1 && rest[0].Equals("plugins", StringComparison.OrdinalIgnoreCase)) rest = rest.Skip(1).ToArray();
                    else if (rest.Length != path.Length || rest.Length > 1 && Layout(rest[0])) throw new Refused(item.Name + " can only be installed with the RETUBED launcher");
                    if (rest[0].EndsWith("_Data", StringComparison.OrdinalIgnoreCase) || rest[0].Equals("winhttp.dll", StringComparison.OrdinalIgnoreCase)) throw new Refused(item.Name + " would change the game itself");
                    string to = Path.Combine(new[] { into }.Concat(rest).ToArray());
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    using (var from = entry.Open())
                    using (var file = new FileStream(to, FileMode.CreateNew))
                    {
                        var part = new byte[1 << 16];
                        for (int got; (got = from.Read(part, 0, part.Length)) > 0;)
                        {
                            if ((left -= got) < 0) throw new Refused(item.Name + " is too large");
                            file.Write(part, 0, got);
                        }
                    }
                }
            }
        }
    }
}
