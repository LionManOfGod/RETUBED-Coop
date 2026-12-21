using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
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
            }
        }

        private bool Reserve(ulong player, uint id, uint epoch, uint content, long now)
        {
            var item = shared.FindBody(id);
            if (!item || !items.TryGetValue(content, out var def) || !modules.Contains(def) ||
                !stations.Any(s => s && s.isActiveAndEnabled &&
                    Vector3.Distance(s.transform.position, item.transform.position) < 2f)) return false;
            return shared.Reserve(item, player, epoch, content, now);
        }

        private void Finish(uint id, bool stored)
        {
            var item = shared.FindBody(id);
            if (!item) return;
            if (stored)
            {
                shared.Consume(item);
                completed = id;
            }
            else
            {
                item.gameObject.SetActive(true);
                if (started != 0) returned = id;
            }
            Debug.Log($"[Tube] Shared pack {id} stored={stored}");
        }

        private static bool Open(PneumaticContainer c) => c && c.isActiveAndEnabled &&
            c.IsOpen && !c.IsAnimating && !c.locked;

        private bool Store(uint id, uint content)
        {
            if (!Open(destination) || !items.TryGetValue(content, out var def) || !modules.Contains(def))
                return false;
            var root = Items.SpawnItem(def, destination.transform.position, destination.transform.rotation);
            if (!root) return false;
            var storable = root.GetComponent<Storable>();
            try
            {
                if (storable)
                {
                    foreach (var grid in destination.GetComponentsInChildren<GridStorage>())
                        if (grid.DumpStore(storable, false)) break;
                }
            }
            catch (Exception error) { Debug.LogWarning("[Tube] " + error.Message); }
            if (storable && storable.IsInStorage && destination.GetStored().Contains(storable))
            {
                completed = id;
                Debug.Log("[Tube] Stored guest pack " + id);
                return true;
            }
            if (started != 0) returned = id;
            root.SetActive(false);
            Object.Destroy(root);
            return false;
        }

        private static Vector3 Position(TrackedPose p) => new Vector3(p.X, p.Y, p.Z);

        public void Update(long now)
        {
            if (!guest || session.Transferring) return;
            foreach (var state in shared.States())
            {
                if (state.Owner != session.LocalId || state.Hand > Side.Right ||
                    !modules.Contains(items[state.Content])) continue;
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
                            session.RequestPack(state.Id, state.Epoch, state.Content, now);
                            candidate = 0;
                        }
                        return;
                    }
                }
            }
            candidate = 0;
        }

        public void Dispose()
        {
            session.StorePack = null;
            session.ReservePack = null;
            session.FinishPack = null;
        }

        private long started, settled;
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
            var p = new TrackedPose(point.x, point.y, point.z, 0, 0, 0, 1);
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
                if (settled == 0) settled = now;
                if (now - settled < 4000) return false;
            }
            else if (!sent)
            {
                if (c.GetStored().Count != 1) throw new InvalidOperationException("Unexpected tube contents.");
                station.LeaveLeverPulled();
                sent = true;
                return false;
            }
            else if (c || Extracted != baseline + 1) return false;
            Debug.Log($"[Tube] PASS private extraction id={id} added={Extracted - baseline}");
            return true;
        }
    }
}
