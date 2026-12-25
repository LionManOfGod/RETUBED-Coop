using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Serialization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Math = System.Math;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // "Get back" gives an item to its owner again and takes it from whoever has it now, so there is only one.
    // The owner's game tells the others which parts are its player's when it records an item. Each game remembers
    // that, and later only gives up what it was told about by the same player. What was already in its own save when
    // the room opened can never be asked for.
    internal static class Reclaims
    {
        internal const byte Claim = 8, Fetch = 9;
        private const int MaxSeeds = 400;
        private static readonly HashSet<int> own = new HashSet<int>(), foreign = new HashSet<int>();
        // What was recorded in this room, and who knows about it.
        private static readonly List<int[]> recorded = new List<int[]>();
        private static readonly Dictionary<ulong, int> told = new Dictionary<ulong, int>();
        private static readonly Dictionary<ulong, long> asked = new Dictionary<ulong, long>();
        private static readonly HashSet<ulong> busy = new HashSet<ulong>();
        private static int version;
        private static long next;
        private static PoseSession room;
        internal static Action<string> Said;
        internal static int Given { get; private set; }

        // Before anybody is in the room.
        internal static void Begin(PoseSession session)
        {
            room = session;
            own.Clear(); foreign.Clear(); recorded.Clear(); told.Clear(); asked.Clear(); busy.Clear();
            next = 0;
            session.Answering = (from, data) => Answer(session, from, data);
            if (!OwnSaves.Active || SaveManager.CurrentProfileIndex < 0 || !Singleton<InventoryManager>.I) return;
            foreach (var page in Singleton<InventoryManager>.I.Pages) own.UnionWith(ItemParts.Seeds(ItemParts.Json(page)));
            foreach (var item in OwnSaves.Inventory.DumpQueue) own.UnionWith(ItemParts.Seeds(ItemParts.Json(item)));
            foreach (var part in Object.FindObjectsByType<SerializableObjectRoot>(FindObjectsInactive.Include, FindObjectsSortMode.None)) own.Add(part.InstanceSeed);
            foreach (var claim in TakenItems.Own.Claims) own.ExceptWith(claim.Seeds);
        }

        internal static void Recorded(IEnumerable<int> seeds)
        {
            if (room != null) recorded.Add(seeds.Take(MaxSeeds).ToArray());
        }

        // Out of another player's stash. Their game says so too, a moment later.
        internal static void Took(HashSet<int> seeds)
        {
            var entries = TakenItems.Own.Entries;
            foreach (int seed in seeds) if (!own.Contains(seed) && !entries.Any(e => e.Seeds.Contains(seed))) foreign.Add(seed);
        }

        // Another player's thing. Who gives it back or passes it on keeps no record of it.
        internal static bool Theirs(int seed) => seed != 0 && (foreign.Contains(seed) || TakenItems.Own.Claims.Any(c => c.Seeds.Contains(seed)));

        internal static void Want(List<int> seeds)
        {
            var saved = TakenItems.Own;
            saved.Wanted.Add(seeds);
            if (saved.Wanted.Count > 100) saved.Wanted.RemoveAt(0);
            version++;
            next = 0;
        }

        internal static void Update(PoseSession session, long now)
        {
            if (session == null || session != room || now < next || !OwnSaves.Active || SaveManager.CurrentProfileIndex < 0) return;
            next = now + 1000;
            foreach (ulong id in session.Tracks.Keys.ToArray())
            {
                if (busy.Contains(id)) continue;
                told.TryGetValue(id, out int known);
                if (known < recorded.Count)
                {
                    int upTo = Math.Min(recorded.Count, known + 8);
                    var seeds = recorded.GetRange(known, upTo - known).SelectMany(s => s);
                    Ask(session, id, Claim, seeds, answer => { if (answer[0] == StationDesk.Ok) told[id] = upTo; }, now);
                    continue;
                }
                var wanted = TakenItems.Own.Wanted;
                if (session.Playing || wanted.Count == 0 || asked.TryGetValue(id, out long at) && at == version) continue;
                int current = version;
                Ask(session, id, Fetch, wanted.SelectMany(s => s), answer =>
                {
                    if (answer[0] != StationDesk.Ok) return;
                    asked[id] = current;
                    var back = new HashSet<int>(Numbers(answer));
                    if (back.Count == 0) return;
                    var saved = TakenItems.Own;
                    foreach (var seeds in saved.Wanted) seeds.RemoveAll(back.Contains);
                    saved.Wanted.RemoveAll(s => s.Count == 0);
                    saved.SetDirtyAndSave();
                    Debug.Log($"[Reclaim] Player={id} gave up {back.Count} parts.");
                }, now);
            }
        }

        private static void Ask(PoseSession session, ulong id, byte command, IEnumerable<int> seeds, Action<byte[]> done, long now)
        {
            var list = seeds.ToArray();
            var data = new byte[1 + list.Length * 4];
            data[0] = command;
            Buffer.BlockCopy(list, 0, data, 1, list.Length * 4);
            if (session.Call(id, data, answer =>
                {
                    busy.Remove(id);
                    if (answer != null && answer.Length != 0 && room == session) done(answer);
                }, now)) busy.Add(id);
        }

        private static int[] Numbers(byte[] data)
        {
            var found = new int[(data.Length - 1) / 4];
            Buffer.BlockCopy(data, 1, found, 0, found.Length * 4);
            return found;
        }

        // Null when the question is for the stash and vendo.
        internal static byte[] Answer(PoseSession session, ulong from, byte[] data)
        {
            if (data[0] != Claim && data[0] != Fetch || session != room) return null;
            string code = session.CodeOf(from);
            // Without a proven player there is nobody to remember. They ask again.
            if (code == null || (data.Length - 1) % 4 != 0 || data.Length > 1 + 64 * MaxSeeds * 4 || !OwnSaves.Active || SaveManager.CurrentProfileIndex < 0) return new[] { StationDesk.No };
            var seeds = new HashSet<int>(Numbers(data));
            seeds.Remove(0);
            var saved = TakenItems.Own;
            if (data[0] == Claim)
            {
                seeds.ExceptWith(own);
                foreach (var entry in saved.Entries) seeds.ExceptWith(entry.Seeds);
                if (seeds.Count == 0) return new[] { StationDesk.Ok };
                foreach (var claim in saved.Claims) claim.Seeds.RemoveAll(seeds.Contains);
                saved.Claims.RemoveAll(c => c.Seeds.Count == 0);
                saved.Claims.Add(new TakenItems.ClaimOf { Code = code, Seeds = seeds.ToList() });
                if (saved.Claims.Count > 300) saved.Claims.RemoveAt(0);
                saved.SetDirtyAndSave();
                return new[] { StationDesk.Ok };
            }
            if (session.Playing || !Singleton<InventoryManager>.I) return new[] { StationDesk.Busy };
            seeds.IntersectWith(saved.Claims.Where(c => c.Code == code).SelectMany(c => c.Seeds));
            if (seeds.Count == 0) return new[] { StationDesk.Ok };
            var gone = TakeAway(seeds, out string name);
            if (gone == null) return new[] { StationDesk.Busy };
            if (gone.Count != 0)
            {
                foreach (var claim in saved.Claims) claim.Seeds.RemoveAll(gone.Contains);
                saved.Claims.RemoveAll(c => c.Seeds.Count == 0);
                foreign.ExceptWith(gone);
                saved.SetDirty();
                HubLoans.Forget();
                Given++;
                Debug.Log($"[Reclaim] Player={from} took back {name} ({gone.Count} parts).");
                Said?.Invoke((session.NameOf(from) ?? "Another player") + " took back their " + name + ".");
            }
            var numbers = gone.ToArray();
            var answer = new byte[1 + numbers.Length * 4];
            answer[0] = StationDesk.Ok;
            Buffer.BlockCopy(numbers, 0, answer, 1, numbers.Length * 4);
            return answer;
        }

        // Null while the stash is moving things.
        private static HashSet<int> TakeAway(HashSet<int> seeds, out string name)
        {
            name = "item";
            if (!StationDesk.Still()) return null;
            var parts = new ItemParts(seeds);
            var live = Object.FindObjectsByType<SerializableObjectRoot>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var done = new HashSet<GameObject>();
            foreach (var root in live)
            {
                if (!root || !seeds.Contains(root.InstanceSeed) || done.Contains(root.gameObject) || !root.TryGetComponent<Interactable>(out var item)) continue;
                var whole = SharedItems.Primary(item) ?? item;
                var group = whole.virtualRigidbody ? whole.virtualRigidbody.parent : null;
                if (group && group.root && group.root.TryGetComponent<Interactable>(out var gun)) whole = gun;
                // What a stash's screen shows is in its page too.
                if (OnScreen(whole)) continue;
                var state = JObject.Parse(ItemParts.Json(ObjectSerialization.SaveObjectState(whole.gameObject)));
                int before = parts.Loose.Count;
                var all = Handovers.Everything(whole);
                if (!parts.Clean(state)) parts.Loose.Add(state);
                if (parts.Found.Count == 0) { parts.Loose.RemoveRange(before, parts.Loose.Count - before); continue; }
                name = TakenItems.NameOf(root);
                if (whole.Root.IsBeingHeld) whole.Root.ForceDrop();
                if (whole.TryGetComponent<Storable>(out var stored) && stored.IsInStorage) stored.inStorage.Remove(stored);
                foreach (var part in all)
                {
                    done.Add(part);
                    if (!part) continue;
                    part.SetActive(false);
                    Object.Destroy(part);
                }
            }
            var pages = Singleton<InventoryManager>.I.Pages;
            for (int i = 0; i < pages.Count; i++)
            {
                string text = ItemParts.Json(pages[i]);
                if (!ItemParts.Seeds(text).Any(seeds.Contains)) continue;
                foreach (var item in pages[i].items)
                    if (item.contents != null && item.contents.Objects.Any(o => seeds.Contains(o.InstanceSeed))) name = TakenItems.NameOf(item.contents);
                var page = JObject.Parse(text);
                parts.CleanInside(page);
                pages[i] = JsonConvert.DeserializeObject<GridStorage.SavedState>(page.ToString(), SaveManager.GetJsonSettings());
                StationDesk.Reload(i);
            }
            var queue = OwnSaves.Inventory.DumpQueue;
            for (int i = queue.Count - 1; i >= 0; i--)
            {
                string text = ItemParts.Json(queue[i]);
                if (!ItemParts.Seeds(text).Any(seeds.Contains)) continue;
                var item = JObject.Parse(text);
                if (parts.Clean(item)) queue.RemoveAt(i);
                else queue[i] = ItemParts.State(item);
            }
            // The other player's own parts stay with them.
            foreach (var loose in parts.Loose)
            {
                var item = ItemParts.State(loose);
                if (OwnSaves.Sound(item)) OwnSaves.Store(Guid.NewGuid(), item);
                else Debug.LogWarning("[Reclaim] A part could not be kept.");
            }
            Singleton<InventoryManager>.I.SetDirty();
            return parts.Found;
        }

        private static bool OnScreen(Interactable item)
        {
            for (var at = item; at && at.TryGetComponent<Storable>(out var stored) && stored.inStorage is Component place && place;)
            {
                if (place.GetComponentInParent<InVentO>()) return true;
                var outer = place.GetComponentInParent<Interactable>();
                if (!outer || outer == at) return false;
                at = outer;
            }
            return false;
        }
    }

    internal sealed partial class ItemParts
    {
        internal static string Json(object value) => JsonConvert.SerializeObject(value, SaveManager.GetJsonSettings());
        internal static CompoundObjectState State(JObject item) => JsonConvert.DeserializeObject<CompoundObjectState>(item.ToString(), SaveManager.GetJsonSettings());
    }
}
