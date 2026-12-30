using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Serialization;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The game returns whatever a player leaves on the Hub floor to that player's
    // inventory. A guest's item keeps that protection here: the real one stays in
    // the guest's own Hub, hidden, while everybody uses the host's copy of it.
    // Once somebody stores the copy or takes it along, the hidden one is removed.
    internal sealed class HubLoans : IDisposable
    {
        private const int PoseSize = 28, HeaderSize = Handovers.HeaderSize;
        internal Handovers Real;
        private readonly PoseSession session;
        private readonly SharedItems shared;
        private readonly Player player;
        private readonly bool guest;

        private sealed class Lent
        {
            internal Guid Id;
            internal GameObject[] Members;
            internal CompoundObjectState Record;
            internal readonly HiddenItem Hidden = new HiddenItem();
        }
        private sealed class Copy
        {
            internal Interactable Item;
            internal GameObject[] Members;
            internal ulong Owner;
            internal string State;
        }
        private readonly Dictionary<Interactable, long> loose = new Dictionary<Interactable, long>();
        // Host: an item that a guest was asked to let go of has arrived.
        internal Action<Interactable, ulong> Arrived;
        private readonly HashSet<Interactable> rushed = new HashSet<Interactable>();
        internal void Rush(Interactable item)
        {
            Touch(item);
            rushed.Add(item);
        }
        private readonly HashSet<Interactable> declined = new HashSet<Interactable>();
        private readonly Dictionary<Interactable, Lent> lent = new Dictionary<Interactable, Lent>();
        private readonly Dictionary<Guid, Copy> copies = new Dictionary<Guid, Copy>();
        // Loose parts of an item somebody kept in part, and the guest they belong to.
        private readonly Dictionary<Interactable, ulong> owed = new Dictionary<Interactable, ulong>();
        private readonly Func<ulong, Interactable, SharedItems, bool> save;
        private VendoObjectSensor[] sensors;
        private int built;
        private long travelSince;

        internal int Hidden => lent.Values.Count(l => l.Hidden.On);
        internal int Copies => copies.Count;
        internal int Placed { get; private set; }
        internal Interactable LastCopy { get; private set; }
        internal Interactable[] TrialCopies => copies.Values.Select(c => c.Item).ToArray();
        internal void TrialOffer(Interactable item) => Touch(item);
        internal uint SharedId(Interactable item) =>
            item && lent.TryGetValue(item, out var loan) && session.Lent(loan.Id, out uint id) == LoanState.Placed ? id : 0;
        // A host that says somebody kept everything, though nobody did.
        internal static bool TrialLies;
        internal bool Away(Interactable item) => item && lent.ContainsKey(item);
        internal bool TrialAway(Interactable item) => item && lent.ContainsKey(item);
        internal void TrialSteal()
        {
            foreach (var id in copies.Keys.ToArray()) { Remove(copies[id].Members); copies.Remove(id); session.AnswerLoan(id, LoanState.Settled); }
        }
        internal void AskBack(Interactable item) { if (lent.TryGetValue(item, out var loan)) session.AskBack(loan.Id); }

        internal HubLoans(PoseSession session, SharedItems shared, Player player, bool guest,
            Func<ulong, Interactable, SharedItems, bool> save)
        {
            this.session = session;
            this.shared = shared;
            this.player = player;
            this.guest = guest;
            this.save = save;
        }

        internal void Update(long now)
        {
            if (guest)
            {
                Watch(player.LeftInteractionHand, now);
                Watch(player.RightInteractionHand, now);
                foreach (var item in loose.Keys.ToArray()) Consider(item, now);
                Follow();
                return;
            }
            while (session.NextLoan(out var id, out ulong owner, out var data)) Place(id, owner, data);
            foreach (var id in copies.Keys.ToArray())
            {
                if (!copies.TryGetValue(id, out var copy)) continue;
                if (Kept(copy)) Settle(id, copy);
                // The owner is gone or never used it. Their own item is still there.
                else if (session.WantsBack(id))
                {
                    var ids = Together(copy.Item);
                    foreach (var other in ids) Real?.Recall(copies[other].Item);
                    Return(ids);
                }
            }
            foreach (var part in owed.Keys.ToArray())
                if (!part || Stored(part.gameObject) || !OnLoan(Whole(part))) Forget(part);
        }

        // Only things this player has held are offered. Hub furniture never is.
        private void Watch(InteractionHand hand, long now)
        {
            var held = hand ? hand.HoldingInteractable : null;
            if (!held) return;
            if (held.TryGetComponent<MultiGrabInstance>(out var stack))
            {
                foreach (var child in stack.children) if (child) Touch(child.interactable);
                return;
            }
            Touch(held);
        }

        private void Touch(Interactable item)
        {
            item = SharedItems.Primary(item);
            if (!item || Real?.Borrowed(item) == true || Handovers.Echo(item)) return;
            loose[item] = 0;
            declined.Remove(item);
        }

        private void Consider(Interactable item, long now)
        {
            if (!item) { loose.Remove(item); return; }
            if (lent.TryGetValue(item, out var open))
            {
                // Picked up again before the host had it.
                if (item.Root.IsBeingHeld && !open.Hidden.On) session.AskBack(open.Id);
                return;
            }
            if (item.Root.IsBeingHeld || !Offerable(item)) { loose[item] = 0; rushed.Remove(item); return; }
            // The host's game holds it while it is shared, so the host needs this player's yes. Else it only goes when they handed it over.
            if (!Sharing.May(Sharing.Items, session.HostId) && !rushed.Contains(item)) { loose[item] = 0; return; }
            if (loose[item] == 0) { loose[item] = now; return; }
            long rest = now - loose[item];
            if (!rushed.Contains(item) && (rest < 400 || rest < 2500 && item.Rigidbody && item.Rigidbody.linearVelocity.sqrMagnitude > .1f) ||
                session.CampaignSeed.HasValue || Sensed(item)) return;
            var saved = ObjectSerialization.SaveObjectState(item.gameObject);
            if (saved == null || saved.GridSize == Vector2Int.zero) { declined.Add(item); return; }
            var record = OwnSaves.Pack(JsonConvert.SerializeObject(saved, SaveManager.GetJsonSettings()));
            var data = new byte[HeaderSize + record.Length];
            var p = item.transform.position;
            var q = item.transform.rotation;
            PosePacket.WritePose(data, 0, new TrackedPose(p.x, p.y, p.z, q.x, q.y, q.z, q.w));
            data[PoseSize] = Handovers.OwnItem;
            data[PoseSize + 1] = rushed.Remove(item) ? (byte)1 : (byte)0;
            record.CopyTo(data, HeaderSize);
            var id = Guid.NewGuid();
            if (session.Lend(id, data)) lent.Add(item, new Lent { Id = id, Members = Members(item), Record = saved });
            else if (data.Length > PoseSession.MaxLoan) declined.Add(item);
        }

        private bool Offerable(Interactable item) =>
            !declined.Contains(item) && item.gameObject.activeInHierarchy && item.throwable && item.throwable.Storable &&
            !item.throwable.Storable.IsInStorage && item.TryGetComponent<SerializableObjectRoot>(out _) &&
            (!item.GetComponent<DoNotAutoStore>() || OutfitStash.IsOut(item)) && !SharedItems.Holds(item) && !SharedItems.LiveGrenade(item) &&
            !(item.TryGetComponent<StoreBox>(out var box) && box.Purchasable && !box.Purchased);

        // Something lying on a Hub machine is being sold or scanned there.
        private bool Sensed(Interactable item)
        {
            if (sensors == null || built != HubStations.Built)
            {
                built = HubStations.Built;
                sensors = Object.FindObjectsByType<VendoObjectSensor>(FindObjectsSortMode.None);
            }
            foreach (var sensor in sensors)
                if (sensor && sensor.isActiveAndEnabled && !HubRecyclers.Counts(sensor) && sensor.SensedObjects != null)
                    foreach (var group in sensor.SensedObjects)
                        foreach (var body in group)
                            if (body && (body == item.virtualRigidbody || body.gameObject == item.gameObject)) return true;
            return false;
        }

        private static GameObject[] Members(Interactable item)
        {
            var group = item.virtualRigidbody ? item.virtualRigidbody.parent : null;
            return group ? group.childBodies.Where(b => b).Select(b => b.gameObject).ToArray() : new[] { item.gameObject };
        }

        private void Follow()
        {
            foreach (var item in lent.Keys.ToArray())
            {
                var loan = lent[item];
                var state = session.Lent(loan.Id, out _);
                if (state == LoanState.Placed && item && item.Root.IsBeingHeld && !loan.Hidden.On) session.AskBack(loan.Id);
                else if (state == LoanState.Placed) Hide(item, loan);
                else if (state != LoanState.Sending) Resolve(item, loan, state == LoanState.Settled, state == LoanState.Refused);
            }
        }

        private void Resolve(Interactable item, Lent loan, bool taken, bool refused)
        {
            session.CloseLoan(loan.Id);
            lent.Remove(item);
            loose.Remove(item);
            // Nobody can have kept what never left this hand.
            if (taken && !loan.Hidden.On && item && item.Root.IsBeingHeld)
            {
                Debug.LogWarning($"[Loan] The host says {item.name} is gone, but it is in this player's hand. It stays.");
                return;
            }
            if (!taken)
            {
                loan.Hidden.Show();
                if (refused && item) declined.Add(item);
                if (refused) Debug.Log($"[Loan] The host cannot share {(item ? item.name : "an item")}. It stays here.");
                return;
            }
            if (!HubRecyclers.Spent(loan.Record)) TakenItems.Add(loan.Record, false);
            if (item && item.Root.IsBeingHeld) item.Root.ForceDrop();
            foreach (var member in loan.Members)
            {
                if (!member) continue;
                // Destruction waits for the frame to end. Storing on exit does not.
                member.SetActive(false);
                Object.Destroy(member);
            }
            Forget();
            Debug.Log("[Loan] Somebody kept an item this player put down.");
        }

        // A crash must not bring back the item, or the page it came from.
        internal static void Forget()
        {
            RefreshAutosave();
            OwnSaves.Inventory.SetDirty();
            SaveManager.CurrentProfile.Save(true);
        }

        // An autosave from before the handover would bring the item back.
        private static void RefreshAutosave()
        {
            var place = AutoStoreLooseItems.AutosaveDataLocation;
            var saved = SaveManager.CurrentProfile.GetOrCreateComponent<AutoStoreLooseItems.AutosaveData>(place.Namespace, place.Name);
            var keeper = saved.objectStates == null ? null : Object.FindFirstObjectByType<AutoStoreLooseItems>();
            if (keeper) AccessTools.Method(typeof(AutoStoreLooseItems), "Autosave").Invoke(keeper, null);
        }

        private static void Hide(Interactable item, Lent loan) { if (!loan.Hidden.On) loan.Hidden.Hide(item, loan.Members); }

        // A guest gave the real item back, so the copies here are new objects.
        internal void Replace(List<GameObject> parts)
        {
            foreach (var part in parts)
            {
                if (!part || !part.TryGetComponent<SerializableObjectRoot>(out var root)) continue;
                foreach (var copy in copies.Values)
                    for (int i = 0; i < copy.Members.Length; i++)
                    {
                        var old = copy.Members[i];
                        if (!old || old == part || !old.TryGetComponent<SerializableObjectRoot>(out var past) || past.InstanceSeed != root.InstanceSeed) continue;
                        if (copy.Item && copy.Item.gameObject == old) copy.Item = part.GetComponent<Interactable>();
                        copy.Members[i] = part;
                        Mark(part);
                    }
                foreach (var old in owed.Keys.ToArray())
                {
                    if (!old || old.gameObject == part || !old.TryGetComponent<SerializableObjectRoot>(out var past) || past.InstanceSeed != root.InstanceSeed) continue;
                    owed.Add(part.GetComponent<Interactable>(), owed[old]);
                    owed.Remove(old);
                    Mark(part);
                }
            }
        }

        private static void Mark(GameObject member)
        {
            DoNotAutoStore.AddTo(member);
            member.GetComponent<DoNotAutoStore>().DeleteOnGrab = false;
        }

        internal void Place(Guid id, ulong owner, byte[] data)
        {
            if (TrialLies) { session.AnswerLoan(id, LoanState.Settled); return; }
            GameObject[] objects = null;
            try
            {
                var pose = data.Length > HeaderSize ? PosePacket.ReadPose(data, 0) : default;
                var state = pose.IsValid ? OwnSaves.Unpack(data.Skip(HeaderSize).ToArray()) : null;
                if (state != null && session.Tracks.TryGetValue(owner, out var track) &&
                    ItemLease.DistanceSquared(pose, track.Latest.Head) < 15*15)
                {
                    objects = ObjectSerialization.RestoreObjects(state, new Vector3(pose.X, pose.Y, pose.Z),
                        new Quaternion(pose.Qx, pose.Qy, pose.Qz, pose.Qw).normalized);
                    var item = objects != null && objects.Length == state.Objects.Count && objects[0] ?
                        SharedItems.Primary(objects[0].GetComponent<Interactable>()) : null;
                    if (item && objects.All(o => o) && CampaignStorage.Complete(item, objects.Length))
                    {
                        shared.Register(item, true);
                        if (shared.RegisteredItem(item) && shared.CanStoreAssembly(item))
                        {
                            // It is not the host's to keep until somebody takes it.
                            foreach (var member in objects)
                            {
                                Mark(member);
                            }
                            copies.Add(id, new Copy { Item = item, Members = objects, Owner = owner, State = Fingerprint(item) });
                            LastCopy = item;
                            Placed++;
                            session.AnswerLoan(id, LoanState.Placed, shared.LooseId(item));
                            Debug.Log($"[Loan] Placed {item.name} from player={owner} parts={objects.Length}");
                            if (data[PoseSize + 1] == 1) Arrived?.Invoke(item, owner);
                            return;
                        }
                        if (shared.RegisteredItem(item)) { shared.ConsumeAssembly(item); objects = null; }
                    }
                }
            }
            catch (Exception error) { Debug.LogWarning("[Loan] Could not place a guest's item. " + error.Message); }
            Remove(objects);
            session.AnswerLoan(id, LoanState.Refused);
        }

        private static bool Stored(GameObject part) => part.TryGetComponent<Storable>(out var place) && place.IsInStorage;

        // Everything about an item except where it lies.
        private static string Fingerprint(Interactable item)
        {
            var state = ObjectSerialization.SaveObjectState(item.gameObject);
            if (state == null) return null;
            foreach (var part in state.Objects) part.Transform = default;
            return JsonConvert.SerializeObject(state, SaveManager.GetJsonSettings());
        }

        // The gun a part is fixed to, or the item itself.
        private static Interactable Whole(Interactable item)
        {
            var group = item && item.virtualRigidbody ? item.virtualRigidbody.parent : null;
            return group && group.root && group.root.TryGetComponent<Interactable>(out var root) ? root : item;
        }

        // A lent magazine inside a lent gun is still lent. Inside the host's own gun it is used.
        private bool OnLoan(Interactable root) => root && (owed.ContainsKey(root) ||
            copies.Values.Any(c => c.Item == root || c.Members.Contains(root.gameObject)));

        private bool Kept(Copy copy) => !copy.Item || copy.Members.Any(m => !m || Stored(m)) || !OnLoan(Whole(copy.Item)) ||
            Whole(copy.Item) == copy.Item && !shared.RegisteredItem(copy.Item);

        private Guid[] Together(Interactable item)
        {
            var root = Whole(item);
            return copies.Where(c => c.Value.Item && Whole(c.Value.Item) == root).Select(c => c.Key).ToArray();
        }

        private static void Unmark(GameObject member)
        {
            if (member && member.TryGetComponent<DoNotAutoStore>(out var mark)) Object.Destroy(mark);
        }

        // An item of a guest's that the host has here only for a moment.
        internal void Owe(Interactable item, ulong owner)
        {
            foreach (var part in Members(item))
                if (part.TryGetComponent<Interactable>(out var own)) { owed[own] = owner; Mark(part); }
        }
        // Host: whether this player may pick up something that lies in the Hub.
        internal bool MayTake(Interactable item, ulong who)
        {
            item = SharedItems.Primary(item);
            if (!item || shared.BoughtBy(item, who) || Owes(item, who)) return true;
            ulong owner = owed.TryGetValue(item, out ulong guest) ? guest : copies.Values.FirstOrDefault(c => c.Item == item)?.Owner ?? 0;
            if (owner == who) return true;
            return owner == 0 ? Sharing.May(Sharing.Items, who) : session.CardOf(owner)?.Allows(Sharing.Items, session.StationOf(who)) == true;
        }
        internal bool Owes(Interactable item, ulong owner) => item && owed.TryGetValue(item, out ulong who) && who == owner;

        private void Forget(Interactable part)
        {
            owed.Remove(part);
            if (part) Unmark(part.gameObject);
        }

        // The original goes. Parts that nobody kept still belong to the guest.
        private void Settle(Guid id, Copy copy)
        {
            copies.Remove(id);
            foreach (var member in copy.Members)
            {
                if (!member) continue;
                if (!Stored(member) && member.activeInHierarchy && member.TryGetComponent<Interactable>(out var part)) owed[part] = copy.Owner;
                else Unmark(member);
            }
            session.AnswerLoan(id, LoanState.Settled);
            Debug.Log($"[Loan] A guest's {(copy.Item ? copy.Item.name : "item")} was kept or used here. parts={string.Join(",", copy.Members.Select(m => !m ? "gone" : Stored(m) ? "stored" : "loose"))}");
        }

        // The copies go, and each guest's own item is theirs again.
        private void Return(Guid[] ids)
        {
            var gone = ids.Select(id => copies[id]).ToArray();
            foreach (var id in ids) copies.Remove(id);
            foreach (var copy in gone)
                foreach (var member in copy.Members)
                    if (member && member.TryGetComponent<Magazine>(out var magazine)) Detach(magazine);
            foreach (var copy in gone)
            {
                if (copy.Item && copy.Item.TryGetComponent<FirearmBase>(out var gun))
                    foreach (var well in gun.GetMagazineWells()) if (well && well.CurrentMagazine) Detach(well.CurrentMagazine);
                if (copy.Item) shared.ConsumeAssembly(copy.Item);
                foreach (var member in copy.Members)
                    if (member && member.activeSelf && member.TryGetComponent<Interactable>(out var part) && shared.RegisteredItem(part)) shared.ConsumeAssembly(part);
                Remove(copy.Members);
            }
            foreach (var id in ids) session.AnswerLoan(id, LoanState.Returned);
            Debug.Log($"[Loan] {ids.Length} of a guest's items went back unchanged.");
        }

        // A magazine and its gun can belong to different players.
        private void Detach(Magazine magazine)
        {
            var root = Whole(magazine.GetComponent<Interactable>());
            if (!root || !root.TryGetComponent<FirearmBase>(out var gun)) return;
            foreach (var well in gun.GetMagazineWells())
                if (well && well.CurrentMagazine == magazine && well.RemoveMagazine()) shared.Register(magazine.GetComponent<Interactable>(), true);
        }

        private static void Remove(GameObject[] objects)
        {
            if (objects == null) return;
            foreach (var part in objects) if (part) { part.SetActive(false); Object.Destroy(part); }
        }

        // Host, on the way out: what somebody carries goes along, the rest goes home.
        internal void Depart(long now)
        {
            foreach (var id in copies.Keys.ToArray())
            {
                if (!copies.TryGetValue(id, out var copy)) continue;
                if (Kept(copy)) { Settle(id, copy); continue; }
                var root = Whole(copy.Item);
                var ids = Together(root);
                if (!Along(root, now) && ids.All(i => Fingerprint(copies[i].Item) == copies[i].State)) { Return(ids); continue; }
                // It was fired, loaded or taken apart. What is left goes home as it is now.
                foreach (var i in ids) Settle(i, copies[i]);
            }
            foreach (var part in owed.Keys.ToArray())
            {
                if (!part || !owed.TryGetValue(part, out ulong owner)) continue;
                // Already gone with the gun it was in.
                if (!part.gameObject.activeInHierarchy) { owed.Remove(part); continue; }
                var root = Whole(part);
                if (root != part && owed.ContainsKey(root)) { owed.Remove(part); continue; } // It leaves with its gun.
                if (shared.Travelling(root)) Remove(Members(root)); // A saved record carries this one.
                else if (root == part && !Along(root, now) && save(owner, root, shared)) Debug.Log("[Loan] Sent a changed item home.");
                else foreach (var member in Members(root)) Unmark(member);
                owed.Remove(part);
            }
        }

        private bool Along(Interactable root, long now) =>
            shared.Travelling(root) || !session.Sandbox && shared.CurrentHolder(root, now) == session.LocalId;

        // Guest, on the way out: wait until the host has decided about every item.
        internal bool HoldTravel(long now)
        {
            if (!guest || lent.Count == 0) return false;
            if (travelSince == 0) travelSince = now;
            foreach (var loan in lent.Values)
                if (session.Lent(loan.Id, out _) is LoanState.Sending || now - travelSince > 1500) session.AskBack(loan.Id);
            Follow();
            return lent.Count != 0 && now - travelSince < 4000;
        }

        public void Dispose()
        {
            foreach (var entry in lent.ToArray()) Resolve(entry.Key, entry.Value, false, false);
            foreach (var id in copies.Keys.ToArray())
            {
                if (!copies.TryGetValue(id, out var copy)) continue;
                if (Kept(copy)) Settle(id, copy);
                else Return(Together(copy.Item));
            }
            foreach (var part in owed.ToArray())
                if (part.Key && part.Key.gameObject.activeInHierarchy && Whole(part.Key) == part.Key && !shared.Travelling(part.Key)) save(part.Value, part.Key, shared);
            owed.Clear();
        }
    }
}
