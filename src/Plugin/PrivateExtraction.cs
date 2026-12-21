using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed class PrivateExtraction : IDisposable
    {
        private readonly PoseSession session;
        private readonly SharedItems shared;
        private readonly CombatItems items;
        private readonly HashSet<ItemDef> modules;
        private readonly PneumaticStation[] stations;
        private readonly bool guest;
        private PneumaticContainer destination;
        private uint candidate, completed;
        private long since;
        private uint pendingEpoch;
        private sealed class Entry
        {
            public uint Id, Epoch, Content;
            public PneumaticContainer Container;
            public Storable Item;
        }
        private readonly List<Entry> local = new List<Entry>();
        private readonly Queue<(Entry Item, Side Hand, bool Sent)> leaving = new Queue<(Entry, Side, bool)>();
        private readonly HashSet<uint> withdrawn = new HashSet<uint>();
        private bool finalized, drew, sawDraw;

        public PrivateExtraction(PoseSession session, SharedItems shared, CombatItems items,
            HashSet<ItemDef> modules, bool guest)
        {
            this.session = session;
            this.shared = shared;
            this.items = items;
            this.modules = modules;
            this.guest = guest;
            var flag = AccessTools.Field(typeof(PneumaticStation), "canExtractLoot");
            stations = Object.FindObjectsByType<PneumaticStation>(FindObjectsSortMode.None)
                .Where(s => (bool)flag.GetValue(s)).OrderBy(s => s.transform.position.x)
                .ThenBy(s => s.transform.position.z).ToArray();
            if (guest) session.StorePack = Store;
            else
            {
                session.ReservePack = Reserve;
                session.FinishPack = Finish;
                session.ReleaseItem = Release;
            }
        }

        // Only recreate single roots whose complete native state is the catalog
        // entry and instance seed. Modified and compound gear stays in circulation.
        private bool Supported(GameObject root, ItemDef def)
        {
            if (!root.TryGetComponent<SerializableObjectRoot>(out var serial) ||
                !root.TryGetComponent<Storable>(out _) || !root.TryGetComponent<Interactable>(out _) ||
                serial.ItemDef.GetAsset() != def) return false;
            return modules.Contains(def) || (serial.Components.Length == 0 &&
                root.GetComponentsInChildren<SerializableObjectRoot>(true).Length == 1);
        }

        private int? Reserve(ulong player, uint id, uint epoch, uint content, long now)
        {
            var item = shared.FindBody(id);
            if (!item || !items.TryGetValue(content, out var def) || !Supported(item.gameObject, def) ||
                !stations.Any(s => s && s.isActiveAndEnabled &&
                    Vector3.Distance(s.transform.position, item.transform.position) < 2f)) return null;
            int seed = item.GetComponent<SerializableObjectRoot>().InstanceSeed;
            if (!shared.Reserve(item, player, epoch, content, now)) return null;
            return seed;
        }

        private void Finish(uint id, bool stored)
        {
            var item = shared.FindBody(id);
            if (!item) return;
            if (stored)
            {
                completed = id;
            }
            else
            {
                item.gameObject.SetActive(true);
                if (started != 0) returned = id;
            }
            Debug.Log($"[Tube] Shared pack {id} stored={stored}");
        }

        private void Release(ulong player, uint id, Side hand, bool sentAway, long now)
        {
            var item = shared.FindBody(id);
            if (!item) throw new InvalidOperationException("Missing reserved item.");
            if (sentAway)
            {
                shared.Consume(item);
                finalized = true;
            }
            else
            {
                shared.ReturnToWorld(item, player, hand, now);
                completed = 0;
                drew = true;
            }
        }

        private static bool Open(PneumaticContainer c) => c && c.isActiveAndEnabled &&
            c.IsOpen && !c.IsAnimating && !c.locked;

        private bool Store(uint id, uint content, int seed)
        {
            if (!Open(destination) || !items.TryGetValue(content, out var def))
                return false;
            var root = Items.SpawnItem(def, destination.transform.position, destination.transform.rotation);
            if (!root) return false;
            var storable = root.GetComponent<Storable>();
            try
            {
                if (storable && Supported(root, def))
                {
                    root.GetComponent<SerializableObjectRoot>().InstanceSeed = seed;
                    foreach (var grid in destination.GetComponentsInChildren<GridStorage>())
                        if (grid.DumpStore(storable, false)) break;
                }
            }
            catch (Exception error) { Debug.LogWarning("[Tube] " + error.Message); }
            if (storable && storable.IsInStorage && destination.GetStored().Contains(storable))
            {
                completed = id;
                local.Add(new Entry { Id = id, Epoch = pendingEpoch, Content = content,
                    Container = destination, Item = storable });
                Debug.Log("[Tube] Stored guest pack " + id);
                return true;
            }
            withdrawn.Remove(id);
            if (started != 0) returned = id;
            root.SetActive(false);
            Object.Destroy(root);
            return false;
        }

        private static Vector3 Position(TrackedPose p) => new Vector3(p.X, p.Y, p.Z);

        public void Update(long now)
        {
            if (!guest) return;
            // Native containers disappear on send. A living object removed from a
            // grid instead returns to the public stream under its original ID.
            for (int i = local.Count - 1; i >= 0; i--)
            {
                var entry = local[i];
                bool extracted = !entry.Container || !entry.Item;
                if (!extracted && entry.Item.IsInStorage && entry.Container.GetStored().Contains(entry.Item)) continue;
                Side hand = Side.None;
                if (!extracted)
                {
                    hand = shared.TakeLocalCopy(entry.Item.GetComponent<Interactable>());
                    withdrawn.Add(entry.Id);
                    completed = 0;
                    drew = true;
                }
                local.RemoveAt(i);
                leaving.Enqueue((entry, hand, extracted));
            }
            if (session.Transferring) return;
            if (leaving.Count > 0)
            {
                var change = leaving.Peek();
                var entry = change.Item;
                if (session.LeaveGrid(entry.Id, entry.Epoch, entry.Content, now, change.Hand, change.Sent))
                    leaving.Dequeue();
                return;
            }
            foreach (var state in shared.States())
            {
                if (withdrawn.Contains(state.Id))
                {
                    // Require the retrieved item to clear the slot before accepting it again.
                    if (destination && Vector3.Distance(destination.transform.position, Position(state.Pose)) < .45f)
                        continue;
                    withdrawn.Remove(state.Id);
                }
                if (state.Owner != session.LocalId || state.Hand > Side.Right ||
                    state.Chamber != ChamberState.None) continue;
                foreach (var station in stations)
                {
                    if (!station || !Open(station.Container)) continue;
                    var c = station.Container;
                    foreach (var grid in c.GetComponentsInChildren<GridStorage>())
                    {
                        if (Vector3.Distance(grid.transform.position, Position(state.Pose)) > .23f) continue;
                        if (candidate != state.Id || destination != c)
                        {
                            destination = c;
                            candidate = state.Id;
                            since = now;
                        }
                        if (now - since >= 550)
                        {
                            pendingEpoch = state.Epoch;
                            session.RequestPack(state.Id, state.Epoch, state.Content, now);
                            candidate = 0;
                            // Avoid repeated requests for unsupported gear while held over a grid.
                            withdrawn.Add(state.Id);
                        }
                        return;
                    }
                }
            }
            candidate = 0;
        }

        public void Dispose()
        {
            session.ReleaseItem = null;
            session.StorePack = null;
            session.ReservePack = null;
            session.FinishPack = null;
        }

        private long started;
        private uint returned;
        private bool checkedReturn;
        private int baseline;
        private readonly List<(GridStorage Grid, Storable Item)> fillers = new List<(GridStorage, Storable)>();

        private void Fill(PneumaticContainer c, ItemDef def)
        {
            foreach (var grid in c.GetComponentsInChildren<GridStorage>())
            {
                while (true)
                {
                    if (fillers.Count >= 100) throw new InvalidOperationException("Unbounded grid fixture.");
                    var root = Items.SpawnItem(def, c.transform.position, c.transform.rotation);
                    var item = root.GetComponent<Storable>();
                    if (!grid.DumpStore(item, false))
                    {
                        root.SetActive(false);
                        Object.Destroy(root);
                        break;
                    }
                    fillers.Add((grid, item));
                }
            }
            if (fillers.Count == 0) throw new InvalidOperationException("No space for test pack.");
            Debug.Log("[Tube] Filled private grid with " + fillers.Count + " packs.");
        }
        private bool sent;
        private Vector3 point;

        private static int Extracted => ((IList)AccessTools.Field(typeof(Facility), "extractedLoot")
            .GetValue(Singleton<Facility>.I)).Count;

        public PoseFrame Reach(PoseFrame frame)
        {
            if (started == 0 || completed != 0) return frame;
            if (returned != 0 && !checkedReturn) return shared.Request(frame, false, false);
            var p = new TrackedPose(point.x, point.y, point.z + (drew && !sawDraw && shared.States().Any(
                s => s.Owner == session.LocalId && withdrawn.Contains(s.Id)) ? .38f : 0), 0, 0, 0, 1);
            var eye = new TrackedPose(point.x, point.y + .35f, point.z + .3f, 0, 0, 0, 1);
            return shared.Request(new PoseFrame(frame.Sequence, frame.TimeMilliseconds, eye, p, p), false, true);
        }

        public bool Check(uint id, long now)
        {
            if (stations.Length == 0) return true;
            var station = stations[0];
            var c = station.Container;
            if (started == 0)
            {
                if (!Open(c) || !c.GetComponentInChildren<GridStorage>()) return true;
                started = now;
                baseline = Extracted;
                if (guest) Fill(c, items[shared.States().Single(s => s.Id == id).Content]);
                point = c.GetComponentInChildren<GridStorage>().transform.position + Vector3.forward * .15f;
                Debug.Log($"[Tube] Testing pack {id} at {point}");
            }
            if (now - started > 18000) throw new TimeoutException($"Tube failed candidate={candidate} completed={completed} sent={sent} extracted={Extracted}");
            if (returned == id && !checkedReturn && !session.Transferring &&
                shared.States().Any(s => s.Id == id && s.Owner == 0))
            {
                foreach (var filler in fillers)
                {
                    filler.Grid.Remove(filler.Item);
                    filler.Item.gameObject.SetActive(false);
                    Object.Destroy(filler.Item.gameObject);
                }
                fillers.Clear();
                checkedReturn = true;
                Debug.Log("[Tube] PASS full grid returned pack id=" + id);
            }
            if (drew && !sawDraw && shared.States().Any(s => s.Id == id && s.Owner != 0 &&
                (s.Owner == session.LocalId) == guest && Position(s.Pose).z > point.z + .25f))
            {
                sawDraw = true;
                Debug.Log("[Tube] PASS shared grid withdrawal id=" + id);
            }
            if (completed != id)
            {
                if (!guest && shared.States().Any(s => s.Id == id && s.Owner == 0))
                {
                    var item = shared.FindBody(id);
                    item.Rigidbody.position = point;
                    item.Rigidbody.linearVelocity = Vector3.zero;
                }
                return false;
            }
            if (!checkedReturn) throw new InvalidOperationException("Full grid return was skipped.");
            if (session.Transferring || shared.States().Any(s => s.Id == id)) return false;
            if (!guest)
            {
                if (!c || c.GetStored().Count != 0 || Extracted != baseline)
                    throw new InvalidOperationException("Host extractor changed.");
                if (!finalized) return false;

            }
            else if (!sent)
            {
                if (c.GetStored().Count != 1) throw new InvalidOperationException("Unexpected tube contents.");
                if (!drew)
                {
                    var stored = c.GetStored().Single();
                    ((GridStorage)stored.inStorage).Remove(stored);
                    return false;
                }
                station.LeaveLeverPulled();
                sent = true;
                return false;
            }
            else if (c || Extracted != baseline + 1) return false;
            if (!sawDraw) throw new InvalidOperationException("Grid withdrawal not observed.");
            Debug.Log($"[Tube] PASS private extraction id={id} added={Extracted - baseline}");
            return true;
        }
    }
}
