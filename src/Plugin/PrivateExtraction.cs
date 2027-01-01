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
    internal sealed partial class PrivateExtraction : IDisposable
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
            public Interactable Primary;
            public List<GameObject> Spawned;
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
            if (guest)
            {
                session.StorePack = Store;
                session.ClearPrivatePack = ClearPrivate;
                session.ExtractionRejected = id =>
                {
                    if (tradedTrial && id == trialGun) throw new InvalidOperationException("Purchased pistol extraction rejected.");
                    Debug.LogWarning($"[Tube] Extraction {id} was not saved. Check the level for the returned item.");
                };
            }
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
            if (modules.Contains(def) || root.GetComponent<FirearmBase>()) return true;
            if (root.GetComponentsInChildren<SerializableObjectRoot>(true).Length != 1) return false;
            if (!root.TryGetComponent<Magazine>(out var mag)) return serial.Components.Length == 0;
            return serial.Components.Length == 1 && serial.Components[0].Target == mag &&
                !mag.GetComponent<Interactable>().IsCompoundBody;
        }

        private ExtractedItem Capture(GameObject root) => Capture(root,items);

        internal static ExtractedItem Capture(GameObject root, CombatItems items)
        {
            int seed = root.GetComponent<SerializableObjectRoot>().InstanceSeed;
            if (root.TryGetComponent<FirearmBase>(out var firearm)) return CaptureWeapon(firearm,seed,items);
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

        internal static bool Restore(GameObject root, ExtractedItem data, CombatItems items)
        {
            root.GetComponent<SerializableObjectRoot>().InstanceSeed = data.Seed;
            if (root.GetComponent<FirearmBase>()) return false;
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
            var restored = Capture(root,items);
            return restored != null && data.Rounds.SequenceEqual(restored.Rounds);
        }

        private ExtractedItem Reserve(ulong player, uint id, uint epoch, uint content, long now)
        {
            var item = shared.FindBody(id);
            if (!item || !items.TryGetValue(content, out var def) || !Supported(item.gameObject, def) ||
                !stations.Any(s => s && s.isActiveAndEnabled &&
                    Vector3.Distance(s.transform.position, item.transform.position) < 2f)) return null;
            var snapshot = Capture(item.gameObject);
            if (tradedTrial) Debug.Log($"[Tube] Reserving purchase id={id} holder={shared.CurrentHolder(item,now) == player} captured={snapshot != null}");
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
                storage.CancelTube(id);
                if (completed == id) completed = 0;
                shared.ReturnToWorld(item,0,Side.None,0);
                if (started != 0) returned = id;
            }
            Debug.Log($"[Tube] Shared pack {id} stored={stored}");
        }

        private bool Release(ulong player, uint id, Side hand, bool sentAway, long now)
        {
            var item = shared.FindBody(id);
            if (!item) throw new InvalidOperationException("Missing reserved item.");
            if (sentAway)
            {
                var original = trialGun == id ? Capture(item.gameObject) : null;
                if (tradedTrial && (id != trialGun || player != storage.TradeParkOwner || original?.Gun == null ||
                    !SameWeapon(original,storage.TradeParkSnapshot)))
                    throw new InvalidOperationException("Extraction no longer matches the purchased weapon.");
                Action staged = tradedTrial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PENDING_EXTRACTION") == "1"
                    ? () => InterruptPurchase(id,true) : null;
                Action installed = tradedTrial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_BEFORE_CREDIT") == "1"
                    ? () => InterruptPurchase(id) : null;
                if (!storage.TryExtractGuest(player,id,item,now,tradedTrial,staged,installed))
                {
                    if (tradedTrial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_BLOCKED_TUBE") == "1")
                    {
                        if (!storage.HeldTube(id)) throw new InvalidOperationException("No recoverable purchase.");
                        InterruptPurchase(id,blocked:true);
                    }
                    return false;
                }
                if (tradedTrial) InterruptPurchase(id);
                shared.ConsumeAssembly(item);
                if (automaticTrial) Debug.Log($"[Tube] PASS exit committed stored guest item={id}.");
                if (trialGun == id)
                {
                    var saved = storage.ReopenTrialWithdrawal(player,tradedTrial);
                    var roots = ObjectSerialization.RestoreObjects(saved,point,Quaternion.identity);
                    if (roots == null || roots.Length != 3) throw new InvalidOperationException("Missing saved weapon parts.");
                    try
                    {
                        var restored = Capture(roots[0]);
                        if (original?.Gun == null || restored?.Gun == null || !SameWeapon(original,restored))
                            throw new InvalidOperationException("Guest account changed the extracted weapon.");
                        Debug.Log($"[Tube] PASS reopened guest pistol id={id} parts=3");
                        if (tradedTrial)
                        {
                            if (!SameWeapon(restored,storage.TradeParkSnapshot) || shared.FindBody(id))
                                throw new InvalidOperationException("Purchased pistol was duplicated or changed.");
                            Debug.Log($"[Tube] PASS extracted purchase id={id} seed={restored.Seed} container=unchanged");
                        }
                    }
                    finally { shared.ConsumeAssembly(roots[0].GetComponent<Interactable>()); }
                }
                finalized = true;
            }
            else
            {
                shared.ReturnToWorld(item, player, hand, now);
                completed = 0;
                drew = true;
            }
            return true;
        }

        private static bool Open(PneumaticContainer c) => c && c.isActiveAndEnabled &&
            c.IsOpen && !c.IsAnimating && !c.locked;

        private bool Store(uint id, uint content, ExtractedItem snapshot)
        {
            if (!Open(destination) || !items.TryGetValue(content, out var def))
                return false;
            var root = Items.SpawnItem(def, destination.transform.position, destination.transform.rotation);
            if (!root) return false;
            var spawned = new List<GameObject> { root };
            var primary = root.GetComponent<Interactable>();
            var storable = root.GetComponent<Storable>();
            try
            {
                if (storable && Supported(root, def) && (snapshot.Gun != null ?
                    RestoreWeapon(root,snapshot,spawned,items) : Restore(root,snapshot,items)))
                {
                    root.GetComponent<SerializableObjectRoot>().InstanceSeed = snapshot.Seed;
                    storable = primary.Root.GetComponent<Storable>();
                    // A preview is never a native stack member. DumpStore
                    // otherwise merges compatible items before checking space
                    // and can strand a real item in a temporary wrapper.
                    foreach (var obj in spawned)
                        if (obj && obj.TryGetComponent<Throwable>(out var throwable))
                            throwable.multiGrabProfile = null;
                    foreach (var grid in destination.GetComponentsInChildren<GridStorage>())
                    {
                        if (trialGun != 0) Debug.Log($"[Tube] Pistol {storable.GetGridSize()} grid={grid.GridSize} fits={grid.FitsInEmptyGrid(storable)}");
                        if (grid.DumpStore(storable, false)) break;
                    }
                }
            }
            catch (Exception error) { Debug.LogWarning("[Tube] " + error.Message); }
            if (storable && storable.IsInStorage && destination.GetStored().Contains(storable))
            {
                completed = id;
                local.Add(new Entry { Id = id, Epoch = pendingEpoch, Content = content,
                    Container = destination, Item = storable, Primary = primary, Spawned = spawned });
                Debug.Log("[Tube] Stored guest pack " + id);
                return true;
            }
            withdrawn.Remove(id);
            if (started != 0) returned = id;
            foreach (var obj in spawned) if (obj)
            {
                obj.SetActive(false);
                Object.Destroy(obj);
            }
            return false;
        }

        private void ClearPrivate(uint id, uint epoch, uint content)
        {
            bool Matches(Entry e) => e.Id == id && e.Epoch == epoch && e.Content == content;
            for (int i = local.Count-1; i >= 0; i--)
            {
                var entry = local[i];
                if (!Matches(entry)) continue;
                RemovePreview(entry);
                local.RemoveAt(i);
                if (completed == id) completed = 0;
                withdrawn.Add(id);
                if (recallTrial && started != 0)
                {
                    if (entry.Container.GetStored().Count != 0 || Extracted != baseline)
                        throw new InvalidOperationException("Recalled preview remained in grid or credited stash.");
                    recalled = true;
                    withdrawn.Remove(id);
                    Debug.Log("[Tube] PASS recalled preview removed without extraction.");
                }
                Debug.Log($"[Tube] Cleared expired private preview {id} epoch={epoch}");
            }
            for (int remaining = leaving.Count; remaining > 0; remaining--)
            {
                var change = leaving.Dequeue();
                if (!Matches(change.Item)) leaving.Enqueue(change);
            }
        }

        private static Vector3 Position(TrackedPose p) => new Vector3(p.X, p.Y, p.Z);

        internal bool PreviewSeeds(Storable stored, HashSet<int> seeds)
        {
            foreach (var entry in local)
            {
                if (entry.Item != stored) continue;
                foreach (var part in entry.Spawned)
                    if (part && part.TryGetComponent<SerializableObjectRoot>(out var root))
                        seeds.Add(root.InstanceSeed);
                return true;
            }
            return false;
        }

        internal bool IsPreview(Interactable item)
        {
            foreach (var entry in local)
                if (item && entry.Spawned.Contains(item.gameObject)) return true;
            return false;
        }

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
                Side hand = extracted ? Side.None : RemovePreview(entry);
                if (!extracted)
                {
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
                if (state.Owner != session.LocalId || state.Hand > Side.Right) continue;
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
                            bool requested = session.RequestPack(state.Id, state.Epoch, state.Content, now);
                            if (tradedTrial) Debug.Log($"[Tube] Purchase request id={state.Id} accepted={requested}");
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
            session.ClearPrivatePack = null;
            session.ExtractionRejected = null;
            session.ReservePack = null;
            session.FinishPack = null;
            if (guest) PurgePreviews();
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
        private readonly bool recallTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RECALL") == "1";
        private bool recalled;
        private bool sent;
        // The way out of the tube. Stations face any direction, with a wall behind.
        private Vector3 point, outward = Vector3.forward;
        private float Drawn(TrackedPose p) => Vector3.Dot(Position(p)-point,outward);

        private static int Extracted => ((IList)AccessTools.Field(typeof(Facility), "extractedLoot")
            .GetValue(Singleton<Facility>.I)).Count;

        public PoseFrame Reach(PoseFrame frame)
        {
            if (started == 0 || completed != 0) return frame;
            if (returned != 0 && !checkedReturn) return shared.Request(frame, false, false);
            var reach = point + outward * (drew && !sawDraw && shared.States().Any(
                s => s.Owner == session.LocalId && withdrawn.Contains(s.Id)) ? .38f : 0);
            var p = new TrackedPose(reach.x, reach.y, reach.z, 0, 0, 0, 1);
            if (tradedTrial)
            {
                // Center the item, not the controller, over the grid once the
                // normal grip has supplied its actual offset from the hand.
                var held = shared.States().FirstOrDefault(s => s.Id == trialGun);
                if (held.Owner == session.LocalId && held.Hand == Side.Right && held.Sequence != tradeGripSequence)
                {
                    tradeGripSequence = held.Sequence;
                    var target = point - outward * .12f;
                    tradeGripCorrection = Vector3.ClampMagnitude(tradeGripCorrection +
                        .4f * (target - Position(held.Pose)),.32f);
                }
                var hand = point + tradeGripCorrection;
                p = new TrackedPose(hand.x,hand.y,hand.z,0,0,0,1);
            }
            var head = point + outward * .3f;
            var eye = new TrackedPose(head.x, head.y + .35f, head.z, 0, 0, 0, 1);
            return shared.Request(new PoseFrame(frame.Sequence, frame.TimeMilliseconds, eye, p, p), false, true);
        }

        private uint trialMagazine, trialGun, tradeGripSequence;
        private bool spawnedTrialGun;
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

        private bool parkTrial;

        internal bool ParkTrial(long now)
        {
            parkTrial = true;
            if (!Check(0,now)) return false;
            if (trialGun == 0 || !checkedReturn || completed != trialGun || Extracted != baseline)
                throw new InvalidOperationException("Missing reserved extractor pistol.");
            if (guest && (local.Count != 1 || local[0].Id != trialGun ||
                !local[0].Item.IsInStorage || !local[0].Container.GetStored().Contains(local[0].Item)))
                throw new InvalidOperationException("Private pistol was not in the guest grid.");
            Debug.Log($"[Tube] PASS parked private pistol id={trialGun}");
            return true;
        }

        internal void VerifyTrialReturn()
        {
            var body = shared.FindBody(trialGun);
            if (guest || trialGun == 0 || completed != 0 || finalized || Extracted != baseline ||
                !body || !body.Root.gameObject.activeSelf ||
                shared.States().Count(s => s.Id == trialGun && HandoffTrial.Equipped(s)) != 1)
                throw new InvalidOperationException("Original pistol missing or credited after restart.");
            Debug.Log($"[Tube] PASS restarted guest returned original loaded pistol id={trialGun}");
        }

        private bool automaticTrial;
        private PneumaticStation trialStation;
        private long stationDeadline;
        private bool tradedTrial;
        internal bool AwaitingPurchase(uint id) =>
            guest && tradedTrial && sent && id != 0 && id == trialGun && id == completed &&
            local.Count == 0 && leaving.Count == 0 && Extracted == baseline + 1 &&
            session.AwaitingExtraction(id);
        private long tradeDoneAt, tradeSample;
        private Vector3 tradeGripCorrection;

        // Start only after the recovered buyer has drawn and released this exact
        // facility lease. The ordinary test moves a loose body into reach of the grid.
        internal bool CheckTraded(uint id, long now)
        {
            if (!tradedTrial)
            {
                if (id == 0 || trialGun != 0 || started != 0 || !session.Playing || session.Sandbox ||
                    Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE_EXTRACT") != "1" ||
                    Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN") != (guest ? "read" : "write") ||
                    !FieldVendos.TrialProfile(guest ? "Guest" : "Host"))
                    throw new InvalidOperationException("Invalid trade extraction fixture.");
                var gun = shared.States().Single(s => s.Id == id);
                if (gun.Owner != 0 || gun.Shots != 0 || !HandoffTrial.Equipped(gun) ||
                    items[gun.Content] != items.TrialItem("extref://footlong.base/M1911A1"))
                    throw new InvalidOperationException("Expected the released buyer pistol.");
                if (!guest)
                {
                    var original = shared.TradeParkAssembly(storage.TradeParkSeed,out var state);
                    if (original?.Gun == null || state.Id != id || storage.TradeParkSnapshot == null ||
                        !SameWeapon(original,storage.TradeParkSnapshot))
                        throw new InvalidOperationException("Incorrect traded pistol at extractor.");
                }
                trialGun = id;
                tradedTrial = true;
            }
            if (started != 0 && tradeDoneAt == 0 && now >= tradeSample)
            {
                tradeSample = now + 1500;
                var view = shared.States().FirstOrDefault(s => s.Id == id);
                float distance = view.Id == 0 ? -1 : Vector3.Distance(Position(view.Pose),point-outward*.15f);
                Debug.Log($"[Tube] Purchase id={view.Id} hand={view.Hand} epoch={view.Epoch} distance={distance:F3} candidate={candidate} withdrawn={withdrawn.Contains(id)} transfer={session.Transferring}");
            }
            if (id != trialGun || returned != 0)
                throw new InvalidOperationException("Unexpected change to the purchased extraction.");
            if (tradeDoneAt == 0)
            {
                if (!Check(id,now)) return false;
                if (guest ? !sent || local.Count != 0 || leaving.Count != 0 : !finalized || shared.FindBody(id))
                    throw new InvalidOperationException("Purchased extraction still pending.");
                // Continue answering retransmissions if the first Done packet was lost.
                tradeDoneAt = now + (guest ? 0 : 1500);
            }
            return now >= tradeDoneAt;
        }

        public bool Check(uint id, long now)
        {
            if (!trialStation && started == 0)
            {
                trialStation = stations.FirstOrDefault(s => s && Open(s.Container) &&
                    s.Container.GetComponentInChildren<GridStorage>());
                if (!trialStation)
                {
                    if (stationDeadline == 0) stationDeadline = now + 12000;
                    if (now < stationDeadline) return false;
                    throw new TimeoutException($"No usable private extraction grid among {stations.Length} stations.");
                }
                Debug.Log($"[Tube] Selected extraction grid {Array.IndexOf(stations,trialStation)} of {stations.Length}.");
            }
            if (tradedTrial) id = trialGun;
            else if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUN_GRID") == "1")
            {
                if (!guest && !spawnedTrialGun)
                {
                    var fixture = HandoffTrial.TravelPistol(items, trialStation.transform.position + Vector3.up);
                    if (!shared.Deploy(fixture.GetComponent<Interactable>())) throw new InvalidOperationException("Cannot deploy trial pistol.");
                    spawnedTrialGun = true;
                }
                if (trialGun == 0)
                {
                    var choice = shared.States().FirstOrDefault(s => HandoffTrial.Equipped(s) && items[s.Content].name == "M1911A1");
                    if (choice.Id == 0) return false;
                    trialGun = choice.Id;
                }
                id = trialGun;
            }
            else if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_MAG_GRID") == "1")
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
            var station = trialStation;
            var c = station.Container;
            if (started == 0)
            {
                if (!Open(c) || !c.GetComponentInChildren<GridStorage>()) return false;
                started = now;
                baseline = Extracted;
                if (guest && !tradedTrial) Fill(c, trialGun == 0 ? items[shared.States().Single(s => s.Id == id).Content] :
                    items.TrialItem("extref://footlong.base/MetalContainer_Small"));
                outward = Vector3.ProjectOnPlane(station.transform.forward,Vector3.up).normalized;
                point = c.GetComponentInChildren<GridStorage>().transform.position + outward * .15f;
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
                (s.Owner == session.LocalId) == guest && Drawn(s.Pose) > .25f))
            {
                if (trialGun != 0 && !shared.States().Any(s => s.Id == id && HandoffTrial.Equipped(s)))
                    throw new InvalidOperationException("Pistol changed on grid withdrawal.");
                if (trialMagazine != 0 && !guest) VerifyMagazine(shared.FindBody(id).gameObject);
                sawDraw = true;
                Debug.Log("[Tube] PASS shared grid withdrawal id=" + id);
            }
            if (completed != id)
            {
                if (!guest && shared.States().Any(s => s.Id == id && s.Owner == 0))
                {
                    var item = shared.FindBody(id);
                    if (tradedTrial)
                    {
                        // The background host may have no physics ticks to update the transform.
                        item.Root.transform.position += point - item.transform.position;
                        item.Rigidbody.position = item.Root.transform.position;
                        item.Rigidbody.angularVelocity = Vector3.zero;
                        item.Rigidbody.WakeUp();
                    }
                    else item.Rigidbody.position += point - item.transform.position;
                    item.Rigidbody.linearVelocity = Vector3.zero;
                }
                return false;
            }
            if (!tradedTrial && !checkedReturn) throw new InvalidOperationException("Full grid return was skipped.");
            if (parkTrial) return !session.Transferring && !shared.States().Any(s => s.Id == id);
            if (recallTrial && !recalled)
            {
                if (!guest)
                {
                    session.RecallPlayer(session.Tracks.Keys.Single());
                    if (completed != 0 || !shared.FindBody(id).Root.gameObject.activeSelf)
                        throw new InvalidOperationException("Original was not returned to world.");
                    recalled = true;
                    Debug.Log("[Tube] PASS recalled original restored.");
                }
                return false;
            }
            if (session.Transferring || shared.States().Any(s => s.Id == id)) return false;
            if (sawDraw && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_AUTO_GRID") == "1")
            {
                if (!c || c.GetStored().Count != (guest ? 1 : 0) || Extracted != baseline || finalized)
                    throw new InvalidOperationException("Unexpected contents before automatic extraction.");
                automaticTrial = true;
                Debug.Log($"[Tube] PASS left private item={id} stored for exit.");
                return true;
            }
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
                if (trialGun != 0)
                {
                    var copy = local.Single(e => e.Id == id).Primary;
                    var check = Capture(copy.gameObject);
                    if (check?.Gun == null || check.Gun.Chamber == 0 || check.Gun.Mounts.Length != 1 || check.Rounds?.Length != 3)
                        throw new InvalidOperationException("Incomplete private weapon.");
                    CheckGuardTrial(id,check);
                }
                if (!tradedTrial && !drew)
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
            if (trialGun != 0 && guest)
            {
                var saved = (List<CompoundObjectState>)AccessTools.Field(typeof(Facility), "extractedLoot")
                    .GetValue(Singleton<Facility>.I);
                if (saved.Last().Objects.Count != 3) throw new InvalidOperationException("Incomplete private gun extraction.");
                Debug.Log($"[Tube] PASS saved pistol id={id} parts=3");
            }
            if (!tradedTrial && !sawDraw) throw new InvalidOperationException("Grid withdrawal not observed.");
            Debug.Log($"[Tube] PASS private extraction id={id} added={Extracted - baseline}");
            return true;
        }
    }
}
