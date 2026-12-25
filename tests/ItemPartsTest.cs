using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RetubedCoop;

static partial class Program
{
    // Get back takes the owner's parts out of whatever they are on or in, and nothing else.
    static void ItemPartsTest()
    {
        static JObject Part(int seed, string more = "") => JObject.Parse("{\"ItemDef\":\"x\",\"InstanceSeed\":" + seed + ",\"Components\":[" + more + "]}");
        static JObject Item(int[][] links, params JObject[] parts) => new JObject
        {
            ["Objects"] = new JArray(parts.Cast<object>().ToArray()),
            ["Affixments"] = new JArray(links.Select(l => (object)new JObject { ["ObjectIndices"] = new JArray(l.Cast<object>().ToArray()), ["IsMultiGrab"] = false }).ToArray()),
            ["GridSize"] = "1,1"
        };
        static void Need(bool ok, string what) { if (!ok) throw new InvalidOperationException("Item parts: " + what); }
        static string Well(int magazine) => "{\"Id\":\"well\",\"State\":{\"MagazineObjectIndex\":" + magazine + "}}";
        static JObject Gun() => Item(new[] { new[] { 0, 1 }, new[] { 0, 2 } }, Part(10, Well(2)), Part(11), Part(12));

        // The sight in the middle goes. The magazine moves up one place and the gun still finds it.
        var gun = Gun();
        var parts = new ItemParts(new HashSet<int> { 11 });
        Need(!parts.Clean(gun) && parts.Loose.Count == 0 && parts.Found.SetEquals(new[] { 11 }), "the sight took more along");
        Need(gun["Objects"].Count() == 2 && gun["Affixments"].Count() == 1 && gun.SelectToken("Affixments[0].ObjectIndices[1]").Value<int>() == 1, "the links are wrong");
        Need(gun.SelectToken("Objects[0].Components[0].State.MagazineObjectIndex").Value<int>() == 1, "the gun lost its magazine");

        // The magazine goes. The well is empty.
        gun = Gun();
        parts = new ItemParts(new HashSet<int> { 12 });
        Need(!parts.Clean(gun) && gun.SelectToken("Objects[0].Components[0].State.MagazineObjectIndex").Value<int>() == -1, "the well is not empty");

        // The gun goes. What others put on it stays, each by itself.
        gun = Gun();
        parts = new ItemParts(new HashSet<int> { 10, 11 });
        Need(parts.Clean(gun) && parts.Loose.Count == 1 && ItemParts.Seeds(parts.Loose[0].ToString()).SequenceEqual(new[] { 12 }), "the other player's magazine is gone");
        Need(!parts.Loose[0]["Affixments"].Any(), "a link to nothing is left");

        // A stash page, with the item itself, one inside a pack, and a pack that is the owner's with something in it.
        JObject Pocket(JObject inside) => new JObject { ["Id"] = "pocket", ["State"] = new JObject { ["contents"] = inside } };
        JObject Pack(int seed, JObject inside) { var pack = Part(seed); ((JArray)pack["Components"]).Add(Pocket(inside)); return Item(Array.Empty<int[]>(), pack); }
        JObject Stored(JObject item) => new JObject { ["contents"] = item, ["rectMin"] = "0,0" };
        JObject One(int seed) => Item(Array.Empty<int[]>(), Part(seed));
        var page = new JObject { ["gridSize"] = "5,5", ["items"] = new JArray(Stored(One(1)), Stored(Pack(2, One(3))), Stored(Pack(4, One(5))), Stored(One(6))) };
        parts = new ItemParts(new HashSet<int> { 1, 3, 4 });
        parts.CleanInside(page);
        Need(parts.Found.SetEquals(new[] { 1, 3, 4 }), "not everything was found");
        Need(ItemParts.Seeds(page.ToString()).SequenceEqual(new[] { 2, 6 }) && page["items"].Count() == 2, "the page is wrong: " + page);
        Need(page.SelectToken("items[0].contents.Objects[0].Components[0].State.contents").Type == JTokenType.Null, "the pocket is not empty");
        Need(parts.Loose.Count == 1 && ItemParts.Seeds(parts.Loose[0].ToString()).SequenceEqual(new[] { 5 }), "what was in the pack is gone");

        // Nothing of theirs, nothing changes. New numbers are new and never 0.
        gun = Gun();
        parts = new ItemParts(new HashSet<int> { 99 });
        Need(!parts.Clean(gun) && parts.Found.Count == 0 && JToken.DeepEquals(gun, Gun()), "it changed");
        ItemParts.Renumber(gun);
        var seeds = ItemParts.Seeds(gun.ToString());
        Need(seeds.Distinct().Count() == 3 && !seeds.Any(s => s is 10 or 11 or 12), "the numbers are not new");
        Console.WriteLine("PASS item parts");
    }
}
