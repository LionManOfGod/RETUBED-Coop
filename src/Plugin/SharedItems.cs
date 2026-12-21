using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The sole physical body stays in the host's scene. Guests never instantiate item scripts.
    internal sealed class SharedItems : IDisposable
    {
        private const int Limit = 24;
        private readonly PoseSession session;
        private readonly CombatItems items;
        private readonly Player player;
        private readonly bool guest;
        private readonly Func<ulong, bool> allowed;
        private readonly Dictionary<Interactable, Body> bodies = new Dictionary<Interactable, Body>();
        private readonly Dictionary<uint, View> views = new Dictionary<uint, View>();
        private readonly List<Interactable> gone = new List<Interactable>();
        private readonly List<uint> expired = new List<uint>();
        private uint nextId;
        private long nextSend;
        private Grip left, right;
        public int Count => guest ? views.Count : bodies.Count;
        public ItemState Last { get; private set; }

        private sealed class View
        {
            public ItemState State;
            public long Seen;
            public ObjectHandle<GameObject> Asset;
            public Transform Root;
        }

        private sealed class Body
        {
            public ItemLease Lease;
            public uint Content, Sequence;
            public bool Driven;
            public Vector3 Offset, Velocity, LastPosition;
            public Quaternion Rotation;
            public long LastMove;
        }

        public SharedItems(PoseSession session, CombatItems items, Player player, bool guest, Func<ulong, bool> allowed)
        {
            this.session = session;
            this.items = items;
            this.player = player;
            this.guest = guest;
            this.allowed = allowed;
            if (guest) session.ItemReceived += Receive;
        }

        public void Register(Interactable item)
        {
            if (guest || !item || bodies.Count >= Limit || bodies.ContainsKey(item) ||
                !item.throwable || !item.virtualRigidbody || !item.Rigidbody || item.IsCompoundBody ||
                !item.TryGetComponent<SerializableObjectRoot>(out var root)) return;
            var def = root.ItemDef.GetAsset();
            if (!def || !def.HasProperty<ItemMeleeWeaponDef>() || def.HasProperty<ItemFirearmDef>() ||
                !items.TryGetId(def, out uint content)) return;
            bodies.Add(item, new Body { Lease = new ItemLease(++nextId), Content = content });
            Debug.Log($"[Coop] Sharing {def.name} as item {nextId}");
        }

        private static Vector3 Position(TrackedPose p) => new Vector3(p.X, p.Y, p.Z);
        private static Quaternion Rotation(TrackedPose p) => new Quaternion(p.Qx, p.Qy, p.Qz, p.Qw).normalized;

        private static bool Clear(TrackedPose head, TrackedPose item) =>
            !Physics.Linecast(Position(head), Position(item), Singleton<AIManager>.I.environmentLayerMask &
                ~(1 << 11), QueryTriggerInteraction.Ignore);

        private static void Restore(Interactable item, Body body, bool throwing)
        {
            if (!body.Driven || !item) return;
            body.Driven = false;
            item.grabAllowed = true;
            if (item.virtualRigidbody) item.virtualRigidbody.IsKinematic = false;
            if (item.Rigidbody && !item.Rigidbody.isKinematic)
                item.Rigidbody.linearVelocity = throwing ? Vector3.ClampMagnitude(body.Velocity, 8f) : Vector3.zero;
        }

        private void Drive(Interactable item, Body body, long now)
        {
            var lease = body.Lease;
            var pose = PresencePlugin.Capture(item.transform);
            if (item.IsBeingHeld)
            {
                Restore(item, body, false);
                lease.HostGrab(session.LocalId, item.MainHoldingHand == player.LeftInteractionHand ? Side.Left : Side.Right);
                return;
            }
            if (lease.Owner == session.LocalId) lease.Release();
            if (!body.Driven && (!item.grabAllowed || item.Rigidbody.isKinematic)) return;
            ulong old = lease.Owner;
            lease.Resolve(session.Tracks, now, pose, allowed, Clear);
            if (lease.Owner == 0)
            {
                Restore(item, body, old != 0 && session.Tracks.TryGetValue(old, out var track) &&
                    now - track.ReceivedAt < 150 && allowed(old));
                return;
            }
            var remote = session.Tracks[lease.Owner];
            var frame = remote.Latest;
            var hand = lease.Hand == Side.Left ? frame.LeftHand : frame.RightHand;
            var rotation = Rotation(hand);
            if (!body.Driven)
            {
                body.Offset = Quaternion.Inverse(rotation) * (item.transform.position - Position(hand));
                body.Rotation = Quaternion.Inverse(rotation) * item.transform.rotation;
                body.Velocity = Vector3.zero;
                body.LastPosition = item.transform.position;
                body.LastMove = remote.ReceivedAt;
                item.grabAllowed = false;
                item.virtualRigidbody.IsKinematic = true;
                body.Driven = true;
            }
            Vector3 point = Position(hand) + rotation * body.Offset;
            if ((point - body.LastPosition).sqrMagnitude > 1 ||
                Physics.Linecast(body.LastPosition, point, Singleton<AIManager>.I.environmentLayerMask &
                    ~(1 << 11), QueryTriggerInteraction.Ignore))
            {
                lease.Release();
                Restore(item, body, false);
                return;
            }
            if (remote.ReceivedAt > body.LastMove)
            {
                body.Velocity = (point - body.LastPosition) * (1000f / (remote.ReceivedAt - body.LastMove));
                body.LastMove = remote.ReceivedAt;
                body.LastPosition = point;
            }
            item.Rigidbody.MovePosition(point);
            item.Rigidbody.MoveRotation(rotation * body.Rotation);
        }

        public void Update(long now)
        {
            if (guest)
            {
                expired.Clear();
                foreach (var pair in views)
                {
                    var view = pair.Value;
                    if (now - view.Seen > 600)
                    {
                        Object.Destroy(view.Root.gameObject);
                        view.Asset.Release();
                        expired.Add(pair.Key);
                    }
                    else PresencePlugin.Move(view.Root, view.State.Pose, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 30));
                }
                foreach (uint id in expired) views.Remove(id);
                return;
            }
            Register(player.LeftInteractionHand.HoldingInteractable);
            Register(player.RightInteractionHand.HoldingInteractable);
            gone.Clear();
            foreach (var pair in bodies)
            {
                var item = pair.Key;
                var body = pair.Value;
                if (!item || !item.gameObject.activeInHierarchy || !item.Rigidbody || item.IsCompoundBody ||
                    (item.throwable.Storable && item.throwable.Storable.IsInStorage))
                {
                    Restore(item, body, false);
                    gone.Add(item);
                    continue;
                }
                var lease = body.Lease;
                var oldOwner = lease.Owner;
                var oldHand = lease.Hand;
                Drive(item, body, now);
                if (now < nextSend && oldOwner == lease.Owner && oldHand == lease.Hand) continue;
                Last = new ItemState(lease.Id, body.Content, lease.Epoch, ++body.Sequence, lease.Owner,
                    lease.Hand, PresencePlugin.Capture(item.transform));
                session.PublishItem(Last);
            }
            foreach (var item in gone) bodies.Remove(item);
            if (now >= nextSend) nextSend = now + 50;
        }

        private void Receive(ItemState state, long now)
        {
            if (!views.TryGetValue(state.Id, out var view))
            {
                if (views.Count >= Limit || !items.TryGetValue(state.Content, out var item) ||
                    !item.HasProperty<ItemMeleeWeaponDef>() || item.HasProperty<ItemFirearmDef>()) return;
                view = new View { Asset = item.Prefab.GetHandle(), Root = new GameObject("Shared " + item.name).transform };
                if (EnemyView.AddRigidMeshes(view.Asset.Object.transform, view.Root) == 0)
                {
                    Object.Destroy(view.Root.gameObject);
                    view.Asset.Release();
                    return;
                }
                PresencePlugin.Move(view.Root, state.Pose, 1);
                views.Add(state.Id, view);
            }
            else if (view.State.Content != state.Content || unchecked((int)(state.Sequence - view.State.Sequence)) <= 0)
                return;
            view.State = Last = state;
            view.Seen = now;
        }

        private Grip Select(TrackedPose hand, bool pressed, Grip current, Grip other)
        {
            if (!pressed) return default;
            if (current.Id != 0)
            {
                if (views.TryGetValue(current.Id, out var existing) && existing.State.Epoch == current.Epoch &&
                    (existing.State.Owner == 0 || existing.State.Owner == session.LocalId)) return current;
                return default;
            }
            float best = .25f * .25f;
            Grip result = default;
            foreach (var view in views.Values)
            {
                var state = view.State;
                if (state.Owner != 0 || state.Id == other.Id) continue;
                float distance = ItemLease.DistanceSquared(hand, state.Pose);
                if (distance > best) continue;
                best = distance;
                result = new Grip(state.Id, state.Epoch);
            }
            return result;
        }

        public PoseFrame Request(PoseFrame p, bool gripLeft, bool gripRight)
        {
            left = Select(p.LeftHand, gripLeft, left, right);
            right = Select(p.RightHand, gripRight, right, left);
            return new PoseFrame(p.Sequence, p.TimeMilliseconds, p.Head, p.LeftHand, p.RightHand,
                p.LeftGun, p.RightGun, left, right);
        }

        public void Dispose()
        {
            session.ItemReceived -= Receive;
            foreach (var pair in bodies) Restore(pair.Key, pair.Value, false);
            foreach (var view in views.Values)
            {
                if (view.Root) Object.Destroy(view.Root.gameObject);
                view.Asset.Release();
            }
            views.Clear();
            bodies.Clear();
        }
    }
}
