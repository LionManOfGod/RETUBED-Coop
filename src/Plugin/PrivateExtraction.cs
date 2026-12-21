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
        private readonly CampaignStorage storage;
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
            HashSet<ItemDef> modules, bool guest, CampaignStorage storage)
        {
            this.storage = storage;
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

        // Recreate only roots whose entire saved state the protocol understands.
        private bool Supported(GameObject root, ItemDef def)
        {
            if (!root.TryGetComponent<SerializableObjectRoot>(out var serial) ||
                !root.TryGetComponent<Storable>(out _) || !root.TryGetComponent<Interactable>(out _) ||
                serial.ItemDef.GetAsset() != def) return false;
            if (modules.Contains(def)) return true;
            if (root.GetComponentsInChildren<SerializableObjectRoot>(true).Length != 1) return false;
            if (!root.TryGetComponent<Magazine>(out var mag)) return serial.Components.Length == 0;
            return serial.Components.Length == 1 && serial.Components[0].Target == mag &&
                !mag.GetComponent<Interactable>().IsCompoundBody;
        }

        private ExtractedItem Capture(GameObject root)
        {
            int seed = root.GetComponent<SerializableObjectRoot>().InstanceSeed;
            if (!root.TryGetComponent<Magazine>(out var mag)) return new ExtractedItem(seed);
            if (mag.RoundCount() > ExtractedItem.Limit) return null;
            var loaded = mag.GetLoadedRounds();
            var rounds = new (uint Content, bool Fired)[loaded.Length];
            for (int i = 0; i < rounds.Length; i++)
            {
                if (loaded[i]?.def == null || !items.TryGetId(loaded[i].def, out uint id)) return null;
                rounds[i] = (id, loaded[i].fired);
            }
            return new ExtractedItem(seed, rounds);
        }

        private bool Restore(GameObject root, ExtractedItem data)
        {
            root.GetComponent<SerializableObjectRoot>().InstanceSeed = data.Seed;
            if (!root.TryGetComponent<Magazine>(out var mag)) return data.Rounds == null;
            if (data.Rounds == null) return false;
            var loaded = new RoundData[data.Rounds.Length];
            int container = -1;
            float length = 0;
            for (int i = 0; i < loaded.Length; i++)
            {
                var round = data.Rounds[i];
                if (!items.TryGetValue(round.Content, out var def) ||
                    !def.TryGetProperty<ItemRoundDef>(out var ammo) ||
                    !mag.TryGetCompatibleRoundContainer(ammo.ParentType, out int index) ||
                    (container >= 0 && container != index)) return false;
                container = index;
                var spec = mag.RoundContainers[index];
                loaded[i] = new RoundData(def) { fired = round.Fired };
                length += loaded[i].GetLength();
                if (spec.UseLengthBasedCapacity ? length > spec.CapacityLength : loaded.Length > spec.Capacity)
                    return false;
            }
            mag.RoundHolder.SetRounds(loaded);
            var restored = Capture(root);
            return restored != null && data.Rounds.SequenceEqual(restored.Rounds);
        }

        private ExtractedItem Reserve(ulong player, uint id, uint epoch, uint content, long now)
        {
            var item = shared.FindBody(id);
            if (!item || !items.TryGetValue(content, out var def) || !Supported(item.gameObject, def) ||
                !stations.Any(s => s && s.isActiveAndEnabled &&
                    Vector3.Distance(s.transform.position, item.transform.position) < 2f)) return null;
            var snapshot = Capture(item.gameObject);
            if (snapshot == null || !shared.Reserve(item, player, epoch, content, now)) return null;
            return snapshot;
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
                storage.ExtractGuest(player, item);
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

        private bool Store(uint id, uint content, ExtractedItem snapshot)
        {
            if (!Open(destination) || !items.TryGetValue(content, out var def))
                return false;
            var root = Items.SpawnItem(def, destination.transform.position, destination.transform.rotation);
            if (!root) return false;
            var storable = root.GetComponent<Storable>();
            try
            {
                if (storable && Supported(root, def) && Restore(root, snapshot))
                {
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

        private uint trialMagazine;
        private RoundData[] Expected(Magazine mag)
        {
            var defs = ContentLoadManager.GetAssetsOfType<ItemDef>()
                .Where(d => d.TryGetProperty<ItemRoundDef>(out var ammo) &&
                    mag.TryGetCompatibleRoundContainer(ammo.ParentType, out _))
                .OrderBy(d => d.name, StringComparer.Ordinal).ToArray();
            if (defs.Length == 0) throw new InvalidOperationException("No fixture ammunition.");
            return new[] { new RoundData(defs[0]), new RoundData(defs.Last()) { fired = true },
                new RoundData(defs[0]) };
        }

        private void VerifyMagazine(GameObject root)
        {
            var mag = root.GetComponent<Magazine>();
            var expected = Expected(mag);
            var actual = mag.GetLoadedRounds();
            if (actual.Length != expected.Length || actual.Where((r, i) =>
                r.def != expected[i].def || r.fired != expected[i].fired).Any())
                throw new InvalidOperationException("Grid changed magazine contents.");
        }

        private void VerifySavedMagazine()
        {
            var saved = (List<CompoundObjectState>)AccessTools.Field(typeof(Facility), "extractedLoot")
                .GetValue(Singleton<Facility>.I);
            var root = saved.Last().Objects.Single();
            var state = root.Components.Single().State;
            var rounds = (Array)AccessTools.Field(state.GetType(), "LoadedRounds").GetValue(state);
            if (rounds.Length != 3) throw new InvalidOperationException("Extracted round count changed.");
            for (int i = 0; i < rounds.Length; i++)
            {
                var round = rounds.GetValue(i);
                var def = (ExternalReference)AccessTools.Field(round.GetType(), "ItemDef").GetValue(round);
                if (def.GetAsset() != expectedRounds[i].def ||
                    (bool)AccessTools.Field(round.GetType(), "Fired").GetValue(round) != expectedRounds[i].fired)
                    throw new InvalidOperationException("Saved magazine differs from original.");
            }
            Debug.Log($"[Tube] PASS saved magazine id={trialMagazine} rounds=3");
        }

        private RoundData[] expectedRounds;

        public bool Check(uint id, long now)
        {
            if (stations.Length == 0) return true;
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_MAG_GRID") == "1")
            {
                if (trialMagazine == 0)
                {
                    var choice = shared.States().FirstOrDefault(s => s.Id != 0 &&
                        items[s.Content].name == "HPoint380_Magazine_8rd");
                    if (choice.Id == 0) throw new InvalidOperationException("Missing magazine fixture.");
                    trialMagazine = choice.Id;
                    if (!guest)
                    {
                        var body = shared.FindBody(trialMagazine);
                        var mag = body.GetComponent<Magazine>();
                        Debug.Log($"[Tube] Magazine id={trialMagazine} supported={Supported(body.gameObject, items[choice.Content])}");
                        mag.RoundHolder.SetRounds(Expected(mag));
                        VerifyMagazine(body.gameObject);
                    }
                }
                id = trialMagazine;
            }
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
                if (trialMagazine != 0 && !guest) VerifyMagazine(shared.FindBody(id).gameObject);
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
                if (trialMagazine != 0)
                {
                    var root = c.GetStored().Single().gameObject;
                    VerifyMagazine(root);
                    expectedRounds = Expected(root.GetComponent<Magazine>());
                }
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
            if (trialMagazine != 0 && guest) VerifySavedMagazine();
            if (!sawDraw) throw new InvalidOperationException("Grid withdrawal not observed.");
            Debug.Log($"[Tube] PASS private extraction id={id} added={Extracted - baseline}");
            return true;
        }
    }
}
