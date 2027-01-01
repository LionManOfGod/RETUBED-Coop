using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.PCG;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed class FacilityLoot
    {
        private static readonly System.Reflection.FieldInfo layout = AccessTools.Field(typeof(LootPoint), "_currentLayout");
        private static readonly System.Type entry = AccessTools.Inner(typeof(LootPoint), "LayoutItem");
        private static readonly System.Reflection.PropertyInfo loot = AccessTools.Property(entry, "LootItem");
        private static readonly System.Reflection.FieldInfo transform = AccessTools.Field(entry, "Transform");

        // Loot that is planned and does not lie there yet. The game loads it in the background, and in a map as big as a
        // raid's that goes on after the map is done. What came after the count was everybody's own: two of each thing.
        // Some comes only when a player opens the box it is in: nobody waits for that.
        private static readonly AccessTools.FieldRef<LootPoint, bool> begun = AccessTools.FieldRefAccess<LootPoint, bool>("_hasSpawnedLoot");
        private static List<object> Missing(bool soon = false)
        {
            var missing = new List<object>();
            foreach (var point in Object.FindObjectsByType<LootPoint>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (!soon || point.autoSpawnLoot || begun(point)) foreach (var item in (IEnumerable)layout.GetValue(point))
                    if (loot.GetValue(item, null) != null && !(Transform)transform.GetValue(item)) missing.Add(item);
            return missing;
        }

        // True when everything lies there, or when nothing more has come for a while.
        internal sealed class Wait
        {
            private long since, next, start;
            private int left = -1;
            internal bool Done(long now)
            {
                if (now < next) return false;
                next = now + 100;
                int still = Missing(true).Count;
                if (start == 0) start = now;
                if (still != left) { left = still; since = now; }
                if (still > 0 && now - since < 4000 && now - start < 30000) return false;
                Debug.Log($"[Loot] Waited {now - start} ms for the loot, still missing={still}, in closed boxes {Missing().Count - still}.");
                return true;
            }
        }

        // Host: what lay where the players have been before. Key cards stay, or a door could stay shut for good.
        internal static void Empty(System.Func<Vector3, bool> visited)
        {
            int points = 0, items = 0, cards = 0;
            foreach (var point in Object.FindObjectsByType<LootPoint>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!visited(point.transform.position)) continue;
                var planned = (IList)layout.GetValue(point);
                bool any = false;
                for (int i = planned.Count - 1; i >= 0; i--)
                {
                    if (loot.GetValue(planned[i], null) is not LootItem what) continue;
                    if (what.ItemDef && what.ItemDef.name.StartsWith("SecCard", System.StringComparison.Ordinal)) { cards++; continue; }
                    var root = (Transform)transform.GetValue(planned[i]);
                    if (root) Object.DestroyImmediate(root.gameObject);
                    planned.RemoveAt(i);
                    items++;
                    any = true;
                }
                if (any) points++;
            }
            Debug.Log($"[Loot] Players were here before: {items} things at {points} places are gone, {cards} key cards stay.");
        }

        private readonly List<object> late = Missing();
        private long nextLate;
        internal int Late { get; private set; }

        // Whatever comes later still is shared as well: the host's counts and the guest's goes.
        internal void Sweep(SharedItems shared, bool guest, long now)
        {
            if (late.Count == 0 || now < nextLate) return;
            nextLate = now + 500;
            for (int i = late.Count - 1; i >= 0; i--)
            {
                var root = (Transform)transform.GetValue(late[i]);
                if (!root) continue;
                late.RemoveAt(i);
                if (Reason(root, out var item) != null || item.IsBeingHeld) continue;
                if (guest) { shared.BindLoot(item); if (CampaignTravel.InPlaceEnabled) drops.Add(item); }
                else shared.Register(item, true);
                Late++;
                Debug.Log($"[Loot] {root.name} came late.");
            }
        }

        private static string Reason(Transform root, out Interactable item) =>
            !root.TryGetComponent(out item) ? "fixed" : !item.throwable ? "not throwable" :
            !item.Rigidbody ? "no body" : item.IsCompoundBody ? "part of another" :
            !root.TryGetComponent<SerializableObjectRoot>(out _) ? "unsaved" :
            item.throwable.Storable && item.throwable.Storable.IsInStorage ? "packed" : null;

        private static IEnumerable<Transform> Generated()
        {
            var seen = new HashSet<Transform>();
            foreach (var point in Object.FindObjectsByType<LootPoint>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                foreach (var item in (IEnumerable)layout.GetValue(point))
                {
                    if (loot.GetValue(item, null) == null) continue;
                    var root = (Transform)transform.GetValue(item);
                    if (root && seen.Add(root)) yield return root;
                }
            }
            // Fuel cells, jerry cans and other breakables are furniture, not loot,
            // but they can be carried and they explode.
            foreach (var prop in Object.FindObjectsByType<SimpleDestructible>(FindObjectsSortMode.None))
                if (prop.GetComponent<Throwable>() && prop.GetComponent<SerializableObjectRoot>() && seen.Add(prop.transform))
                    yield return prop.transform;
        }

        private readonly List<Interactable> drops = new List<Interactable>();
        private readonly HashSet<uint> attempted = new HashSet<uint>();
        private long started, attempt, granted;
        private uint id, epoch;
        private TrackedPose initial;
        private bool lifted;
        private long stored, drawn;
        public bool Verified { get; private set; }

        public FacilityLoot(System.Action<int> add)
        {
            // Local asynchronous spawn completion can differ. Verify available content,
            // then take the host's actual drops from the authoritative item stream.
            var content = ContentLoadManager.GetAssetsOfType<ItemDef>()
                .Select(d => d.RefId.ToString()).ToList();
            int plain = 0;
            var skipped = new Dictionary<string,int>();
            var names = new List<string>();
            foreach (var root in Generated())
            {
                var why = Reason(root, out var item);
                if (why != null)
                {
                    skipped.TryGetValue(why,out int count);
                    skipped[why] = count+1;
                    if (why != "fixed" && names.Count < 12) names.Add(root.name + " " + why);
                    continue;
                }
                if (item.GetComponentInParent<LootPoint>()?.GetComponentInParent<ContainerHingedLid>() ||
                    !item.virtualRigidbody) plain++;
                drops.Add(item);
            }
            content.Sort(System.StringComparer.Ordinal);
            add(content.Count);
            foreach (var key in content)
            {
                add(key.Length);
                foreach (var c in key) add(c);
            }
            Debug.Log("[Loot] Eligible generated items=" + drops.Count + " simple=" + plain + " catalog=" + content.Count +
                " skipped=" + string.Join(",",skipped.Select(p => p.Key + ":" + p.Value)) + " " + string.Join("; ",names));
        }

        internal void RestoreHidden(CombatItems catalog, ItemState[] loose, System.Func<Vector3, bool> visited)
        {
            // A guest keeps inactive copies of the generated drops. Reuse each observed item at most once.
            var available = loose.GroupBy(s => s.Content).ToDictionary(g => g.Key, g => g.ToList());
            int restored = 0, unknown = 0;
            foreach (var item in drops)
            {
                if (!item || item.gameObject.activeSelf || !item.TryGetComponent<SerializableObjectRoot>(out var root)) continue;
                if (!catalog.TryGetId(root.ItemDef.GetAsset(), out uint id) || !available.TryGetValue(id, out var candidates) || candidates.Count == 0)
                {
                    // Raid clients have a partial view. Leave unexplored rooms with their original rolls.
                    // Empty() below removes visited drops and protects keycards.
                    if (visited != null && !visited(item.transform.position) || root.ItemDef.GetAsset().name.StartsWith("SecCard"))
                    {
                        item.gameObject.SetActive(true);
                        unknown++;
                    }
                    continue;
                }
                float Distance(ItemState state) => (item.transform.position - new Vector3(state.Pose.X, state.Pose.Y, state.Pose.Z)).sqrMagnitude;
                var best = candidates.OrderBy(Distance).First();
                candidates.Remove(best);
                var p = best.Pose;
                item.transform.SetPositionAndRotation(new Vector3(p.X,p.Y,p.Z), new Quaternion(p.Qx,p.Qy,p.Qz,p.Qw));
                item.gameObject.SetActive(true);
                restored++;
            }
            Debug.Log($"[InPlace] Restored {restored} generated items from {loose.Length} loose records, kept {unknown} unobserved rolls.");
            foreach (var extra in available.Values.SelectMany(list => list).Take(12))
                Debug.Log($"[InPlace] No generated match for {catalog[extra.Content].name}, parts={extra.PartCount}, stock={extra.Stock.Product}.");

        }

        public void Bind(SharedItems shared, bool guest)
        {
            if (drops.Count > (RaidMode.Active ? 1984 : 480)) throw new System.InvalidOperationException("Facility loot exceeds capacity.");
            // Somebody can pick a thing up, eat it or break it while the others still load.
            // What is gone is left out, and what is held is shared like the rest.
            int gone = drops.RemoveAll(d => !d), held = drops.Count(d => d.IsBeingHeld);
            foreach (var item in drops) shared.BindLoot(item);
            if (gone > 0 || held > 0 || !guest && shared.Count != drops.Count)
                Debug.LogWarning($"[Loot] Changed while the others loaded. gone={gone} held={held} shared={shared.Count} of {drops.Count}");
            Debug.Log("[Loot] " + (guest ? "Suppressed guest copies=" : "Registered host bodies=") + drops.Count);
        }

        private Pocket pocket;
        private Storable storedItem;
        private uint storedId;
        private long putAway;
        private bool checkedPocket;

        public bool CheckHostPocket(SharedItems shared, long now)
        {
            if (checkedPocket) return true;
            if (!pocket)
            {
                var pockets = Object.FindObjectsByType<Pocket>(FindObjectsSortMode.None)
                    .Where(p => p.IsPlayerStorage() && !p.Occupied && !p.virtualPocket).ToArray();
                for (int i = 0; i < drops.Count; i++)
                {
                    var storage = drops[i].throwable.Storable;
                    if (!storage || storage.IsInStorage) continue;
                    pocket = pockets.FirstOrDefault(p => p.CanStore(storage));
                    if (!pocket) continue;
                    storedId = (uint)i + 1;
                    storedItem = storage;
                    pocket.Store(storage, false);
                    if (!storage.IsInStorage) throw new System.InvalidOperationException("Pocket did not store loot.");
                    putAway = now;
                    return false;
                }
                Debug.Log("[Loot] No compatible empty native pocket in this loadout.");
                return checkedPocket = true;
            }
            if (storedItem.IsInStorage)
            {
                if (now - putAway < 400) return false;
                if (shared.States().Any(s => s.Id == storedId))
                    throw new System.InvalidOperationException("Pocket still publishes loose item.");
                pocket.Remove(storedItem);
                return false;
            }
            if (shared.States().Any(s => s.Id == storedId && s.Epoch > 1))
            {
                Debug.Log("[Loot] PASS native host pocket return id=" + storedId);
                return checkedPocket = true;
            }
            if (now - putAway > 3500) throw new System.TimeoutException("Pocket loot never resumed.");
            return false;
        }

        public PoseFrame Reach(SharedItems shared, PoseFrame frame, long now)
        {
            if (id == 0 || Verified) return frame;
            var p = initial;
            float lift = granted == 0 ? 0 : .38f * Mathf.Clamp01((now - granted) / 600f);
            bool belt = lifted && (drawn == 0 || now - drawn < 200);
            var head = belt ? new TrackedPose(p.X - .26f, p.Y + lift + .62f, p.Z, 0, 0, 0, 1) :
                new TrackedPose(p.X, p.Y + .65f, p.Z, 0, 0, 0, 1);
            var hand = new TrackedPose(p.X, p.Y + lift, p.Z, 0, 0, 0, 1);
            return shared.Request(new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, hand, hand),
                false, !lifted || now - granted < 950 ||
                (stored != 0 && now - stored >= 650 && (drawn == 0 || now - drawn < 550)));
        }

        public void Check(SharedItems shared, PoseSession session, bool guest, long now)
        {
            if (Verified) return;
            if (started == 0) started = now;
            if (now - started > 18000)
                throw new System.TimeoutException($"Loot trial stalled at id={id} count={shared.Count}/{drops.Count} lifted={lifted}");
            if (guest && id == 0)
            {
                if (now - started < 500) return;
                // Views arrive out of order. Prefer the earliest registered drops.
                // Local generation is only an upper bound for trial selection.
                foreach (var state in shared.States().OrderBy(s => s.Id))
                {
                    if (!FacilityLootCandidate.Eligible(state.Id,drops.Count,state.Owner) ||
                        attempted.Contains(state.Id)) continue;
                    var p = state.Pose;
                    var origin = new Vector3(p.X, p.Y, p.Z);
                    if (Physics.Raycast(origin, Vector3.up, .7f, Singleton<AIManager>.I.environmentLayerMask &
                        ~(1 << 11), QueryTriggerInteraction.Ignore)) continue;
                    id = state.Id;
                    attempted.Add(id);
                    attempt = now;
                    initial = p;
                    Debug.Log($"[Loot] Requesting id={id} views={shared.Count}");
                    break;
                }
                return;
            }
            foreach (var state in shared.States())
            {
                if (state.Id == 0 || (!guest && state.Id > drops.Count) || (id != 0 && state.Id != id)) continue;
                if (granted == 0)
                {
                    if (state.Owner == 0 || (guest ? state.Owner != session.LocalId : state.Owner == session.LocalId)) continue;
                    id = state.Id;
                    epoch = state.Epoch;
                    initial = state.Pose;
                    granted = now;
                }
                if (state.Owner != 0 && state.Pose.Y > initial.Y + .24f) lifted = true;
                if (state.Hand == Side.RightHip && stored == 0)
                {
                    stored = now;
                    Debug.Log("[Loot] Stored on right hip id=" + id);
                }
                if (stored != 0 && drawn == 0 && state.Hand == Side.Right)
                {
                    drawn = now;
                    Debug.Log("[Loot] Retrieved from right hip id=" + id);
                }
                if (!lifted || drawn == 0 || state.Owner != 0 || state.Epoch != epoch + 2) continue;
                if (guest && drops.Any(d => d && d.gameObject.activeInHierarchy))
                    throw new System.InvalidOperationException("Guest duplicate reactivated.");
                Verified = true;
                Debug.Log($"[Loot] PASS generated pickup storage retrieval and release id={id} content={state.Content} epoch={state.Epoch}");
                return;
            }
            if (guest && granted == 0 && now - attempt > 950)
            {
                shared.Request(default, false, false);
                id = 0;
            }
        }
    }
}
