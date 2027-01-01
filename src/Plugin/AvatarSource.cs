using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        private static readonly System.Reflection.FieldInfo Proxy = AccessTools.Field(typeof(Pocket), "proxyRenderer");
        private static readonly System.Reflection.FieldInfo WornPrefab = AccessTools.Field(typeof(WearableSlot), "wearingPrefabInst");
        private readonly Appearance look = new Appearance();
        internal Appearance Look => look;
        private readonly CombatItems catalog;
        private readonly Player player;
        private readonly WearableSlot[] slots;
        private readonly HashSet<Pocket> pockets = new HashSet<Pocket>();
        private long gearAt, handsAt;
        // Fingers that keep their grip are sent less often.
        private readonly Pace[] handPaces = { new Pace(Appearance.Fingers + 2), new Pace(Appearance.Fingers + 2) };
        private readonly TrackedPose[] handPlaces = new TrackedPose[Appearance.Fingers + 2];
        private Pocket leftHolster, rightHolster;
        private readonly Pocket[] mounts = new Pocket[Holster.Count];

        private static Holster ReadSlot(Pocket pocket, TrackedPose head)
        {
            if (!pocket || !pocket.isActiveAndEnabled || (pocket.virtualPocket && !pocket.virtualPocketSource))
                return default;
            byte capacity = pocket.Occupied || pocket.IsHarnessing ? Holster.Occupied : (byte)(1 + (int)pocket.size);
            var slot = new Holster(capacity, PresencePlugin.Capture(pocket.transform));
            return slot.ValidFor(head) ? slot : default;
        }

        public PoseFrame Mounts(PoseFrame frame)
        {
            Holster[] extra = null;
            for (int i = 0; i < mounts.Length; i++)
            {
                var slot = ReadSlot(mounts[i], frame.Head);
                if (slot.Capacity == 0) continue;
                if (extra == null) extra = new Holster[Holster.Count];
                extra[i] = slot;
            }
            return new PoseFrame(frame.Sequence, frame.TimeMilliseconds, frame.Head, frame.LeftHand, frame.RightHand,
                frame.LeftGun, frame.RightGun, frame.LeftGrip, frame.RightGrip,
                ReadSlot(leftHolster, frame.Head), ReadSlot(rightHolster, frame.Head), extra);
        }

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

        private bool tracked;
        private readonly FittingSource fittings = new FittingSource();

        private void Gear(SharedItems shared = null)
        {
            float height = player.Head.position.y - player.Playspace.position.y;
            // Zero is a headset without a position. One that has been up is really that low.
            tracked |= height > .5f;
            look.Height = tracked ? Mathf.Clamp(height,Appearance.Lowest,3f) : 1.65f;
            var inv = Quaternion.Inverse(Quaternion.Euler(0, player.Head.eulerAngles.y, 0));
            System.Array.Clear(look.Gear, 0, look.Gear.Length);
            look.Count = look.GridCount = look.LooseCount = 0;
            look.FittingCount = 0;
            void Held(InteractionHand hand, uint side)
            {
                var gun = HeldGunView.Held(hand);
                if (gun && gun.itemDef && !LevelRecycler.IsActivePreview(gun.GetComponent<Interactable>()) &&
                    catalog.TryGetId(gun.itemDef, out var id))
                    fittings.Append(catalog, look, gun.transform, gun.transform.position, gun.transform.rotation, Appearance.Capacity+side, id);
            }
            Held(player.LeftInteractionHand, 0);
            Held(player.RightInteractionHand, 1);
            System.Array.Clear(look.WearTokens,0,Appearance.PhysicalSlots);
            System.Array.Clear(look.WearSeeds,0,Appearance.PhysicalSlots);
            pockets.Clear();
            leftHolster = rightHolster = null;
            System.Array.Clear(mounts, 0, mounts.Length);
            foreach (var pocket in player.pockets.AllPockets()) if (pocket) pockets.Add(pocket);
            for (int i = 0; i < slots.Length; i++)
            {
                var worn = slots[i] ? slots[i].Worn : null;
                look.Worn[i] = 0;
                if (!worn || !worn.Def || !worn.Def.Item ||
                    LevelRecycler.IsActivePreview(slots[i].Storage.storable.interactable)) continue;
                catalog.TryGetId(worn.Def.Item, out look.Worn[i]);
                var gear = (GameObject)WornPrefab.GetValue(slots[i]);
                if (!gear) gear = slots[i].Storage.storableRoot;
                if (gear && i >= 2 && i <= 4)
                {
                    var t = gear.transform;
                    var offset = inv*(t.position - player.Head.position);
                    if (offset.sqrMagnitude <= 9) look.Gear[i-2] = Pose(offset, inv*t.rotation);
                }
                // Fixed ranges keep chest and pack leases stable across belt changes.
                int next = i == 3 ? 0 : i == 2 ? 8 : 18;
                int end = i == 3 ? 8 : i == 2 ? 18 : i == 4 ? Holster.Count : 0;
                if (gear) foreach (var pocket in gear.GetComponentsInChildren<Pocket>(true))
                {
                    if (!pocket) continue;
                    pockets.Add(pocket);
                    if (i == 3 && pocket.name.Contains("Holster"))
                    {
                        if (!leftHolster && pocket.name.Contains("_L")) { leftHolster = pocket; continue; }
                        if (!rightHolster && pocket.name.Contains("_R")) { rightHolster = pocket; continue; }
                    }
                    if (next < end) mounts[next++] = pocket;
                }
            }
            // A single glove slot dresses both hands in the native GloveSwitcher.
            if (look.Worn[7] == 0) look.Worn[7] = look.Worn[8];
            if (look.Worn[8] == 0) look.Worn[8] = look.Worn[7];
            foreach (var pocket in pockets)
            {
                if (look.Count == Appearance.Capacity) break;
                if (pocket.virtualPocket && !pocket.virtualPocketSource) continue;
                var stored = pocket.GetMainStored();
                if (!stored) continue;
                var proxy = (GameObject)Proxy.GetValue(pocket);
                if (!proxy) continue;
                if (StoredStack(stored,out var stack))
                {
                    AppendPocketStack(stored,stack,proxy.transform,inv);
                    continue;
                }
                // Native storage can hold a compound wrapper without a catalog
                // entry. Its primary child owns the actual definition and mounts.
                var primary = SharedItems.Primary(stored.interactable);
                if (LevelRecycler.IsActivePreview(primary)) continue;
                if (primary && primary != stored.interactable && primary.TryGetComponent<Storable>(out var child))
                    stored = child;
                if (!stored.Def || !stored.Def.Item) continue;
                var t = proxy.transform;
                var offset = inv * (t.position - player.Head.position);
                float scale = Mathf.Abs(t.lossyScale.x);
                if (offset.sqrMagnitude > 9 || !(scale > 0 && scale <= 3)) continue;
                if (!catalog.TryGetId(stored.Def.Item, out look.Items[look.Count])) continue;
                pocketRoots[look.Count] = primary;
                look.Mounts[look.Count] = Pose(offset, inv*t.rotation);
                var origin = stored.PocketOrigin;
                fittings.Append(catalog, look, stored.transform, origin.WorldPosition(stored.transform), origin.WorldRotation(stored.transform),
                    (uint)look.Count, look.Items[look.Count]);
                look.Scale[look.Count++] = scale;
            }
            look.LeftStack = AppendHandStack(player.LeftInteractionHand,shared);
            look.RightStack = AppendHandStack(player.RightInteractionHand,shared);
            System.Array.Clear(look.PocketMasks,0,Appearance.PhysicalSlots);
            for (int i=0; i<Appearance.PhysicalSlots; i++) RememberWear(i);
        }

        // Canisters, fuel cells and breakable boxes fit in no pocket, so they have no storage part. Others did not see them.
        private static ItemDef HeldDef(Interactable held)
        {
            var def = held.TryGetComponent<Storable>(out var stored) && stored.Def ? stored.Def.Item : null;
            if (!def && held.TryGetComponent<Footlong.Serialization.SerializableObjectRoot>(out var root)) def = root.ItemDef.GetAsset();
            return def ? def : null;
        }

        private void Hand(PoseSession session, InteractionHand hand, int side, SharedItems shared)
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
            look.HeldItems[side] = 0;
            var held = SharedItems.Primary(hand.HoldingInteractable);
            if (held && hand.IsHoldingSomething && !HeldStack(hand) && shared?.Registered(hand) != true &&
                !LevelRecycler.IsActivePreview(held) &&
                (side == 0 || held != SharedItems.Primary(player.LeftInteractionHand.HoldingInteractable)) &&
                HeldDef(held) is { } def && !def.HasProperty<ItemFirearmDef>() && catalog.TryGetId(def, out var id))
            {
                var offset = inv * (held.transform.position - anchor.position);
                if (offset.sqrMagnitude <= 4)
                {
                    look.HeldItems[side] = id;
                    look.HeldOffsets[side] = Pose(offset, inv * held.transform.rotation);
                }
            }
            values.CopyTo(handPlaces, 0);
            handPlaces[Appearance.Fingers + 1] = look.HeldItems[side] == 0 ? default : look.HeldOffsets[side];
            if (handPaces[side].Due(handsAt, handPlaces, (int)look.HeldItems[side])) session.PublishLook(look, side+1);
        }

        private Pocket trialPocket;
        private Storable originalOutfit;
        private Attachment trialSuppressor;
        private Interactable drawnTrial, spareTrial;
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
            var trial = new HeldGun(captured.Item, Move(r), Move(captured.Muzzle), GunToken(gun));
            return trial.ValidFor(head) ? trial : default;
        }

        public int DrawFrames { get; private set; }
        public void CheckDraw(HeldGun gun)
        {
            if (!drawnTrial) return;
            if (gun.Item == 0) throw new System.Exception("Trial pistol lost desktop grip or outside reach.");
            if (look.Count != 0 || look.FittingCount != 2 ||
                look.Fittings[0].Parent != Appearance.Capacity+1 || look.Fittings[0].ParentId != gun.Item) return;
            DrawFrames++;
        }

        public void CleanupTrial()
        {
            if (!drawnTrial) return;
            void Release(InteractionHand hand)
            {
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
            }
            Release(player.RightInteractionHand);
            Release(player.LeftInteractionHand);
            if (spareTrial) Object.Destroy(spareTrial.gameObject);
            if (trialSuppressor)
            {
                if (trialSuppressor.Attached) trialSuppressor.Detach(false);
                Object.Destroy(trialSuppressor.gameObject);
            }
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
            // Exercise live equipment replacement after the peer captured the first outfit.
            foreach (int index in new[] { 0, 7, 8, 6 })
                if (slots[index].Occupied) slots[index].Remove(slots[index].GetMainStored());
            if (!originalOutfit) throw new System.Exception("Missing original trial outfit.");
            slots[6].Store(originalOutfit, false);
            trialPocket.Remove(stored);
            trialPocket = null;
            var grip = drawnTrial = stored.GetComponent<Interactable>();
            // The desktop test rig has no velocity samples for native grab audio.
            grip.disableHandlingAudio.Set(20);
            player.RightInteractionHand.ForceGrab(grip);
            player.RightInteractionHand.doNotDrop.Set(20);
            var magazine = grip.GetComponent<FirearmBase>().GetMagazineWell(0).CurrentMagazine;
            var left = player.LeftInteractionHand;
            spareTrial = Items.SpawnItem(magazine.GetComponent<Storable>().Def.Item,
                left.ControllerRefTransform().position, Quaternion.identity).GetComponent<Interactable>();
            spareTrial.disableHandlingAudio.Set(20);
            left.ForceGrab(spareTrial);
            left.doNotDrop.Set(20);
            Debug.Log("[Look] Draw grip " + HeldGunView.Held(player.RightInteractionHand));
            Debug.Log("[Look] Removed pistol from native holster.");
        }

        private void TrialRig()
        {
            if (slots[2].Occupied) return;
            var rig = ContentLoadManager.GetAssetsOfType<ItemDef>().First(d => d && d.name == "OperatorLightRig");
            slots[2].Store(Items.SpawnItem(rig, player.Head.position + Vector3.up,
                Quaternion.identity).GetComponent<Storable>(), false);
        }

        public void TrialBelt()
        {
            if (!slots[3].Occupied)
                slots[3].Store(Items.SpawnItem(catalog.TrialItem("extref://footlong.base/Item/Belt_Tac_Rookie"),
                    player.Head.position + Vector3.up, Quaternion.identity).GetComponent<Storable>(), false);
            TrialRig();
            Gear();
        }

        private long removedArmor;
        internal bool TrialRemoveArmor(long now)
        {
            if (removedArmor != 0) return now - removedArmor >= 650;
            removedArmor = now;
            foreach (int index in new[]{0,1,2,4})
            {
                var slot = slots[index];
                if (!slot || !slot.Occupied) continue;
                var item = slot.GetMainStored();
                if (!item) continue;
                slot.Remove(item);
                Object.Destroy(item.gameObject);
            }
            Gear();
            var check = new RemoteArmor();
            check.Update(catalog,look);
            if (check.Count != 0 || !check.MatchesPlayer(player))
                throw new System.InvalidOperationException("Armor persisted after removal.");
            Debug.Log("[Armor] PASS removed guest armor.");
            return false;
        }

        internal void ArmorTrial()
        {
            var all = ContentLoadManager.GetAssetsOfType<ItemDef>();
            foreach (int index in new[]{0,1,2,4})
            {
                var slot = slots[index];
                if (!slot || slot.Occupied) continue;
                float best = 0;
                ItemDef winner = null;
                foreach (var item in all)
                {
                    if (!item || !item.TryGetProperty<ItemWearableDef>(out var def) || (int)def.slot != index ||
                        def.PlayerArmorSlots == null) continue;
                    float score = 0;
                    foreach (var part in def.PlayerArmorSlots)
                        if (part.ArmorDef.TryGetAsset(out var armor) && armor)
                            score += armor.DamagePenetrationThreshold;
                    if (score <= best) continue;
                    best = score;
                    winner = item;
                }
                if (!winner) continue;
                var stored = Items.SpawnItem(winner, player.Head.position + Vector3.up, Quaternion.identity).GetComponent<Storable>();
                slot.Store(stored, false);
                Debug.Log($"[Armor] Trial slot={index} item={winner.name} worn={slot.Worn}");
            }
            Gear();
            var check = new RemoteArmor();
            check.Update(catalog,look);
            if (check.Count == 0 || !check.MatchesPlayer(player)) throw new System.InvalidOperationException("Remote protection differs from native slots.");
            Debug.Log($"[Armor] PASS equipped {check.Count} protected regions.");
        }

        public void DressTrial(bool guest)
        {
            Storable Spawn(string name) => Items.SpawnItem(catalog.TrialItem("extref://footlong.base/" + name),
                player.Head.position + Vector3.up, Quaternion.identity).GetComponent<Storable>();
            if (!slots[0].Occupied) slots[0].Store(Spawn(guest ? "SosigHeadwear_HardHat" : "SosigHeadwear_LightHelmet"), false);
            if (!slots[3].Occupied) slots[3].Store(Spawn("Item/Belt_Tac_Rookie"), false);
            if (guest)
            {
                TrialRig();
                originalOutfit = slots[6].GetMainStored();
                if (originalOutfit) slots[6].Remove(originalOutfit);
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
            trialSuppressor = HandoffTrial.MountTrialSuppressor(gun.GetComponent<FirearmBase>());
            trialPocket = pockets.First(p => p.name.Contains("Holster") && p.CanStore(gun));
            trialPocket.Store(gun, false);
            Debug.Log($"[Look] Trial hat={slots[0].Worn} belt={slots[3].Worn} handgun={trialPocket} slots={pockets.Count} height={look.Height}");
        }

        public void Publish(PoseSession session, long now, SharedItems shared, LevelRecycler recycler)
        {
            if (primerTrial && (ForeignTrial || LooseReconnectTrial))
            {
                if (LooseReconnectTrial) looseTrialShared = shared;
                foreignProbe = session.CanRemoveWearable;
                if (RetryCartridgeTrial) retryCartridgeSession = session;
            }
            TrackLoose(shared,recycler,now >= gearAt);
            if (now >= gearAt)
            {
                gearAt = now + 100;
                Gear(shared);
                AppendLoose();
                session.PublishLook(look, 0, omitDirect: trialWeapon &&
                    System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REPAIR") == "3");
                if (session.Playing && session.HostEndpoint != null) PublishPersonal(session, recycler, now);
            }
            if (now < handsAt) return;
            handsAt = now + 60;
            Hand(session, player.LeftInteractionHand, 0, shared);
            Hand(session, player.RightInteractionHand, 1, shared);
        }
    }
}
