using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using RetubedCoop;
using Mod = RetubedCoop.PoseSession.ModEntry;

static partial class Program
{
    static void GetMods()
    {
        string hash = new string('a', 64);
        JObject Entry(string id, string version, string file, string needs = null, string url = null, string kind = "bepinex", string provides = null) => JObject.FromObject(new
        {
            id, kind, name = id + " mod", author = "Somebody", provides = provides == null ? new string[0] : new[] { provides },
            versions = new[] { new { version, url = url ?? "https://github.com/a/b/releases/download/v1/" + file, file, size = 100, sha256 = hash,
                dependencies = needs == null ? new object[0] : new object[] { new { id = needs, min_version = "1.2.0" } } } }
        });
        JObject List(params JObject[] mods) => JObject.FromObject(new { format = 1, mods });
        var none = new string[0];
        List<ModFetch.Item> Plan(JObject list, string id, string version, string[] have = null, Func<string, bool> off = null) =>
            ModFetch.Plan(list, new[] { new Mod(id, version, id) }, have ?? none, off ?? (x => false));
        void Refuses(Action what, string why)
        {
            try { what(); }
            catch (ModFetch.Refused error) { Check(error.Message.Contains(why), "refused for '" + error.Message + "' and not '" + why + "'"); return; }
            Check(false, "not refused: " + why);
        }

        var list = List(Entry("big.map", "0.1.0", "Map.zip", "kit"), Entry("kit", "1.4.0", "Kit.zip"));
        Check(string.Join(",", Plan(list, "Big.Map", "0.1.0").Select(i => i.Id)) == "kit,big.map", "what a mod needs comes first");
        Check(Plan(list, "big.map", "0.1", new[] { "KIT" }).Single().Id == "big.map", "what is there is not downloaded again");
        Check(Plan(List(Entry("pack", "1.0.0", "P.zip", provides: "in.side")), "in.side", "1.0.0").Single().Id == "pack", "a plugin is found by the download that holds it");
        Refuses(() => Plan(list, "big.map", "0.2.0"), "0.2.0 is not in the mod list");
        Refuses(() => Plan(list, "other", "1.0.0"), "not in the mod list");
        Refuses(() => Plan(list, "big.map", "0.1.0", new[] { "big.map" }), "another version");
        Refuses(() => Plan(list, "big.map", "0.1.0", null, x => x == "kit"), "it is off");
        Refuses(() => Plan(List(Entry("big.map", "0.1.0", "Map.zip", "kit")), "big.map", "0.1.0"), "kit is not in the mod list");
        Refuses(() => Plan(List(Entry("x", "1.0.0", "x.zip", kind: "quest")), "x", "1.0.0"), "launcher");
        foreach (string url in new[] { "http://github.com/a.zip", "https://github.com.evil.example/a.zip", "https://example.com/a.zip", "file:///c:/a.zip" })
            Refuses(() => Plan(List(Entry("x", "1.0.0", "x.zip", url: url)), "x", "1.0.0"), "faulty entry");
        foreach (string file in new[] { "../x.zip", "x.exe", "con.zip", "a:b.zip" })
            Refuses(() => Plan(List(Entry("x", "1.0.0", file, url: "https://github.com/a")), "x", "1.0.0"), "faulty entry");
        Refuses(() => Plan(List(Entry("..", "1.0.0", "x.zip")), "..", "1.0.0"), "faulty entry");

        string root = Path.Combine(Path.GetTempPath(), "coop-mods-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            byte[] Zip(params string[] names)
            {
                using var all = new MemoryStream();
                using (var zip = new ZipArchive(all, ZipArchiveMode.Create, true))
                    foreach (string name in names) using (var one = zip.CreateEntry(name).Open()) one.WriteByte(7);
                return all.ToArray();
            }
            ModFetch.Item Item(string id, string file = "x.zip") => new ModFetch.Item { Id = id, Name = id, File = file };
            ModFetch.Place(Item("flat"), Zip("manifest.json", "Flat.dll", "assets/a.png"), root);
            Check(File.Exists(Path.Combine(root, "flat", "Flat.dll")) && File.Exists(Path.Combine(root, "flat", "assets", "a.png")), "a plain zip");
            ModFetch.Place(Item("laid"), Zip("BepInEx/plugins/Laid.dll", "README.md"), root);
            Check(File.Exists(Path.Combine(root, "laid", "Laid.dll")), "a zip laid out as BepInEx");
            ModFetch.Place(Item("top"), Zip("Top/plugins/Top.dll", "Top/manifest.json"), root);
            Check(File.Exists(Path.Combine(root, "top", "Top.dll")), "a zip with one folder around it");
            ModFetch.Place(Item("bare", "Bare.dll"), new byte[] { 1 }, root);
            Check(File.Exists(Path.Combine(root, "bare", "Bare.dll")), "a bare plugin");
            Refuses(() => ModFetch.Place(Item("flat"), Zip("Flat.dll"), root), "there already");
            int before = Directory.GetFileSystemEntries(root).Length;
            foreach (string bad in new[] { "../out.dll", "/out.dll", "a/../../out.dll", "c:/out.dll", "nul.dll", "a\\..\\..\\out.dll" })
                Refuses(() => ModFetch.Place(Item("bad"), Zip("ok.dll", bad), root), "faulty file name");
            Refuses(() => ModFetch.Place(Item("bad"), Zip("a.dll", "A.dll"), root), "faulty file name");
            Refuses(() => ModFetch.Place(Item("bad"), Zip("plugins/a.dll", "patchers/b.dll"), root), "launcher");
            Refuses(() => ModFetch.Place(Item("bad"), Zip("BepInEx/core/a.dll", "x.dll"), root), "launcher");
            Refuses(() => ModFetch.Place(Item("bad"), Zip("RETUBED_Data/Managed/a.dll", "x.dll"), root), "game itself");
            Refuses(() => ModFetch.Place(Item("bad"), Zip("readme.txt"), root), "no plugin");
            Check(Directory.GetFileSystemEntries(root).Length == before && !File.Exists(Path.Combine(root, "..", "out.dll")), "a refused mod leaves nothing behind");
        }
        finally { Directory.Delete(root, true); }

        byte[] Texts(params string[] texts) => new byte[] { 9, 1, 0 }.Concat(texts.SelectMany(t => new[] { (byte)t.Length }.Concat(Encoding.UTF8.GetBytes(t)))).Concat(new byte[] { 0, 0, 5 }).ToArray();
        Check(ModFetch.Declares(Texts("retubed.TubeKit", "TubeKit", "1.4.0"), "retubed.tubekit"), "a plugin that is off is found");
        Check(!ModFetch.Declares(Texts("retubed.tubekit", "1.2.0"), "retubed.tubekit") && !ModFetch.Declares(Texts("retubed.tubekit"), "retubed.tubekit"), "a mod that only needs it is another one");
        Console.WriteLine("PASS getting a server's mods");
    }
}
