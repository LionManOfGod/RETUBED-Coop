using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed class AvatarSource
    {
        private static readonly System.Reflection.FieldInfo Proxy = AccessTools.Field(typeof(Pocket), "proxyRenderer");
        private static readonly System.Reflection.FieldInfo WornPrefab = AccessTools.Field(typeof(WearableSlot), "wearingPrefabInst");
        private readonly Appearance look = new Appearance();
        private readonly CombatItems catalog;
        private readonly Player player;
        private readonly WearableSlot[] slots;
        private readonly HashSet<Pocket> pockets = new HashSet<Pocket>();
        private long gearAt, handsAt;

        public AvatarSource(Player player, CombatItems catalog)
        {
            this.player = player;
            this.catalog = catalog;
            var w = player.wearableSlots;
            slots = new[] { w.head, w.face, w.chest, w.belt, w.backpack, w.ears, w.outfit, w.gloveLeft, w.gloveRight };
            PlayerView.CacheMirror();
        }

        private static TrackedPose Pose(Vector3 p, Quaternion q) =>
            new TrackedPose(p.x,p.y,p.z,q.x,q.y,q.z,q.w);

        private readonly List<AttachmentMount> mounts = new List<AttachmentMount>();
        private readonly HashSet<Transform> visited = new HashSet<Transform>();

        private void Fittings(Transform source, Vector3 origin, Quaternion rotation, uint parent, uint parentId)
        {
            visited.Clear();
            var inv = Quaternion.Inverse(rotation);
            void Add(Component c)
            {
                if (!c || look.FittingCount >= Appearance.MaxFittings ||
                    !c.TryGetComponent<SerializableObjectRoot>(out var root) || !visited.Add(root.transform)) return;
                var def = root.ItemDef.GetAsset();
                if (!def || !catalog.TryGetId(def, out var id)) return;
                var p = inv * (root.transform.position - origin);
                if (p.sqrMagnitude > 4) return;
                look.Fittings[look.FittingCount++] = new Appearance.Fitting {
                    Parent = parent, ParentId = parentId, Item = id,
                    Pose = Pose(p, inv * root.transform.rotation)
                };
                if (c is Attachment part)
                    foreach (var sub in part.SubMounts)
                        if (sub) foreach (var child in sub.MountedAttachments) Add(child);
            }
            if (source.TryGetComponent<FirearmBase>(out var gun))
                foreach (var well in gun.GetMagazineWells())
                    if (well) Add(well.CurrentMagazine);
            source.GetComponentsInChildren(true, mounts);
            foreach (var mount in mounts)
                foreach (var part in mount.MountedAttachments) Add(part);
        }

        private void Gear()
        {
            float height = player.Head.position.y - player.Playspace.position.y;
            look.Height = height < .3f ? 1.65f : Mathf.Min(height,3f);
            var inv = Quaternion.Inverse(Quaternion.Euler(0, player.Head.eulerAngles.y, 0));
            System.Array.Clear(look.Gear, 0, look.Gear.Length);
            look.Count = 0;
            look.FittingCount = 0;
            void Held(InteractionHand hand, uint side)
            {
                var gun = HeldGunView.Held(hand);
                if (gun && gun.itemDef && catalog.TryGetId(gun.itemDef, out var id))
                    Fittings(gun.transform, gun.transform.position, gun.transform.rotation, Appearance.Capacity+side, id);
            }
            Held(player.LeftInteractionHand, 0);
            Held(player.RightInteractionHand, 1);
            pockets.Clear();
            foreach (var pocket in player.pockets.AllPockets()) if (pocket) pockets.Add(pocket);
            for (int i = 0; i < slots.Length; i++)
            {
                var worn = slots[i] ? slots[i].Worn : null;
                look.Worn[i] = 0;
                if (!worn || !worn.Def || !worn.Def.Item) continue;
                catalog.TryGetId(worn.Def.Item, out look.Worn[i]);
                var gear = (GameObject)WornPrefab.GetValue(slots[i]);
                if (!gear) gear = slots[i].Storage.storableRoot;
                if (gear && i >= 2 && i <= 4)
                {
                    var t = gear.transform;
                    var offset = inv*(t.position - player.Head.position);
                    if (offset.sqrMagnitude <= 9) look.Gear[i-2] = Pose(offset, inv*t.rotation);
                }
                if (gear) foreach (var pocket in gear.GetComponentsInChildren<Pocket>(true))
                    if (pocket) pockets.Add(pocket);
            }
            // A single glove slot dresses both hands in the native GloveSwitcher.
            if (look.Worn[7] == 0) look.Worn[7] = look.Worn[8];
            if (look.Worn[8] == 0) look.Worn[8] = look.Worn[7];
            foreach (var pocket in pockets)
            {
                if (look.Count == Appearance.Capacity) break;
                if (pocket.virtualPocket && !pocket.virtualPocketSource) continue;
                var stored = pocket.GetMainStored();
                if (!stored || !stored.Def || !stored.Def.Item) continue;
                var proxy = (GameObject)Proxy.GetValue(pocket);
                if (!proxy) continue;
                var t = proxy.transform;
                var offset = inv * (t.position - player.Head.position);
                float scale = Mathf.Abs(t.lossyScale.x);
                if (offset.sqrMagnitude > 9 || !(scale > 0 && scale <= 3)) continue;
                if (!catalog.TryGetId(stored.Def.Item, out look.Items[look.Count])) continue;
                look.Mounts[look.Count] = Pose(offset, inv*t.rotation);
                var origin = stored.PocketOrigin;
                Fittings(stored.transform, origin.WorldPosition(stored.transform), origin.WorldRotation(stored.transform),
                    (uint)look.Count, look.Items[look.Count]);
                look.Scale[look.Count++] = scale;
            }
        }

        private void Hand(PoseSession session, InteractionHand hand, int side)
        {
            var gloves = hand.animator.WearingGloves;
            if (!gloves) return;
            var bones = gloves.GetBones(hand.xrHand);
            if (bones == null || bones.Length != Appearance.Fingers) return;
            var anchor = hand.ControllerRefTransform();
            var root = gloves.GetRoot(hand.xrHand).transform;
            var inv = Quaternion.Inverse(anchor.rotation);
            var values = look.Hands[side];
            values[0] = Pose(inv * (root.position - anchor.position), inv * root.rotation);
            for (int i = 0; i < bones.Length; i++)
                values[i+1] = bones[i] && bones[i] != root ? Pose(bones[i].localPosition, bones[i].localRotation) :
                    Pose(Vector3.zero, Quaternion.identity);
            session.PublishLook(look, side+1);
        }

        private Pocket trialPocket;
        private Interactable drawnTrial;
        // Desktop hands lack tracking. Translate the captured root and muzzle together
        // into the simulated hand frame without disturbing the physical magazine joint.
        public HeldGun TrialPose(FirearmBase gun, TrackedPose hand, TrackedPose head)
        {
            if (!gun) return default;
            var captured = HeldGunView.Capture(catalog, gun, PresencePlugin.Capture(gun.transform));
            if (captured.Item == 0) return default;
            var r = captured.Root;
            TrackedPose Move(TrackedPose p) => new TrackedPose(hand.X + (p.X-r.X), hand.Y + (p.Y-r.Y),
                hand.Z + (p.Z-r.Z), p.Qx, p.Qy, p.Qz, p.Qw);
            var trial = new HeldGun(captured.Item, Move(r), Move(captured.Muzzle));
            return trial.ValidFor(head) ? trial : default;
        }

        public int DrawFrames { get; private set; }
        public void CheckDraw(HeldGun gun)
        {
            if (!drawnTrial) return;
            if (gun.Item == 0) throw new System.Exception("Trial pistol lost desktop grip or outside reach.");
            if (look.Count != 0 || look.FittingCount != 1 ||
                look.Fittings[0].Parent != Appearance.Capacity+1 || look.Fittings[0].ParentId != gun.Item) return;
            DrawFrames++;
        }

        public void CleanupTrial()
        {
            if (!drawnTrial) return;
            var hand = player.RightInteractionHand;
            var collider = hand.collider;
            try
            {
                hand.collider = null;
                if (hand.HoldingInteractable)
                {
                    hand.HoldingInteractable.disableHandlingAudio.Set(20);
                    hand.HoldingInteractable.ForceDrop();
                }
            }
            finally { hand.collider = collider; }
            var well = drawnTrial.GetComponent<FirearmBase>().GetMagazineWell(0);
            var magazine = well.CurrentMagazine;
            if (magazine)
            {
                well.RemoveMagazine(false, false, false);
                Object.Destroy(magazine.gameObject);
            }
            Object.Destroy(drawnTrial.gameObject);
            drawnTrial = null;
        }
        public void DrawTrial()
        {
            if (!trialPocket) return;
            var stored = trialPocket.GetMainStored();
            if (!stored) throw new System.Exception("Trial holster is empty.");
            trialPocket.Remove(stored);
            trialPocket = null;
            var grip = drawnTrial = stored.GetComponent<Interactable>();
            // The desktop test rig has no velocity samples for native grab audio.
            grip.disableHandlingAudio.Set(20);
            player.RightInteractionHand.ForceGrab(grip);
            player.RightInteractionHand.doNotDrop.Set(20);
            Debug.Log("[Look] Draw grip " + HeldGunView.Held(player.RightInteractionHand));
            Debug.Log("[Look] Removed pistol from native holster.");
        }

        public void DressTrial(bool guest)
        {
            Storable Spawn(string name) => Items.SpawnItem(catalog.TrialItem("extref://footlong.base/" + name),
                player.Head.position + Vector3.up, Quaternion.identity).GetComponent<Storable>();
            if (!slots[0].Occupied) slots[0].Store(Spawn(guest ? "SosigHeadwear_HardHat" : "SosigHeadwear_LightHelmet"), false);
            if (!slots[3].Occupied) slots[3].Store(Spawn("Item/Belt_Tac_Rookie"), false);
            if (guest)
            {
                if (slots[6].Occupied) slots[6].Remove(slots[6].GetMainStored());
                slots[6].Store(Spawn("Outfit Security"), false);
            }
            if (guest && !slots[7].Occupied) slots[7].Store(Spawn("Item/Gloves_Camo_1"), false);
            Gear();
            var gun = Spawn("M1911A1");
            var well = gun.GetComponent<FirearmBase>().GetMagazineWell(0);
            var magDef = ContentLoadManager.GetAssetsOfType<ItemDef>().First(d =>
                d.TryGetProperty<ItemRoundContainerDef>(out var container) && well.CompatibleType(container.Type));
            var mag = Items.SpawnItem(magDef, gun.transform.position, gun.transform.rotation).GetComponent<Magazine>();
            if (!well.TryInsertMagazine(mag, 1f, true)) throw new System.Exception("Trial magazine failed to seat.");
            trialPocket = pockets.First(p => p.name.Contains("Holster") && p.CanStore(gun));
            trialPocket.Store(gun, false);
            Debug.Log($"[Look] Trial hat={slots[0].Worn} belt={slots[3].Worn} handgun={trialPocket} slots={pockets.Count} height={look.Height}");
        }

        public void Publish(PoseSession session, long now)
        {
            if (now >= gearAt)
            {
                gearAt = now + 100;
                Gear();
                session.PublishLook(look, 0);
            }
            if (now < handsAt) return;
            handsAt = now + 60;
            Hand(session, player.LeftInteractionHand, 0);
            Hand(session, player.RightInteractionHand, 1);
        }
    }
}
