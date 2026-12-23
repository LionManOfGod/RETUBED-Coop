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
        private const int PoseSize = 28;
        private readonly PoseSession session;
        private readonly SharedItems shared;
        private readonly Player player;
        private readonly bool guest;

        private sealed class Lent
        {
            internal Guid Id;
            internal GameObject[] Members;
            internal readonly List<Renderer> Seen = new List<Renderer>();
            internal readonly List<Collider> Solid = new List<Collider>();
            internal readonly List<Rigidbody> Moving = new List<Rigidbody>();
            internal bool Hidden;
        }
        private sealed class Copy
        {
            internal Interactable Item;
            internal GameObject[] Members;
        }
        private readonly Dictionary<Interactable, long> loose = new Dictionary<Interactable, long>();
        private readonly HashSet<Interactable> declined = new HashSet<Interactable>();
        private readonly Dictionary<Interactable, Lent> lent = new Dictionary<Interactable, Lent>();
        private readonly Dictionary<Guid, Copy> copies = new Dictionary<Guid, Copy>();
        private VendoObjectSensor[] sensors;
        private long travelSince;

        internal int Hidden => lent.Values.Count(l => l.Hidden);
        internal int Copies => copies.Count;
        internal int Placed { get; private set; }
        internal Interactable LastCopy { get; private set; }
        internal uint SharedId(Interactable item) =>
            item && lent.TryGetValue(item, out var loan) && session.Lent(loan.Id, out uint id) == LoanState.Placed ? id : 0;
        internal void AskBack(Interactable item) { if (lent.TryGetValue(item, out var loan)) session.AskBack(loan.Id); }

        internal HubLoans(PoseSession session, SharedItems shared, Player player, bool guest)
        {
            this.session = session;
            this.shared = shared;
            this.player = player;
            this.guest = guest;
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
                var copy = copies[id];
                if (Kept(copy)) Settle(id, copy);
                else if (session.WantsBack(id)) Return(id, copy);
            }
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
            if (!item) return;
            loose[item] = 0;
            declined.Remove(item);
        }

        private void Consider(Interactable item, long now)
        {
            if (!item) { loose.Remove(item); return; }
            if (lent.TryGetValue(item, out var open))
            {
                // Picked up again before the host had it.
                if (item.Root.IsBeingHeld && !open.Hidden) session.AskBack(open.Id);
                return;
            }
            if (item.Root.IsBeingHeld || !Offerable(item)) { loose[item] = 0; return; }
            if (loose[item] == 0) { loose[item] = now; return; }
            long rest = now - loose[item];
            if (rest < 400 || rest < 2500 && item.Rigidbody && item.Rigidbody.linearVelocity.sqrMagnitude > .1f ||
                session.CampaignSeed.HasValue || Sensed(item)) return;
            var saved = ObjectSerialization.SaveObjectState(item.gameObject);
            if (saved == null || saved.GridSize == Vector2Int.zero) { declined.Add(item); return; }
            var record = OwnSaves.Pack(JsonConvert.SerializeObject(saved, SaveManager.GetJsonSettings()));
            var data = new byte[PoseSize + record.Length];
            var p = item.transform.position;
            var q = item.transform.rotation;
            PosePacket.WritePose(data, 0, new TrackedPose(p.x, p.y, p.z, q.x, q.y, q.z, q.w));
            record.CopyTo(data, PoseSize);
            var id = Guid.NewGuid();
            if (session.Lend(id, data)) lent.Add(item, new Lent { Id = id, Members = Members(item) });
            else if (data.Length > PoseSession.MaxLoan) declined.Add(item);
        }

        private bool Offerable(Interactable item) =>
            !declined.Contains(item) && item.gameObject.activeInHierarchy && item.throwable && item.throwable.Storable &&
            !item.throwable.Storable.IsInStorage && item.TryGetComponent<SerializableObjectRoot>(out _) &&
            !item.GetComponent<DoNotAutoStore>() && !SharedItems.Holds(item) && !SharedItems.LiveGrenade(item) &&
            !(item.TryGetComponent<StoreBox>(out var box) && box.Purchasable && !box.Purchased);

        // Something lying on a Hub machine is being sold or scanned there.
        private bool Sensed(Interactable item)
        {
            sensors ??= Object.FindObjectsByType<VendoObjectSensor>(FindObjectsSortMode.None);
            foreach (var sensor in sensors)
                if (sensor && sensor.isActiveAndEnabled && sensor.SensedObjects != null)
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
                if (state == LoanState.Placed && item && item.Root.IsBeingHeld && !loan.Hidden) session.AskBack(loan.Id);
                else if (state == LoanState.Placed) Hide(item, loan);
                else if (state != LoanState.Sending) Resolve(item, loan, state == LoanState.Settled, state == LoanState.Refused);
            }
        }

        private void Resolve(Interactable item, Lent loan, bool taken, bool refused)
        {
            session.CloseLoan(loan.Id);
            lent.Remove(item);
            loose.Remove(item);
            if (!taken)
            {
                Show(loan);
                if (refused && item) declined.Add(item);
                if (refused) Debug.Log($"[Loan] The host cannot share {(item ? item.name : "an item")}. It stays here.");
                return;
            }
            if (item && item.Root.IsBeingHeld) item.Root.ForceDrop();
            foreach (var member in loan.Members)
            {
                if (!member) continue;
                // Destruction waits for the frame to end. Storing on exit does not.
                member.SetActive(false);
                Object.Destroy(member);
            }
            RefreshAutosave();
            // A crash must not bring back the page the item came from.
            OwnSaves.Inventory.SetDirty();
            SaveManager.CurrentProfile.Save(true);
            Debug.Log("[Loan] Somebody kept an item this player put down.");
        }

        // An autosave from before the handover would bring the item back.
        private static void RefreshAutosave()
        {
            var place = AutoStoreLooseItems.AutosaveDataLocation;
            var saved = SaveManager.CurrentProfile.GetOrCreateComponent<AutoStoreLooseItems.AutosaveData>(place.Namespace, place.Name);
            var keeper = saved.objectStates == null ? null : Object.FindFirstObjectByType<AutoStoreLooseItems>();
            if (keeper) AccessTools.Method(typeof(AutoStoreLooseItems), "Autosave").Invoke(keeper, null);
        }

        // The item must stay active, or the game would not store it on exit.
        private static void Hide(Interactable item, Lent loan)
        {
            if (loan.Hidden) return;
            loan.Hidden = true;
            foreach (var member in loan.Members)
            {
                if (!member) continue;
                foreach (var part in member.GetComponentsInChildren<Renderer>(true)) if (part.enabled) { part.enabled = false; loan.Seen.Add(part); }
                foreach (var part in member.GetComponentsInChildren<Collider>(true)) if (part.enabled) { part.enabled = false; loan.Solid.Add(part); }
            }
            if (item && item.Rigidbody && !item.Rigidbody.isKinematic)
            {
                item.Rigidbody.linearVelocity = item.Rigidbody.angularVelocity = Vector3.zero;
                item.Rigidbody.isKinematic = true;
                loan.Moving.Add(item.Rigidbody);
            }
        }

        private static void Show(Lent loan)
        {
            if (!loan.Hidden) return;
            loan.Hidden = false;
            foreach (var part in loan.Seen) if (part) part.enabled = true;
            foreach (var part in loan.Solid) if (part) part.enabled = true;
            foreach (var body in loan.Moving) if (body) body.isKinematic = false;
        }

        private void Place(Guid id, ulong owner, byte[] data)
        {
            GameObject[] objects = null;
            try
            {
                var pose = data.Length > PoseSize ? PosePacket.ReadPose(data, 0) : default;
                var state = pose.IsValid ? OwnSaves.Unpack(data.Skip(PoseSize).ToArray()) : null;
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
                                DoNotAutoStore.AddTo(member);
                                member.GetComponent<DoNotAutoStore>().DeleteOnGrab = false;
                            }
                            copies.Add(id, new Copy { Item = item, Members = objects });
                            LastCopy = item;
                            Placed++;
                            session.AnswerLoan(id, LoanState.Placed, shared.LooseId(item));
                            Debug.Log($"[Loan] Placed {item.name} from player={owner} parts={objects.Length}");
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

        private bool Kept(Copy copy)
        {
            if (!copy.Item || !shared.RegisteredItem(copy.Item)) return true;
            foreach (var member in copy.Members)
                if (!member || member.TryGetComponent<Storable>(out var stored) && stored.IsInStorage) return true;
            return false;
        }

        private void Settle(Guid id, Copy copy)
        {
            copies.Remove(id);
            foreach (var member in copy.Members)
                if (member && member.TryGetComponent<DoNotAutoStore>(out var mark)) Object.Destroy(mark);
            session.AnswerLoan(id, LoanState.Settled);
            Debug.Log("[Loan] A guest's item was kept or used here.");
        }

        private void Return(Guid id, Copy copy)
        {
            copies.Remove(id);
            shared.ConsumeAssembly(copy.Item);
            Remove(copy.Members);
            session.AnswerLoan(id, LoanState.Returned);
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
                var copy = copies[id];
                bool along = !Kept(copy) && (shared.Travelling(copy.Item) || !session.Sandbox && shared.CurrentHolder(copy.Item, now) == session.LocalId);
                if (Kept(copy) || along) SettleTravel(id, copy);
                else Return(id, copy);
            }
        }

        private void SettleTravel(Guid id, Copy copy)
        {
            bool guestHas = copy.Item && shared.Travelling(copy.Item);
            Settle(id, copy);
            // A guest carries this one from a saved record, so the original must not be stored too.
            if (guestHas) Remove(copy.Members);
        }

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
            foreach (var entry in copies.ToArray())
                if (Kept(entry.Value)) Settle(entry.Key, entry.Value);
                else Return(entry.Key, entry.Value);
        }
    }
}
