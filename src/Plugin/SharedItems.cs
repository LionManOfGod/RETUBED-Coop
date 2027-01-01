using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using Footlong.PortCompat;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The sole physical body stays in the host scene. Guest item scripts never run.
    internal sealed partial class SharedItems : IDisposable
    {
        private int Limit => session.Raid ? 2048 : session.Playing ? 512 : session.CampaignEnabled ? 128 : 24;
        private readonly PoseSession session;
        private readonly CombatItems items;
        private readonly Player player;
        private readonly bool guest;
        private readonly Dictionary<ulong, RemoteTarget> targets;
        private SharedTriggers triggers;
        private readonly SharedHands hands;
        // The Hub: whether a player may pick this up. Whoever has it already keeps it.
        internal Func<Interactable, ulong, bool> MayHold;
        private Func<ulong, bool> mayHold;
        private Interactable asking;
        private bool MayStillHold(ulong id) => Allowed(id) && (bodies[asking].Lease.Owner == id || MayHold(asking, id));
        private bool Allowed(ulong id) => targets.TryGetValue(id, out var target) && target.Active;
        public float PeakPressure { get; private set; }
        public uint CreditedShots { get; private set; }
        internal static Interactable Primary(Interactable item)
        {
            if (item && item.IsCompoundBody && item.compound.root)
                return item.compound.root.GetComponent<Interactable>();
            return item;
        }

        internal bool RegisteredItem(Interactable item) => item && bodies.ContainsKey(item);

        public bool Registered(InteractionHand hand)
        {
            var primary = Primary(hand.HoldingInteractable);
            return primary && bodies.ContainsKey(primary);
        }
        private readonly Dictionary<Interactable, Body> bodies = new Dictionary<Interactable, Body>();
        private readonly Dictionary<uint, View> views = new Dictionary<uint, View>();
        private readonly List<Interactable> gone = new List<Interactable>();
        private readonly List<uint> expired = new List<uint>();
        private uint nextId;
        private long nextSend;
        private Grip left, right;
        internal bool FreeToRescue(Side side) => side == Side.Left
            ? left.Id == 0 && !contactLeft.Active : right.Id == 0 && !contactRight.Active;
        public uint Flashes { get; private set; }
        public bool HasMagazineView(uint id) => views.TryGetValue(id, out var view) &&
            view.Magazine && view.Magazine.GetComponentInChildren<MeshRenderer>();
        public bool SawSlide(uint id) => views.TryGetValue(id,out var view) && view.Slide &&
            view.Slide.childCount > 0 && view.Slide.localPosition.z < -.01f;
        public int Count => guest ? views.Count : bodies.Count;
        public ItemState Last { get; private set; }

        private readonly FittingSource fittings = new FittingSource();

        // Host: guns in the level that no player has taken away, and what is on them.
        internal void Lying(System.Action<uint, int, Transform, uint> tell)
        {
            foreach (var entry in bodies)
            {
                var body = entry.Value;
                if (!entry.Key || !body.Gun || body.Suspended || body.Lease.Stored || body.Snapshot.Id == 0) continue;
                tell(body.Lease.Id, -1, body.Gun.transform, body.Content);
                for (int i = 0; i < body.Snapshot.PartCount; i++)
                    if (body.Mounted[i]) tell(body.Lease.Id, i, body.Mounted[i].transform, body.Snapshot.Parts[i].Item);
            }
        }

        // Guest: what the host says about them may come long after the gun itself.
        internal void ShowLying(ulong from)
        {
            foreach (var entry in views)
            {
                var view = entry.Value;
                if (view.State.Chamber == ChamberState.None || !view.Root) continue;
                view.Shown.Show(Stowed.Of(from, entry.Key, Stowed.Ground, 0, view.State.Content), items, view.Root, view.Asset.Object, Pose.identity);
                for (int i = 0; i < view.Mounted.Count; i++)
                    if (view.Mounted[i] is { } part && part.Root)
                        part.Shown.Show(Stowed.Of(from, entry.Key, Stowed.GroundPart, (byte)i, part.Id), items, part.Root, part.Asset.Object, Pose.identity);
            }
        }

        private sealed class MountedVisual
        {
            public bool Aimable;
            public uint Id;
            public GrabPoint Fore;
            public ObjectHandle<GameObject> Asset;
            public Transform Root;
            public readonly Stowed.View Shown = new Stowed.View();
            public void Dispose()
            {
                Shown.Clear();
                if (Root) Object.Destroy(Root.gameObject);
                Asset?.Release();
            }
        }

        public bool HasAttachmentView(uint id) => views.TryGetValue(id, out var view) &&
            view.Mounted.Count > 0 && view.Mounted[0].Root && view.Mounted[0].Root.GetComponentInChildren<MeshRenderer>();

        private void RenderAttachments(View view, ItemState state)
        {
            var parts = view.Mounted;
            while (parts.Count > state.PartCount)
            {
                parts[parts.Count-1].Dispose();
                parts.RemoveAt(parts.Count-1);
            }
            for (int i=0; i<state.PartCount; i++)
            {
                var part = state.Parts[i];
                if (parts.Count == i) parts.Add(null);
                if (parts[i]?.Id != part.Item)
                {
                    parts[i]?.Dispose();
                    var next = parts[i] = new MountedVisual { Id = part.Item };
                    if (!items.TryGetValue(part.Item, out var def) || !def.HasProperty<ItemStorableDef>()) continue;
                    next.Asset = def.Prefab.GetHandle();
                    var prefab = next.Asset.Object;
                    if (!prefab || !prefab.GetComponent<Attachment>()) continue;
                    next.Fore = AccessoryGrip(prefab);
                    next.Aimable = MountedGrip(prefab) != null;
                    next.Root = new GameObject(def.name).transform;
                    next.Root.SetParent(view.Root, false);
                    EnemyView.AddRigidMeshes(prefab.transform, next.Root);
                }
                var root = parts[i].Root;
                if (!root) continue;
                root.localPosition = Position(part.Pose);
                root.localRotation = Rotation(part.Pose);
            }
        }

        private sealed class View
        {
            public readonly List<MountedVisual> Mounted = new List<MountedVisual>();
            public void Dispose()
            {
                HeldSolid.Drop(ref Solid);
                Shown.Clear();
                foreach (var part in Mounted) part.Dispose();
                if (Box != null) Box.Dispose();
                if (Root) Object.Destroy(Root.gameObject);
                if (Sound) Sound.ReleaseSampleData();
                MagazineAsset?.Release();
                Asset.Release();
            }
            public BoxDisplay Box;
            public readonly Stowed.View Shown = new Stowed.View();
            public bool Following, Manual, Shaded, ReelDone, ReelAsked;
            public Side Reel;
            public float ReelAt;
            public Vector3 ReelFrom;
            public long EaseUntil;
            public int Stack; // What it gathers with in one hand.
            public GrabPoint Handle;
            public Transform Slide;
            public GrenadeGrip Grenade;
            public GrabPoint[] SlideHandles;
            public GrabPoint SlideGrip, Support;
            public GrabPoint[] Fore;
            public float Stroke;
            public Vector3 SlideOrigin, Swing;
            public ItemState State;
            public long Seen;
            public ObjectHandle<GameObject> Asset;
            public Transform Root;
            public Light Flash;
            public AudioProfileGunShot Sound;
            public long FlashUntil;
            public List<RoundDisplay> Displays;
            public Transform Magazine;
            public ObjectHandle<GameObject> MagazineAsset;
            public HeldSolid Solid;
        }

        private sealed class Body
        {
            public ItemLease Lease;
            public uint Content, Sequence, Shots, InsertedId;
            public Magazine Inserted;
            public ReloadLatch Reload;
            public StoreBox Stock, Parcel; // Unpaid, then paid but unopened.
            public GrenadeGrip Grenade;
            public PowerupCapsule Capsule;
            public TriggerLatch Crush;
            public uint CrushEpoch;
            public Side CrushHand;
            public DetachLatch Detach;
            public ItemState Snapshot;
            public Attachment[] Mounted;
            public Dictionary<Attachment,uint> Installed;
            public Attachment SelectedMount;
            public GrabPoint SelectedPoint;
            public bool Aimable;
            public long Refresh;
            public int Rests;
            public FirearmBase Gun;
            public SelfLoadingFirearm Auto;
            public bool Fragile;
            public GrabPoint Support;
            public GrabPoint[] Fore;
            public SharedTriggers.Control Control;
            public bool Driven, OnBelt, HasGripPose, Collisions, Generated, Suspended, Away;
            public Interactable Locked;
            public RemoteTarget Thrower;
            public Vector3 Offset, Velocity, LastPosition;
            public Quaternion Rotation;
            public long LastMove, StayUntil;
            public ulong Buyer;
        }

        public SharedItems(PoseSession session, CombatItems items, Player player, bool guest, Dictionary<ulong, RemoteTarget> targets)
        {
            this.session = session;
            this.items = items;
            this.player = player;
            this.guest = guest;
            this.targets = targets;
            hands = player.gameObject.AddComponent<SharedHands>();
            hands.Bind(player);
            if (guest)
            {
                session.ItemReceived += Receive;
                session.ItemVanished += Vanish;
                session.ItemConsumed += RetireLoose;
                session.ItemShattered += Shatter;
                session.EffectsChanged += ApplyEffects;
                session.SlowdownChanged += MirrorSlowdown;
            }
            else
            {
                BindStrength();
                PortGameEvents.Shot += OnShot;
                session.SharedGraceExpired += ReleaseExpired;
            }
        }

        private void ReleaseExpired(ulong owner)
        {
            // Only change ownership here. Drive restores physics on the same
            // update, without running native callbacks during packet handling.
            foreach (var body in bodies.Values)
                if (body.Lease.Owner == owner) body.Lease.Release();
        }

        private void OnShot(Vector3 position, Object source)
        {
            if (!(source is FirearmBase gun)) return;
            foreach (var body in bodies.Values)
            {
                if (body.Gun != gun) continue;
                body.Shots++;
                nextSend = 0;
                return;
            }
        }

        public IEnumerable<ItemState> States()
        {
            if (guest)
            {
                foreach (var view in views.Values) yield return view.State;
            }
            else
            {
                foreach (var body in bodies.Values) if (!body.Suspended) yield return body.Snapshot;
            }
        }

        internal Interactable FindBody(uint id)
        {
            foreach (var pair in bodies) if (pair.Value.Lease.Id == id) return pair.Key;
            return null;
        }

        public bool InUse(VirtualRigidbody body)
        {
            var item = body.GetComponent<Interactable>();
            return item && (item.IsBeingHeld || (bodies.TryGetValue(item, out var shared)
                && shared.Lease.Owner != 0));
        }

        public void BindLoot(Interactable item)
        {
            var def = item.GetComponent<SerializableObjectRoot>().ItemDef.GetAsset();
            if (!items.TryGetId(def, out var id)) throw new InvalidOperationException("Unknown generated loot.");
            if (guest) item.gameObject.SetActive(false);
            else Register(item, true);
        }

        public void Register(Interactable item, bool loot = false)
        {
            item = Primary(item);
            if (guest || !item || bodies.Count >= Limit || bodies.ContainsKey(item) ||
                !item.throwable || (!item.virtualRigidbody && !loot) || !item.Rigidbody || item.IsCompoundBody ||
                !item.TryGetComponent<SerializableObjectRoot>(out var root)) return;
            var def = root.ItemDef.GetAsset();
            if (!def || !items.TryGetId(def, out uint content)) return;
            var grenade = GrenadeGrip.For(item.gameObject);
            var capsule = item.GetComponent<PowerupCapsule>();
            var gun = item.GetComponent<FirearmBase>();
            var parcel = item.GetComponent<StoreBox>();
            if (parcel && !(parcel.Purchased && parcel.Contents && items.TryGetId(parcel.Contents,out _))) parcel = null;
            if (gun && SharedTriggers.Supports(gun))
            {
                if (triggers == null) triggers = new SharedTriggers();
            }
            else
            {
                gun = null;
                if (!loot && !parcel && grenade == null && !capsule && !item.GetComponent<SecCard>() && !item.GetComponent<Magazine>() && !Ammo(item) && !def.HasProperty<ItemMeleeWeaponDef>() && !def.HasProperty<ItemMoneyDef>() &&
                    !(item.TryGetComponent<Attachment>(out var part) && !part.Attached && AccessoryGrip(item.gameObject))) return;
            }
            bodies.Add(item, new Body { Lease = new ItemLease(++nextId), Content = content, Gun = gun, Auto = gun as SelfLoadingFirearm, Parcel = parcel, Capsule = capsule, Grenade = grenade,
                Mounted = gun ? new Attachment[ItemState.MaxParts] : null,
                Fore = gun ? Foregrips(gun.gameObject,gun.mainGrip) : null,
                Support = gun ? SupportPoint(gun.gameObject, gun.mainGrip) : null, Generated = loot,
                Fragile = item.GetComponentInChildren<SimpleDestructible>(true) });
            Debug.Log($"[Coop] Sharing {def.name} as item {nextId}");
        }

        // Spent cases stay local. Hundreds can lie around after one fight.
        private static bool Ammo(Interactable item) =>
            item.TryGetComponent<Round>(out var round) ? round.roundData?.fired == false :
            item.GetComponent<StripperClip>() || item.GetComponent<RevolverSpeedloader>();

        internal string TrialContact => $"{contactLeft.Active}/{contactLeft.Fore}/{contactLeft.Support}";

        private void RegisterHeld(InteractionHand hand)
        {
            var held = hand.HoldingInteractable;
            if (held && held.TryGetComponent<MultiGrabInstance>(out var stack))
            {
                // A host grip is authoritative for every child. Resolving only
                // the primary item hides its siblings from the other players.
                foreach (var child in stack.children)
                    if (child && child.parentMultiGrab == stack) Register(child.interactable);
                return;
            }
            // Anything taken out of a shared pack stays shared afterwards.
            Register(held,held && packed.Contains(Primary(held)));
        }

        // What the host holds is a shared item, and shown as one.
        internal int TrialDrawn => views.Values.Count(v => v.State.Owner == 0 && v.Root && v.Root.gameObject.activeInHierarchy && v.Root.GetComponentsInChildren<Renderer>().Any(r => r.enabled));
        internal int TrialPile(ulong owner, Side side) => views.Values.Count(v => v.State.Owner == owner && v.State.Hand == side && v.Root && v.Root.gameObject.activeInHierarchy &&
            v.Root.GetComponentsInChildren<Renderer>().Any(r => r.enabled) && items.TryGetValue(v.State.Content, out var def) && def.name.StartsWith("Round_"));

        internal IEnumerable<Transform> HeldBy(ulong owner)
        {
            foreach (var view in views.Values) if (view.State.Owner == owner && view.Root) yield return view.Root;
        }

        internal bool HasTravelStackViews(ulong owner)
        {
            int left = 0, right = 0;
            foreach (var view in views.Values)
            {
                if (view.State.Owner != owner || !view.Root || !view.Root.GetComponentInChildren<Renderer>(true) ||
                    !items.TryGetValue(view.State.Content,out var def) ||
                    !def.TryGetProperty<ItemMoneyDef>(out var coin) || coin.Denomination != 1) continue;
                if (view.State.Hand == Side.Left) left++;
                if (view.State.Hand == Side.Right) right++;
            }
            return left == 2 && right == 2;
        }

        internal bool Matches(Interactable item, uint epoch) =>
            bodies.TryGetValue(item, out var body) && body.Lease.Epoch == epoch && !body.Suspended;

        internal Grip Held(InteractionHand hand)
        {
            var item = Primary(hand.HoldingInteractable);
            if (!item) return default;
            Register(item, true);
            return bodies.TryGetValue(item, out var body) ? new Grip(body.Lease.Id, body.Lease.Epoch) : default;
        }

        internal bool Deploy(Interactable item)
        {
            Register(item, true);
            return item && bodies.ContainsKey(item);
        }

        internal Action StageCash(ItemDef coin, Transform outlet, out Interactable staged)
        {
            staged = null;
            if (guest || bodies.Count >= Limit) return null;
            var root = Items.SpawnItem(coin, outlet.position, outlet.rotation);
            if (!root) return null;
            Interactable item = null;
            void Discard()
            {
                if (item) bodies.Remove(item);
                if (!root) return;
                root.SetActive(false);
                Object.Destroy(root);
            }
            try
            {
                item = root.GetComponent<Interactable>();
                if (item)
                {
                    Register(item);
                    if (bodies.ContainsKey(item)) { staged = item; return Discard; }
                }
            }
            catch { Discard(); throw; }
            Discard();
            return null;
        }

        public ulong CurrentHolder(Interactable item, long now)
        {
            if (!item || !item.isActiveAndEnabled) return 0;
            // The native hand holds the compound grab root when a magazine is seated.
            if (item.Root.IsBeingHeld)
            {
                var hand = item.Root.MainHoldingHand;
                return hand && (hand == player.LeftInteractionHand || hand == player.RightInteractionHand)
                    ? session.LocalId : 0;
            }
            if (!bodies.TryGetValue(item, out var body) || !body.Driven || !Allowed(body.Lease.Owner)) return 0;
            return body.Lease.ConfirmedHolder(session.Tracks, now);
        }

        internal Side TakeLocalCopy(Interactable item)
        {
            Side hand = Side.None;
            var root = item.Root;
            if (root.IsBeingHeld)
            {
                if (root.MainHoldingHand == player.LeftInteractionHand) hand = Side.Left;
                if (root.MainHoldingHand == player.RightInteractionHand) hand = Side.Right;
            }
            ConsumeAssembly(item);
            return hand;
        }

        internal void ReturnToWorld(Interactable item, ulong owner, Side hand, long now)
        {
            if (hand != Side.None && Allowed(owner) && session.Tracks.TryGetValue(owner, out var track) &&
                now - track.ReceivedAt <= 350)
            {
                var p = hand == Side.Left ? track.Latest.LeftHand : track.Latest.RightHand;
                if (Vector3.Distance(item.transform.position, Position(p)) < 1.25f &&
                    Clear(track.Latest.Head, p)) item.Root.transform.position += Position(p) - item.transform.position;
            }
            item.Root.gameObject.SetActive(true);
            item.Rigidbody.position = item.Root.transform.position;
            item.Rigidbody.linearVelocity = Vector3.zero;
        }

        internal bool Reserve(Interactable item, ulong playerId, uint epoch, uint content, long now)
        {
            if (!item || !bodies.TryGetValue(item, out var body) || body.Suspended ||
                !body.Generated || body.Content != content || body.Lease.Epoch != epoch ||
                CurrentHolder(item, now) != playerId || !CanStoreAssembly(item)) return false;
            Restore(item, body, false);
            body.Suspended = true;
            body.Lease.Invalidate();
            item.Root.gameObject.SetActive(false);
            return true;
        }

        internal bool CanStoreAssembly(Interactable item)
        {
            if (item.TryGetComponent<StoreBox>(out var box) && box.Purchasable && !box.Purchased) return false;
            // The transfer carries one assembly, never a pack with its contents.
            if (Holds(item)) return false;
            var group = item.virtualRigidbody ? item.virtualRigidbody.parent : null;
            if (!group) return true;
            foreach (var member in group.childBodies)
            {
                if (member == item.virtualRigidbody) continue;
                if (member.TryGetComponent<Interactable>(out var other) && bodies.TryGetValue(other, out var body) &&
                    (body.Lease.Owner != 0 || body.Suspended)) return false;
            }
            return true;
        }

        internal void ConsumeAssembly(Interactable item)
        {
            var group = item.virtualRigidbody ? item.virtualRigidbody.parent : null;
            if (!group) { Consume(item); return; }
            var members = group.childBodies.ToArray();
            if (item.Root.IsBeingHeld) item.Root.ForceDrop();
            foreach (var member in members)
            {
                if (member.TryGetComponent<Interactable>(out var other) && bodies.TryGetValue(other, out var body))
                {
                    NotifyConsumed(body.Lease.Id);
                    Restore(other, body, false);
                    bodies.Remove(other);
                }
            }
            foreach (var member in members)
            {
                if (!member) continue;
                member.gameObject.SetActive(false);
                Object.Destroy(member.gameObject);
            }
        }

        public void Consume(Interactable item)
        {
            if (bodies.TryGetValue(item, out var body))
            {
                NotifyConsumed(body.Lease.Id);
                Restore(item, body, false);
                bodies.Remove(item);
            }
            if (item.IsBeingHeld) item.ForceDrop();
            item.gameObject.SetActive(false);
            Object.Destroy(item.gameObject);
        }

        private static Vector3 Position(TrackedPose p) => new Vector3(p.X, p.Y, p.Z);
        private static Quaternion Rotation(TrackedPose p) => new Quaternion(p.Qx, p.Qy, p.Qz, p.Qw).normalized;

        private static bool Clear(TrackedPose head, TrackedPose item) =>
            !Physics.Linecast(Position(head), Position(item), Singleton<AIManager>.I.environmentLayerMask &
                ~(1 << 11), QueryTriggerInteraction.Ignore);

        // The origin of a hat or a pack lies below the floor when the thing rests on it, and the floor would hide
        // it from everybody. What a player sees is its body.
        private static bool Seen(TrackedPose head, Interactable item)
        {
            if (!item) return false;
            bool any = false;
            Bounds whole = default;
            foreach (var part in item.GetComponentsInChildren<Collider>())
            {
                if (!part.enabled || part.isTrigger) continue;
                if (any) whole.Encapsulate(part.bounds); else whole = part.bounds;
                any = true;
            }
            if (!any) return false;
            var middle = whole.center;
            return Clear(head, new TrackedPose(middle.x, middle.y, middle.z, 0, 0, 0, 1)) ||
                Clear(head, new TrackedPose(middle.x, whole.max.y, middle.z, 0, 0, 0, 1));
        }

        private Func<TrackedPose, TrackedPose, bool> clearToAsk;
        private bool ClearToAsk(TrackedPose head, TrackedPose item) =>
            Clear(head, item) || bodies[asking].Lease.Owner == 0 && Seen(head, asking);

        private static void Restore(Interactable item, Body body, bool throwing, RemoteTarget thrower = null)
        {
            if (body.Control != null)
            {
                SharedTriggers.Stop(body.Control);
                body.Control = null;
            }
            body.Grenade?.Release();
            if (!body.Driven || !item) return;
            if (body.OnBelt && item.Rigidbody) item.Rigidbody.detectCollisions = body.Collisions;
            body.OnBelt = false;
            body.Driven = false;
            body.HasGripPose = false;
            body.Reload = default;
            body.Detach = default;
            if (body.Locked) body.Locked.grabAllowed = true;
            body.Locked = null;
            item.grabAllowed = true;
            if (item.virtualRigidbody) item.virtualRigidbody.IsKinematic = false;
            else if (item.Rigidbody) item.Rigidbody.isKinematic = false;
            if (item.Rigidbody && !item.Rigidbody.isKinematic)
            {
                var velocity = throwing ? ReleaseVelocity(body.Velocity, thrower?.Muscle ?? 0) : Vector3.zero;
                item.Rigidbody.linearVelocity = velocity;
                if (body.Grenade != null) item.Rigidbody.angularVelocity = throwing ? body.Grenade.Spin : Vector3.zero;
                if (velocity.sqrMagnitude >= .1f) body.Thrower = thrower;
            }
        }

        private bool FreeSlot(ulong owner, Side slot)
        {
            foreach (var other in bodies.Values)
                if (other.Lease.Owner == owner && other.Lease.Hand == slot) return false;
            return true;
        }

        private bool CanStow(ulong owner, Side slot) =>
            (session.Playing || session.Tracks[owner].Latest.Slot(slot).Capacity != 0) && FreeSlot(owner, slot);

        private static int RequiredCapacity(Interactable item)
        {
            var candidate = item.GetComponent<Storable>();
            return candidate && candidate.enabled && candidate.GetAllowPocket()
                ? (int)candidate.GetPocketSize() + 1 : int.MaxValue;
        }

        private void Drive(Interactable item, Body body, long now)
        {
            var lease = body.Lease;
            var pose = PresencePlugin.Capture(item.transform);
            var interaction = item.Root;
            if (body.Thrower != null && (interaction.IsBeingHeld || !body.Thrower.Active ||
                !body.Thrower.Member.Connected || AtRest(item.Rigidbody))) body.Thrower = null;
            if (interaction.IsBeingHeld)
            {
                Restore(item, body, false);
                lease.HostGrab(session.LocalId, interaction.MainHoldingHand == player.LeftInteractionHand ? Side.Left : Side.Right);
                return;
            }
            if (body.Driven && lease.Owner == 0)
            {
                // A deadline crossed inside Pump. Finish releasing the previous
                // grip and controls before considering another player's request.
                Restore(item,body,false);
                return;
            }
            if (lease.Owner == session.LocalId) lease.Release();
            if (!body.Driven && (!interaction.grabAllowed || !item.grabAllowed || item.Rigidbody.isKinematic)) return;
            if (body.Driven && lease.Owner != 0 && (session.HoldEquipment(lease.Owner,now,lease) ||
                session.HoldRestartLease(lease,now) && Allowed(lease.Owner)))
            {
                body.Velocity = Vector3.zero;
                if (body.Control != null)
                {
                    body.Control.Pressure = 0;
                    body.Control.Latch.Reset();
                    body.Control.Slide.Release();
                }
                return;
            }
            ulong old = lease.Owner;
            int required = 1;
            if (old != 0 && !lease.Stored && session.Tracks.TryGetValue(old, out var wearer) &&
                (lease.Hand == Side.Left ? wearer.Latest.LeftGrip : wearer.Latest.RightGrip).Id == 0)
            {
                required = RequiredCapacity(item);
            }
            var previousHand = lease.Hand;
            var support = body.Support && body.Control != null ? PresencePlugin.Capture(body.Support.transform) : default;
            // A grenade's prefab origin can rest just below the supporting surface.
            // Check reach and visibility at its physical center while it is loose.
            if (old == 0 && body.Grenade != null)
            {
                var center = item.Rigidbody.worldCenterOfMass;
                pose = new TrackedPose(center.x,center.y,center.z,0,0,0,1);
            }
            asking = item;
            lease.Resolve(session.Tracks, now, pose, MayHold == null ? Allowed : (mayHold ??= MayStillHold), clearToAsk ??= ClearToAsk, body.Grenade?.Pulled == true ? null : CanStow, required, support);
            if (old != 0 && lease.Owner == 0 && CampaignStorage.TradeParkEnabled && session.Tracks.TryGetValue(old,out var priorGrip))
                Debug.Log($"[Carry] Released {lease.Id} side={previousHand} age={now-priorGrip.ReceivedAt} allowed={Allowed(old)} right={priorGrip.Latest.RightGrip.Id}/{priorGrip.Latest.RightGrip.Epoch}");
            bool switched = old != 0 && old == lease.Owner && previousHand != lease.Hand &&
                previousHand <= Side.Right && !lease.Stored;
            if (lease.Owner == 0)
            {
                if (body.Driven)
                {
                    // A revoked grip, expired tracking or a displaced pocket is a drop.
                    bool released = previousHand <= Side.Right && old != 0 && Allowed(old) &&
                        session.Tracks.TryGetValue(old, out var track) && now - track.ReceivedAt < 150 &&
                        now - body.LastMove < 150 &&
                        (previousHand == Side.Left ? track.Latest.LeftGrip : track.Latest.RightGrip).Id == 0;
                    Restore(item, body, released, released ? targets[old] : null);
                }
                return;
            }
            body.Thrower = null;
            var remote = session.Tracks[lease.Owner];
            if (body.Control != null &&
                SharedGunInput.ResetAfterGap(body.Control.Latch,body.LastMove,remote.ReceivedAt,switched))
            {
                body.Control.Slide.Release();
                body.Control.Pressure = 0;
                body.Reload = default;
            }
            var frame = remote.Latest;
            // A magazine or muzzle part can rebuild the native compound during a lease.
            // Keep both the physical item and its current grab root reserved for the guest.
            if (body.Locked && body.Locked != interaction) body.Locked.grabAllowed = true;
            body.Locked = interaction;
            interaction.grabAllowed = false;
            item.grabAllowed = false;
            if (!body.Driven || !item.Rigidbody.isKinematic)
            {
                if (item.virtualRigidbody) item.virtualRigidbody.IsKinematic = true;
                else item.Rigidbody.isKinematic = true;
            }
            if (!body.Driven)
            {
                body.Driven = true;
                body.LastPosition = item.transform.position;
                body.LastMove = remote.ReceivedAt;
                body.Velocity = Vector3.zero;
                if (!lease.Stored)
                {
                    var start = lease.Hand == Side.Left ? frame.LeftHand : frame.RightHand;
                    var inverse = Quaternion.Inverse(Rotation(start));
                    body.Offset = inverse * (item.transform.position - Position(start));
                    body.Rotation = inverse * item.transform.rotation;
                    body.HasGripPose = true;
                    if (body.Gun) body.Control = triggers.Start(body.Gun, targets[lease.Owner]);
                }
            }
            if (lease.Stored)
            {
                if (!body.OnBelt)
                {
                    SharedTriggers.Stop(body.Control);
                    body.Control = null;
                    body.Collisions = item.Rigidbody.detectCollisions;
                    item.Rigidbody.detectCollisions = false;
                    body.OnBelt = true;
                    body.Velocity = Vector3.zero;
                }
                var anchor = frame.Hip(lease.Hand);
                var hip = Position(anchor);
                var turn = Quaternion.identity;
                var capacity = frame.Slot(lease.Hand).Capacity;
                if (capacity != 0)
                {
                    var stored = item.GetComponent<Storable>();
                    if (!stored || !stored.enabled || !stored.GetAllowPocket() || (int)stored.GetPocketSize() >= capacity)
                    {
                        lease.Release();
                        Restore(item, body, false);
                        return;
                    }
                    var origin = stored.PocketOrigin;
                    turn = Rotation(anchor) * Quaternion.Inverse(origin.WorldRotation(stored.transform));
                    hip -= turn * (origin.WorldPosition(stored.transform) - item.transform.position);
                    item.Rigidbody.MoveRotation(turn * item.Rigidbody.rotation);
                }
                item.Rigidbody.MovePosition(hip + turn * (item.Rigidbody.position - item.transform.position));
                body.LastPosition = hip;
                body.LastMove = remote.ReceivedAt;
                return;
            }
            var hand = lease.Hand == Side.Left ? frame.LeftHand : frame.RightHand;
            var rotation = Rotation(hand);
            if (body.OnBelt)
            {
                item.Rigidbody.detectCollisions = body.Collisions;
                body.OnBelt = false;
                // Pocket alignment changes the world pose, never the saved hand-relative grip.
                if (!body.HasGripPose)
                {
                    body.Offset = Vector3.zero;
                    body.Rotation = Quaternion.Inverse(rotation) * item.transform.rotation;
                    body.HasGripPose = true;
                }
                if (body.Gun) body.Control = triggers.Start(body.Gun, targets[lease.Owner]);
            }
            AlignGrip(item, body, frame, now-remote.ReceivedAt);
            Vector3 point = Position(hand) + rotation * body.Offset;
            if ((point - body.LastPosition).sqrMagnitude > 1 ||
                Physics.Linecast(body.LastPosition, point, Singleton<AIManager>.I.environmentLayerMask &
                    ~(1 << 11), QueryTriggerInteraction.Ignore))
            {
                if (CampaignTravel.ChainTrial || CampaignStorage.TradeParkEnabled) Debug.Log($"[Carry] Blocked grip {lease.Id} {body.LastPosition} to {point}");
                lease.Release();
                Restore(item, body, false);
                return;
            }
            if (switched)
            {
                // A change of calibrated grip isn't throwing velocity.
                body.Velocity = Vector3.zero;
                body.LastPosition = point;
                body.LastMove = remote.ReceivedAt;
            }
            if (remote.ReceivedAt > body.LastMove)
            {
                body.Velocity = (point - body.LastPosition) * (1000f / (remote.ReceivedAt - body.LastMove));
                body.LastMove = remote.ReceivedAt;
                body.LastPosition = point;
            }
            body.Grenade?.Sample(rotation,remote.ReceivedAt);
            body.Grenade?.Track(frame,lease.Hand,now-remote.ReceivedAt,targets[lease.Owner],player);
            if (body.Control != null)
            {
                var c = body.Control;
                c.Eye = Position(frame.Head);
                var grip = lease.Hand == Side.Left ? frame.LeftGrip : frame.RightGrip;
                long age = now - remote.ReceivedAt;
                c.Received = System.Diagnostics.Stopwatch.GetTimestamp() -
                    age * System.Diagnostics.Stopwatch.Frequency / 1000;
                var muzzle = body.Gun.GetBarrel(0).MuzzleTransform;
                var aim = new Footlong.AI.ArmedComp.FirearmAim
                {
                    present = true, position = muzzle.position, direction = muzzle.forward
                };
                var arms = c.Shooter.Arms;
                arms.armedFirearm = true;
                if (lease.Hand == Side.Left) arms.firearmAimA = aim;
                else arms.firearmAimB = aim;
                c.Shooter.Arms = arms;
                var off = lease.Hand == Side.Left ? frame.RightHand : frame.LeftHand;
                bool squeeze = lease.Hand == Side.Left ? frame.RightSqueeze : frame.LeftSqueeze;
                var localHand = Quaternion.Inverse(rotation * body.Rotation) * (Position(off) - point);
                bool confirmed = SharedGunInput.Confirmed(lease,session.Tracks,now);
                bool valid = confirmed &&
                    grip.Trigger <= 10 && ItemLease.DistanceSquared(frame.Head,off) <= 2.25f &&
                    (!squeeze || Clear(frame.Head,off));
                bool sliding = c.Manual != null ? c.Manual.Work(squeeze, valid, localHand, Time.unscaledDeltaTime) :
                    c.Slide.Pull(body.Auto, squeeze, valid, localHand);
                // A braced pose carries support pressure for detachment. Only the
                // calibrated primary hand can drive the firearm.
                bool primary = frame.Foregrip == 0 ||
                    (lease.Hand == Side.Left ? frame.LeftReference : frame.RightReference).IsValid;
                c.Pressure = SharedGunInput.Pressure(c.Latch,grip,age,confirmed,primary,sliding);
                if (!Clear(frame.Head, PresencePlugin.Capture(muzzle))) c.Pressure = 0;
                c.Manual?.Pull(c.Pressure);
                PeakPressure = Mathf.Max(PeakPressure, c.Peak);
                CreditedShots += c.Credited;
                c.Credited = 0;
            }
            var rb = item.Rigidbody;
            var delta = rotation * body.Rotation * Quaternion.Inverse(item.transform.rotation);
            rb.MovePosition(point + delta * (rb.position - item.transform.position));
            rb.MoveRotation(delta * rb.rotation);
        }

        public void Update(long now, bool scripted)
        {
            UpdateShirts();
            if (guest)
            {
                UpdateStockHold();
                expired.Clear();
                foreach (var pair in views)
                {
                    var view = pair.Value;
                    if (now - view.Seen > (session.Playing && view.State.Owner == 0 ? ForgetMs : 600))
                    {
                        view.Dispose();
                        expired.Add(pair.Key);
                    }
                    else
                    {
                        bool reeling = Reeling(view, now);
                        view.Following = !reeling && !view.Shaded && FollowHand(view, now, scripted);
                        if (!reeling && !view.Following && !view.Shaded)
                        {
                            view.SlideGrip = null;
                            PresencePlugin.Move(view.Root, view.State.Pose, 1 - Mathf.Exp(-Time.unscaledDeltaTime * (now < view.EaseUntil ? 8 : 30)));
                        }
                        if (view.Flash) view.Flash.enabled = now < view.FlashUntil;
                    }
                }
                foreach (uint id in expired) views.Remove(id);
                return;
            }
            RegisterHeld(player.LeftInteractionHand);
            RegisterHeld(player.RightInteractionHand);
            RepeatNotices(now);
            Greet(now);
            gone.Clear();
            int refreshBudget = 16;
            foreach (var pair in bodies)
            {
                var item = pair.Key;
                var body = pair.Value;
                // Hidden here while a guest has the real one.
                if (body.Away && item) continue;
                if (!item || !item.gameObject.activeInHierarchy || !item.Rigidbody || item.IsCompoundBody ||
                    (item.Root.throwable && item.Root.throwable.Storable && item.Root.throwable.Storable.IsInStorage))
                {
                    if (body.Lease.Owner != 0 && body.Lease.Owner != session.LocalId)
                        Debug.LogWarning($"[Carry] Lost driven item id={body.Lease.Id} hand={body.Lease.Hand} " +
                            (item ? $"active={item.gameObject.activeInHierarchy} physics={(bool)item.Rigidbody} compound={item.IsCompoundBody} parent={(item.transform.parent ? item.transform.parent.name : "none")} " +
                                $"stored={(item.Root.throwable && item.Root.throwable.Storable && item.Root.throwable.Storable.IsInStorage)}" : "destroyed"));
                    if (!item && (body.Grenade != null || body.Fragile)) NotifyConsumed(body.Lease.Id,body.Fragile);
                    body.Thrower = null;
                    Restore(item, body, false);
                    if (body.Generated && item)
                    {
                        if (!body.Suspended) body.Lease.Invalidate();
                        body.Suspended = true;
                    }
                    else gone.Add(item);
                    continue;
                }
                bool resumed = body.Suspended;
                body.Suspended = false;
                var lease = body.Lease;
                var oldOwner = lease.Owner;
                var oldHand = lease.Hand;
                Drive(item, body, now);
                if (oldOwner == 0 && lease.Owner != 0 && AcceptPickup != null && !AcceptPickup(item))
                {
                    lease.Release();
                    Restore(item, body, false);
                    continue;
                }
                if (session.CampaignEnabled && !session.Sandbox && lease.Owner != 0 && lease.Owner != session.LocalId &&
                    !lease.Stored && (oldOwner != lease.Owner || oldHand > Side.Right))
                    OrderCredit.TrackGuest(lease.Owner,EventTracker.EventType.Grab, item);
                if (body.Capsule && TryUseCapsule(item, body, now))
                {
                    OrderCredit.TrackGuest(lease.Owner,EventTracker.EventType.UsePowerup, body.Capsule, items[body.Content]);
                    continue;
                }
                bool changed = resumed || oldOwner != lease.Owner || oldHand != lease.Hand || body.Snapshot.Epoch != lease.Epoch;
                if (!changed && now < nextSend) continue;
                if (session.Playing && !changed && lease.Owner == 0 && item.Rigidbody.IsSleeping())
                {
                    if (now < body.Refresh || refreshBudget == 0) continue;
                    refreshBudget--;
                    body.Refresh = NextRest(body, now);
                }
                else body.Rests = 0;
                var visibleMagazine = body.Gun ? null : item.GetComponent<Magazine>();
                uint magazine = 0, rounds = 0;
                TrackedPose magazinePose = default;
                ChamberState chamber = ChamberState.None;
                TrackedPose muzzle = default;
                if (body.Gun)
                {
                    var well = body.Gun.GetMagazineWell(0);
                    if (!well || !body.Inserted || well.CurrentMagazine != body.Inserted)
                    {
                        body.Inserted = null;
                        body.InsertedId = 0;
                    }
                    if (well && well.CurrentMagazine &&
                        well.CurrentMagazine.TryGetComponent<SerializableObjectRoot>(out var root) &&
                        items.TryGetId(root.ItemDef.GetAsset(), out magazine))
                    {
                        visibleMagazine = well.CurrentMagazine;
                        rounds = (uint)well.CurrentMagazine.RoundCount();
                        magazinePose = PresencePlugin.Capture(well.CurrentMagazine.transform);
                    }
                    var barrel = body.Gun.GetBarrel(0);
                    muzzle = PresencePlugin.Capture(barrel.MuzzleTransform);
                    chamber = Chambered(body.Gun);
                }
                var stock = default(ItemState.Offer);
                var carton = body.Stock ? body.Stock : body.Parcel;
                if (carton)
                {
                    if (!carton.Contents || !items.TryGetId(carton.Contents,out uint product)) continue;
                    stock = new ItemState.Offer(product,carton.ContentsQuantity,body.Stock ? carton.PriceWithDiscount : 0,!body.Stock);
                }
                var parts = body.Gun ? fittings.Snapshot(items, item.transform, body.Snapshot.Parts, body.Mounted, body.Installed) : null;
                var displays = CaptureDisplays(item.transform, body.Gun, visibleMagazine, parts?.Length ?? 0);
                body.Snapshot = Last = new ItemState(lease.Id, body.Content, lease.Epoch, ++body.Sequence, lease.Owner,
                    lease.Hand, PresencePlugin.Capture(item.transform), chamber,
                    body.Shots, muzzle, magazine, rounds, magazinePose,
                    parts, magazine == 0 ? 0 : body.InsertedId,
                    body.Gun ? (byte)Mathf.RoundToInt(255 * (body.Auto ? Mathf.Clamp01(body.Auto.GetCyclicBolt(0)?.PosNrm ?? 0) : body.Control?.Manual?.Shown ?? ManualGun.Progress(body.Gun))) : (byte)0,stock,displays,body.Grenade?.State ?? 0,body.Grenade?.Progress ?? 0);
                session.PublishItem(Last);
                if (session.Playing) told[lease.Id] = now;
            }
            foreach (var item in gone) bodies.Remove(item);
            foreach (var item in consumed) Consume(item);
            consumed.Clear();
            DetachAccessories(now);
            ReloadHeldGuns(now);
            ShareBags(now);
            if (now < nextSend) return;
            TellGone(now);
            nextSend = now + 50;
        }

        private readonly List<(uint Id,int Remaining,bool Shattered)> notices = new List<(uint,int,bool)>();
        private long resendAt;

        private void NotifyConsumed(uint id, bool shattered = false)
        {
            if (session.PublishConsumed(id,shattered)) notices.Add((id,3,shattered));
        }

        private void RepeatNotices(long now)
        {
            if (notices.Count == 0 || now < resendAt) return;
            resendAt = now + 100;
            for (int i = notices.Count-1; i >= 0; --i)
            {
                var notice = notices[i];
                if (!session.PublishConsumed(notice.Id,notice.Shattered) || --notice.Remaining == 0) notices.RemoveAt(i);
                else notices[i] = notice;
            }
        }

        internal bool Retired(uint id) => insertedIds.Contains(id);

        private readonly HashSet<uint> insertedIds = new HashSet<uint>();
        private bool waitLeft, waitRight;

        internal void RetireCard(uint id, uint content)
        {
            if (!views.TryGetValue(id, out var view) || view.State.Content == content) RetireLoose(id);
        }

        internal CombatItems Catalog => items;
        internal uint LooseId(Interactable item) => item && bodies.TryGetValue(item, out var body) ? body.Lease.Id : 0;

        private void RetireLoose(uint id)
        {
            if (id == 0 || !insertedIds.Add(id)) return;
            // The hand that held an opened box closes on what was inside.
            if (left.Id == id && !Opened(id)) waitLeft = true;
            if (right.Id == id && !Opened(id)) waitRight = true;
            if (!views.TryGetValue(id,out var loose)) return;
            loose.Dispose();
            views.Remove(id);
        }

        private void Receive(ItemState state, long now)
        {
            if (insertedIds.Contains(state.Id)) return;
            RetireLoose(state.InsertedId);
            for (int i=0; i<state.PartCount; i++) RetireLoose(state.Parts[i].LooseId);
            if (!views.TryGetValue(state.Id, out var view))
            {
                if (views.Count >= Limit || !items.TryGetValue(state.Content, out var item)) return;
                bool loose = state.Chamber == ChamberState.None;
                if (!loose && !item.HasProperty<ItemFirearmDef>()) return;
                bool accessory = loose && !session.CampaignEnabled && !item.HasProperty<ItemRoundContainerDef>() &&
                    !item.HasProperty<ItemMeleeWeaponDef>() && !item.HasProperty<ItemMoneyDef>();
                if (accessory && !item.HasProperty<ItemStorableDef>() && !item.name.StartsWith("Grenade_",StringComparison.Ordinal)) return;
                var asset = item.Prefab.GetHandle();
                if (accessory && (!asset.Object || (!asset.Object.GetComponent<Attachment>() && !asset.Object.GetComponent<HandGrenade>())))
                {
                    asset.Release();
                    return;
                }
                view = new View { Asset = asset, Root = new GameObject("Shared " + item.name).transform };
                view.Handle = Handle(view.Asset.Object);
                if (view.Handle)
                {
                    view.Support = SupportPoint(view.Asset.Object, view.Handle);
                    view.Fore = Foregrips(view.Asset.Object, view.Handle);
                }
                view.Grenade = GrenadeGrip.For(asset.Object);
                var copies = state.Chamber == ChamberState.None && view.Grenade == null ? null : new Dictionary<Renderer,Renderer>();
                if (state.Stock.Product != 0)
                {
                    if (!session.CampaignEnabled || session.Sandbox || !items.TryGetValue(state.Stock.Product,out var product) ||
                        !asset.Object.GetComponent<StoreBox>() || !product.HasProperty<ItemSellableDef>())
                    {
                        view.Dispose();
                        return;
                    }
                    view.Box = new BoxDisplay(view.Root,asset.Object,product,state.Stock);
                }
                else if (EnemyView.AddRigidMeshes(view.Asset.Object.transform, view.Root, copies: copies, shownOnly: true) == 0)
                {
                    Object.Destroy(view.Root.gameObject);
                    view.Asset.Release();
                    return;
                }
                view.Grenade?.Bind(view.Root,copies);
                if ((session.Playing || RealInHub) && !session.Sandbox && (Wide || state.Stock.Product == 0 && !item.HasProperty<ItemMoneyDef>()))
                {
                    var target = view;
                    if (Wide && asset.Object.TryGetComponent<Throwable>(out var grip) && grip.multiGrabProfile) view.Stack = grip.multiGrabProfile.idHash;
                    FarGrab.Add(view.Root,asset.Object,view.Box?.shape.gameObject,player,() => FarPull != null && target.State.Owner == 0,
                        side => FarPull?.Invoke(target.State.Id,target.State.Epoch,side));
                }
                if (state.Chamber != ChamberState.None &&
                    view.Asset.Object.TryGetComponent<FirearmBase>(out var gun) &&
                    AccessTools.Field(typeof(FirearmBase), "audio_shot")?.GetValue(gun) is
                        ExternalReference<AudioProfileGunShot> sound && sound.TryGetAsset(out view.Sound))
                    view.Sound.LoadSampleData();
                if (copies != null && view.Asset.Object.TryGetComponent<SelfLoadingFirearm>(out var firearm))
                {
                    var bolt = firearm.GetCyclicBolt(0);
                    var slide = bolt?.AnimTransform.Transform;
                    if (slide)
                    {
                        view.Slide = new GameObject("Slide").transform;
                        view.Slide.SetParent(view.Root,false);
                        view.Stroke = bolt.CycleLengthMeters;
                        view.SlideHandles = SharedSlide.Handles(firearm);
                        view.SlideOrigin = firearm.transform.InverseTransformPoint(slide.position);
                        foreach (var pair in copies)
                            if (pair.Key.transform.IsChildOf(slide)) pair.Value.transform.SetParent(view.Slide,true);
                    }
                }
                else if (copies != null && view.Asset.Object.TryGetComponent<FirearmBase>(out var manual) &&
                    ManualGun.Supports(manual)) BindAction(view,manual,copies);
                PresencePlugin.Move(view.Root, state.Pose, 1);
                views.Add(state.Id, view);
                if (state.Owner == session.LocalId && view.Asset.Object.GetComponent<Attachment>())
                {
                    if (state.Hand == Side.Left && left.Id == 0 && contactLeft.Mount?.Id == state.Content)
                    {
                        contactLeft = default;
                        left = new Grip(state.Id,state.Epoch);
                    }
                    if (state.Hand == Side.Right && right.Id == 0 && contactRight.Mount?.Id == state.Content)
                    {
                        contactRight = default;
                        right = new Grip(state.Id,state.Epoch);
                    }
                }
                if (session.Playing && state.Owner == session.LocalId && !DeferReturnedGun(view,state,now))
                {
                    if (state.Hand == Side.Left && left.Id == 0) left = new Grip(state.Id, state.Epoch);
                    if (state.Hand == Side.Right && right.Id == 0) right = new Grip(state.Id, state.Epoch);
                }
            }
            else if (view.State.Content != state.Content || view.State.Stock.Product != state.Stock.Product ||
                view.State.Stock.Quantity != state.Stock.Quantity || unchecked((int)(state.Sequence - view.State.Sequence)) <= 0)
                return;
            if (view.Box != null && state.Stock.Sold) view.Box.Sell();
            else if (view.Box != null && state.Stock.Price != view.State.Stock.Price) view.Box.SetPrice(state.Stock.Price);
            if (view.Slide && view.Swing != default)
                view.Slide.localRotation = Quaternion.AngleAxis(view.Stroke * state.Bolt / 255f, view.Swing);
            else if (view.Slide) view.Slide.localPosition = Vector3.back * (view.Stroke * state.Bolt / 255f);
            view.Grenade?.Show(state.Grenade,state.CapProgress);
            RenderAttachments(view, state);
            RenderDisplays(view, state);
            if (state.Magazine != view.State.Magazine)
            {
                if (view.Magazine) Object.Destroy(view.Magazine.gameObject);
                view.Magazine = null;
                view.MagazineAsset?.Release();
                view.MagazineAsset = null;
                if (state.Magazine != 0 && items.TryGetValue(state.Magazine, out var mag) &&
                    mag.HasProperty<ItemRoundContainerDef>())
                {
                    view.MagazineAsset = mag.Prefab.GetHandle();
                    view.Magazine = new GameObject("Inserted magazine").transform;
                    view.Magazine.SetParent(view.Root, false);
                    EnemyView.AddRigidMeshes(view.MagazineAsset.Object.transform, view.Magazine);
                }
            }
            if (view.Magazine)
            {
                var inverse = Quaternion.Inverse(Rotation(state.Pose));
                view.Magazine.localPosition = inverse * (Position(state.MagazinePose) - Position(state.Pose));
                view.Magazine.localRotation = inverse * Rotation(state.MagazinePose);
            }
            if (state.Chamber != ChamberState.None && view.State.Id != 0 &&
                unchecked((int)(state.Shots - view.State.Shots)) > 0)
            {
                if (!view.Flash)
                {
                    view.Flash = new GameObject("Shared muzzle flash").AddComponent<Light>();
                    view.Flash.transform.SetParent(view.Root, false);
                    view.Flash.color = new Color(1, .62f, .18f);
                    view.Flash.intensity = 5;
                    view.Flash.range = 2;
                }
                PresencePlugin.Move(view.Root, state.Pose, 1);
                view.Flash.transform.position = Position(state.Muzzle);
                if (view.Sound && Singleton<global::Audio>.I)
                    Singleton<global::Audio>.I.PlaySound(view.Sound.Shots, new SoundParamsGunshot
                        { Transform = view.Flash.transform, Intensity = 1, OcclusionGroup = AudioOcclusionGroup.Far });
                Flashes++;
                view.FlashUntil = now + 65;
            }
            CheckReturnedView(state);
            view.State = Last = state;
            view.Seen = now;
            Harden(view);
        }

        private Grip Select(PoseFrame frame, TrackedPose hand, bool pressed, Grip current, Grip other, bool allowStock)
        {
            if (!pressed) return default;
            if (current.Id != 0)
            {
                if (views.TryGetValue(current.Id, out var existing) && existing.State.Epoch == current.Epoch &&
                    (allowStock || !existing.State.Stock.ForSale) &&
                    (existing.State.Owner == 0 || existing.State.Owner == session.LocalId)) return current;
                return default;
            }
            float best = .25f * .25f;
            Grip result = default;
            foreach (var view in views.Values)
            {
                var state = view.State;
                if (view.Shaded || !allowStock && state.Stock.ForSale || Unwrapping(state.Content)) continue;
                bool stored = state.Owner == session.LocalId && state.Hand >= Side.LeftHip;
                // A box pulled off the shelf, or a gift an NPC looks at, is leased to this hand already.
                bool pulled = Wide && state.Owner == session.LocalId;
                if ((state.Owner != 0 && !stored && !pulled) || state.Id == other.Id) continue;
                var target = stored && frame.Slot(state.Hand).Capacity != 0 ? frame.Hip(state.Hand) : state.Pose;
                float distance = pulled ? 0 : ItemLease.DistanceSquared(hand, target);
                if (distance > best) continue;
                best = distance;
                result = new Grip(state.Id, state.Epoch);
            }
            return result;
        }

        // Keep the first contact until release. A supporting palm must never turn
        // into a slide pull, a loose pickup or a grip on a different firearm.
        private struct Contact
        {
            public Grip Main;
            public bool Support;
            public byte Fore;
            public MountedVisual Mount;
            public bool Active => Main.Id != 0;
            public bool Matches(Grip main) => Active && Main.Id == main.Id && Main.Epoch == main.Epoch;
        }
        private Contact contactLeft, contactRight;

        internal static GrabPoint SupportPoint(GameObject root, GrabPoint main)
        {
            foreach (var grip in root.GetComponentsInChildren<PistolGrip>(true))
            {
                // The game's public OffHandGrip getter returns mainGrip.
                if (grip.MainGrip == main && AccessTools.Field(typeof(PistolGrip),"offHandGrip")?.GetValue(grip)
                    is GrabPoint support && support && support != main && support.mainPose)
                    return support;
            }
            return null;
        }

        private Contact ContactAt(TrackedPose off, Grip main, Side mainSide)
        {
            if (!off.IsValid || main.Id == 0 || !views.TryGetValue(main.Id, out var view) ||
                view.State.Owner != session.LocalId || view.State.Epoch != main.Epoch ||
                view.State.Hand != mainSide) return default;
            var position = Position(off);
            if (view.Grenade != null && view.Grenade.Near(view.Root,position,view.State.Grenade))
                return new Contact { Main = main };
            float slide = view.Slide ? (position-view.Slide.TransformPoint(view.SlideOrigin)).sqrMagnitude
                : float.PositiveInfinity;
            if (view.Manual && slide <= .07f*.07f) return new Contact { Main = main };
            if (view.Fore != null || view.Mounted.Count > 0)
            {
                float nearest = .12f*.12f;
                byte slot = 0;
                MountedVisual mount = null;
                for (int i = 0; i < view.Mounted.Count; i++)
                {
                    var part = view.Mounted[i];
                    if (!part.Fore || !part.Root) continue;
                    float distance = (position-MountedAnchor(part)).sqrMagnitude;
                    if (distance >= nearest || (!part.Aimable && (distance > .075f*.075f || slide < distance))) continue;
                    nearest = distance;
                    slot = (byte)(MountedStart+i);
                    mount = part;
                }
                var local = view.Root.InverseTransformPoint(position);
                var template = view.Asset.Object.transform;
                for (int i = 0; view.Fore != null && i < view.Fore.Length; i++)
                {
                    var point = view.Fore[i];
                    if (!point) continue;
                    float distance = (local-template.InverseTransformPoint(point.transform.position)).sqrMagnitude;
                    if (distance >= nearest) continue;
                    nearest = distance;
                    slot = (byte)(i+1);
                    mount = null;
                }
                if (slot != 0) return new Contact { Main = main, Fore = slot, Mount = mount };
            }
            if (view.Support)
            {
                var template = view.Asset.Object.transform;
                var local = view.Root.InverseTransformPoint(position);
                var grip = template.InverseTransformPoint(view.Support.transform.position);
                float distance = (local-grip).sqrMagnitude;
                if (distance <= .105f*.105f)
                {
                    float nearest = float.PositiveInfinity;
                    if (view.Slide)
                        foreach (var point in view.SlideHandles)
                        {
                            var handle = template.InverseTransformPoint(point.transform.position) + view.Slide.localPosition;
                            nearest = Mathf.Min(nearest, (local-handle).sqrMagnitude);
                        }
                    if (distance < nearest)
                        return new Contact { Main = main, Support = true };
                }
            }
            return slide <= .16f*.16f ? new Contact { Main = main } : default;
        }

        private void Promote(ref Contact contact, ref Grip receiving, Grip main, Side primary, TrackedPose hand)
        {
            if (!contact.Support || !contact.Matches(main) || !views.TryGetValue(main.Id, out var view) ||
                !view.Support || !view.Following || view.State.Owner != session.LocalId ||
                view.State.Hand != primary || view.State.Epoch != main.Epoch) return;
            var anchor = view.Asset.Object.transform.InverseTransformPoint(view.Support.transform.position);
            if ((view.Root.InverseTransformPoint(Position(hand))-anchor).sqrMagnitude > .16f*.16f) return;
            receiving = new Grip(main.Id, main.Epoch);
            contact = default;
        }

        private byte CapInput(Contact contact, Grip main, InteractionHand off, byte? scripted)
        {
            if (!contact.Matches(main) || !views.TryGetValue(main.Id,out var view) ||
                view.State.Grenade != 8 || view.Grenade?.Cap == null) return 0;
            if (scripted.HasValue) return scripted.Value;
            var input = Singleton<Footlong.Input>.I;
            if (!input || !off || off.IsHoldingSomething) return 0;
            bool primary = input.GetButton(Footlong.Input.XRKeyCode.Primary,off.xrHand);
            bool secondary = input.GetButton(Footlong.Input.XRKeyCode.Secondary,off.xrHand);
            return primary == secondary ? (byte)0 : primary ? (byte)1 : (byte)2;
        }

        public PoseFrame Request(PoseFrame p, bool gripLeft, bool gripRight, byte leftTrigger = 0, byte rightTrigger = 0, byte? scriptedCap = null, long? liveNow = null)
        {
            waitLeft &= gripLeft;
            waitRight &= gripRight;
            if (gripLeft && !gripRight && !waitLeft && p.LeftGun.Item == 0 && p.RightGun.Item == 0)
                Promote(ref contactLeft, ref left, right, Side.Right, p.LeftHand);
            if (gripRight && !gripLeft && !waitRight && p.LeftGun.Item == 0 && p.RightGun.Item == 0)
                Promote(ref contactRight, ref right, left, Side.Left, p.RightHand);
            if (!gripLeft || waitLeft) contactLeft = default;
            else if (!contactLeft.Active && left.Id == 0) contactLeft = ContactAt(p.LeftHand,right,Side.Right);
            if (!gripRight || waitRight) contactRight = default;
            else if (!contactRight.Active && right.Id == 0) contactRight = ContactAt(p.RightHand,left,Side.Left);
            bool leftStock = !session.WatchingMenuBoard ||
                session.AllowsStockGrip(Side.Left,player.LeftInteractionHand.GripInput,liveNow);
            bool rightStock = !session.WatchingMenuBoard ||
                session.AllowsStockGrip(Side.Right,player.RightInteractionHand.GripInput,liveNow);
            left = Select(p, p.LeftHand, gripLeft && !waitLeft && !contactLeft.Active, left, right, leftStock);
            right = Select(p, p.RightHand, gripRight && !waitRight && !contactRight.Active, right, left, rightStock);
            var leftRef = Reference(left, player.LeftInteractionHand);
            var rightRef = Reference(right, player.RightInteractionHand);
            bool braceLeft = CurrentMount(contactLeft) && rightRef.IsValid && contactLeft.Fore != 0 && contactLeft.Matches(right) && p.LeftGun.Item == 0;
            bool braceRight = CurrentMount(contactRight) && leftRef.IsValid && contactRight.Fore != 0 && contactRight.Matches(left) && p.RightGun.Item == 0;
            byte capButton = p.LeftGun.Item != 0 || p.RightGun.Item != 0 ? (byte)0 :
                right.Id != 0 ? CapInput(contactLeft,right,player.LeftInteractionHand,scriptedCap) :
                CapInput(contactRight,left,player.RightInteractionHand,scriptedCap);
            return requested = new PoseFrame(p.Sequence, p.TimeMilliseconds, p.Head, p.LeftHand, p.RightHand,
                p.LeftGun, p.RightGun, braceLeft ? right.WithTrigger(contactLeft.Mount != null ? leftTrigger : (byte)0) : left.WithTrigger(leftTrigger),
                braceRight ? left.WithTrigger(contactRight.Mount != null ? rightTrigger : (byte)0) : right.WithTrigger(rightTrigger), p.LeftSlot, p.RightSlot, p.Pockets,
                contactLeft.Fore == 0 && contactLeft.Matches(right) && !contactLeft.Support && p.LeftGun.Item == 0,
                contactRight.Fore == 0 && contactRight.Matches(left) && !contactRight.Support && p.RightGun.Item == 0,
                leftRef, rightRef, braceLeft ? contactLeft.Fore : braceRight ? contactRight.Fore : (byte)0,capButton:capButton);
        }

        public void Dispose()
        {
            PutBack(0);
            PutBack(1);
            if (muscleHost == this) muscleHost = null;
            muscleHooks?.UnpatchSelf();
            PortGameEvents.Shot -= OnShot;
            session.SharedGraceExpired -= ReleaseExpired;
            session.ItemReceived -= Receive;
            session.ItemVanished -= Vanish;
            session.ItemConsumed -= RetireLoose;
            session.ItemShattered -= Shatter;
            session.EffectsChanged -= ApplyEffects;
            session.SlowdownChanged -= MirrorSlowdown;
            if (guest && player) MirrorSlowdown(1);
            ClearMirroredEffects();
            foreach (var pair in bodies) Restore(pair.Key, pair.Value, false);
            foreach (var view in views.Values)
            {
                view.Dispose();
            }
            views.Clear();
            if (hands) hands.Dispose();
            triggers?.Dispose();
            bodies.Clear();
        }
    }
}
