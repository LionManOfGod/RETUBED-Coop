using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RetubedCoop
{
    // Takes single parts out of a saved item, by their numbers.
    internal sealed partial class ItemParts
    {
        private readonly HashSet<int> seeds;
        internal readonly HashSet<int> Found = new HashSet<int>();
        // What was on or in a part that is gone.
        internal readonly List<JObject> Loose = new List<JObject>();
        internal ItemParts(HashSet<int> seeds) => this.seeds = seeds;

        internal static List<int> Seeds(string json)
        {
            const string key = "\"InstanceSeed\":";
            var found = new List<int>();
            for (int at = json.IndexOf(key, StringComparison.Ordinal); at >= 0; at = json.IndexOf(key, at, StringComparison.Ordinal))
            {
                at += key.Length;
                while (at < json.Length && json[at] == ' ') at++;
                int end = at;
                while (end < json.Length && (json[end] == '-' || char.IsDigit(json[end]))) end++;
                if (int.TryParse(json.Substring(at, end - at), NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed) && seed != 0) found.Add(seed);
            }
            return found;
        }

        // Gives every part a new number, so an old copy can always be told apart.
        internal static void Renumber(JObject item)
        {
            foreach (var number in item.Descendants().OfType<JProperty>().Where(p => p.Name == "InstanceSeed").ToArray())
                number.Value = BitConverter.ToInt32(RoomExchange.Random(4), 0) | 1;
        }

        private static bool IsItem(JToken token) => token is JObject o && o["Objects"] is JArray && o["Affixments"] is JArray;

        // The items right inside, not what is inside those.
        private static IEnumerable<JObject> Inside(JToken token)
        {
            foreach (var child in token.Children())
                if (IsItem(child)) yield return (JObject)child;
                else foreach (var item in Inside(child)) yield return item;
        }

        internal void CleanInside(JToken token)
        {
            foreach (var item in Inside(token).ToArray())
            {
                if (!Clean(item)) continue;
                if (item.Parent is JProperty place)
                {
                    // One thing on a list of stored things, or what a pocket holds.
                    if (place.Parent.Parent is JArray) place.Parent.Remove();
                    else place.Value = JValue.CreateNull();
                }
                else item.Remove();
            }
        }

        // True when nothing of this item stays together.
        internal bool Clean(JObject item)
        {
            var objects = (JArray)item["Objects"];
            var leaving = new List<int>();
            for (int i = 0; i < objects.Count; i++)
            {
                CleanInside(objects[i]);
                if (objects[i]["InstanceSeed"] is JValue seed && seeds.Contains((int)seed)) leaving.Add(i);
            }
            if (leaving.Count == 0) return false;
            foreach (int i in leaving)
            {
                Found.Add((int)objects[i]["InstanceSeed"]);
                foreach (var kept in Inside(objects[i])) Loose.Add((JObject)kept.DeepClone());
            }
            if (leaving[0] == 0)
            {
                for (int i = 1; i < objects.Count; i++)
                {
                    if (leaving.Contains(i)) continue;
                    var alone = (JObject)item.DeepClone();
                    Keep(alone, new List<int> { i });
                    Loose.Add(alone);
                }
                return true;
            }
            Keep(item, Enumerable.Range(0, objects.Count).Where(i => !leaving.Contains(i)).ToList());
            return false;
        }

        // Parts name each other by their place on the list.
        private static void Keep(JObject item, List<int> stay)
        {
            var objects = (JArray)item["Objects"];
            var links = (JArray)item["Affixments"];
            for (int i = objects.Count - 1; i >= 0; i--) if (!stay.Contains(i)) objects.RemoveAt(i);
            foreach (var part in objects) Point(part, stay);
            foreach (var link in links.ToArray())
            {
                Point(link, stay);
                if (link["ObjectIndices"] is not JArray left || left.Count < 2) link.Remove();
            }
        }

        private static void Point(JToken token, List<int> stay)
        {
            if (IsItem(token)) return;
            if (token is JProperty named)
            {
                if (named.Name.EndsWith("ObjectIndex", StringComparison.Ordinal) && named.Value.Type == JTokenType.Integer) { named.Value = stay.IndexOf((int)named.Value); return; }
                if ((named.Name == "ObjectIndices" || named.Name == "ConnectedCompoundMagazineIndices") && named.Value is JArray list)
                {
                    named.Value = new JArray(list.Select(v => stay.IndexOf((int)v)).Where(v => v >= 0));
                    return;
                }
            }
            foreach (var child in token.Children().ToArray()) Point(child, stay);
        }
    }
}
