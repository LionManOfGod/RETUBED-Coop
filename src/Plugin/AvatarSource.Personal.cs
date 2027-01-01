using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        private readonly Interactable[] pocketRoots = new Interactable[Appearance.Capacity];
        private readonly Dictionary<Interactable,uint> weaponTokens = new();
        private readonly Dictionary<uint,Interactable> weaponOriginals = new();
        private Interactable trialWeapon;
        private bool loggedWeapon, loggedPackOmission;
        private int lossBatch;
        private bool lossActive;

        private static MultiGrabInstance HeldStack(InteractionHand hand) =>
            hand.IsHoldingSomething && hand.HoldingInteractable ?
                hand.HoldingInteractable.GetComponent<MultiGrabInstance>() : null;

        private int AppendHandStack(InteractionHand hand, SharedItems shared)
        {
            var stack = HeldStack(hand);
            int count = stack ? Shown(stack, Appearance.Capacity - look.Count) : 0;
            if (count < 2) return 0;
            int next = look.Count;
            uint mask = 0;
            var anchor = hand.ControllerRefTransform();
            var inv = Quaternion.Inverse(anchor.rotation);
            foreach (var child in stack.children.Take(count))
            {
                if (!child || !child.IsMultiGrabChild || child.parentMultiGrab != stack || !child.Storable ||
                    shared?.RegisteredItem(child.interactable) == true ||
                    !AppendStoredItem(child.interactable,ref next,ref mask,true)) return 0;
                var point = child.Storable.PocketOrigin;
                var offset = inv * (point.WorldPosition(child.transform)-anchor.position);
                if (offset.sqrMagnitude > 4) return 0;
                look.Mounts[next-1] = Pose(offset,inv*point.WorldRotation(child.transform));
            }
            look.Count = next;
            return count;
        }

        private static Interactable PersonalHand(InteractionHand hand) =>
            hand.IsHoldingSomething ? SharedItems.Primary(hand.HoldingInteractable) : null;

        private void PublishPersonal(PoseSession session, LevelRecycler recycler, long now)
        {
            // EquipDisconnectTrial is restricted to the disposable campaign.
            // The right-hand pair is created one second before the pause.
            lossActive = trialWeapon && trialPackMag && firstCoin && secondCoin &&
                look.RightStack == 2 && HandStackTrial &&
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REPAIR") == "3" &&
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OUTFIT_LOSS") == "1";
            if (lossActive) lossBatch++;
            for (int i=0; i<look.Count; i++) SendItem(session,recycler,i,pocketRoots[i]);
            var a = PersonalHand(player.LeftInteractionHand);
            var b = PersonalHand(player.RightInteractionHand);
            if (!HeldStack(player.LeftInteractionHand)) SendItem(session,recycler,Appearance.Capacity,a);
            if (a != b && !HeldStack(player.RightInteractionHand)) SendItem(session,recycler,Appearance.Capacity+1,b);
            session.PublishPersonalRepair(look);
            // REPAIR=3 already suppresses the primary outfit, pistol and pack
            // magazine. Restore the backup one update before the missing coin.
            bool backup = !lossActive || lossBatch > 2;
            if (backup) session.PublishOutfitBackup(look);
            if (lossActive && lossBatch == 4 && session.BurstPayment)
            {
                if (!session.Withdraw(uint.MaxValue,50,now)) throw new InvalidOperationException("Burst withdrawal refused.");
                Debug.Log($"[Burst] submitted seq={look.Sequence[0]} balance={session.LocalBalance}");
            }
            if (lossActive)
                Debug.Log($"[OutfitLoss] batch={lossBatch} seq={look.Sequence[0]} primary=False backup={backup}");
        }

        // A seed alone is sufficient for a stateless item. A grid stack
        // child is restored as a standalone item using the same prefab.
        // Check both the source and the host prefab before accepting a drop.
        private static bool SimpleLoot(GameObject obj,ItemDef def,bool allowStackChild=false)
        {
            return obj && def && def.HasProperty<ItemStorableDef>() &&
                !def.HasProperty<ItemFirearmDef>() && !def.HasProperty<ItemRoundContainerDef>() &&
                !def.HasProperty<ItemWearableDef>() && obj.GetComponent<Storable>() &&
                obj.TryGetComponent<Interactable>(out var body) && !body.IsCompoundBody &&
                (!(body.virtualRigidbody && body.virtualRigidbody.parent) ||
                    (allowStackChild && body.throwable && body.throwable.IsMultiGrabChild &&
                        body.throwable.parentMultiGrab && body.throwable.parentMultiGrab.compoundBody == body.virtualRigidbody.parent)) &&
                !obj.GetComponent<Attachment>() && !obj.GetComponent<Magazine>() &&
                !obj.GetComponent<FirearmBase>() && !obj.GetComponentInChildren<GridStorage>(true) &&
                obj.TryGetComponent<SerializableObjectRoot>(out var serial) && serial.ItemDef.GetAsset() == def &&
                serial.Components.Length == 0 && obj.GetComponentsInChildren<SerializableObjectRoot>(true).Length == 1;
        }

        internal uint GunToken(FirearmBase gun, LevelRecycler recycler = null)
        {
            if (!gun) return 0;
            var item = SharedItems.Primary(gun.GetComponent<Interactable>());
            return !item || recycler?.IsPreview(item) == true ? 0 : ItemToken(item);
        }

        private uint ItemToken(Interactable item)
        {
            if (!item) return 0;
            if (weaponTokens.TryGetValue(item,out var token)) return token;
            if (nextToken >= 1024) return 0;
            weaponTokens.Add(item,token=++nextToken);
            weaponOriginals.Add(token,item);
            return token;
        }

        private void SendItem(PoseSession session,LevelRecycler recycler,int index,Interactable item)
        {
            if (!item || recycler?.IsPreview(item) == true ||
                !item.TryGetComponent<SerializableObjectRoot>(out var serial) ||
                !catalog.TryGetId(serial.ItemDef.GetAsset(),out uint content)) return;
            if (index < Appearance.Capacity && look.Items[index] != content) return;
            if (!item.GetComponent<FirearmBase>() && !item.GetComponent<Magazine>() &&
                !SimpleLoot(item.gameObject,serial.ItemDef.GetAsset(),index < look.Count)) return;
            uint token = ItemToken(item);
            if (token == 0) return;
            var snapshot = PrivateExtraction.Capture(item.gameObject,catalog);
            if (snapshot == null || !RememberAssembly(token,look.Sequence[0],item,snapshot)) return;
            string trial = trialWeapon == item || trialPackMag == item ?
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REPAIR") : null;
            bool omit = trial == "3" || trial == "2" || (trialWeapon == item && trial == "1");
            string role = null;
            if (lossActive)
            {
                role = item == trialWeapon ? "pistol" : item == trialPackMag ? "mag" :
                    item == firstCoin.interactable ? "first" : item == secondCoin.interactable ? "second" : null;
                if (role == "first" && lossBatch <= 3) omit = true;
                if (session.BurstPayment && lossBatch >= 4 && lossBatch <= 5 &&
                    (role == "first" || role == "second")) omit = true;
            }
            if (omit && trialPackMag == item && !loggedPackOmission)
            {
                loggedPackOmission = true;
                Debug.Log($"[Disconnect] Suppressing direct pack magazine seed={snapshot.Seed}");
            }
            session.PublishPersonal(look,index,token,content,snapshot,omit);
            if (role != null)
                Debug.Log($"[OutfitLoss] seq={look.Sequence[0]} role={role} token={token} seed={snapshot.Seed} direct={!omit}");
            if (trialWeapon == item && !loggedWeapon)
            {
                loggedWeapon = true;
                if (trial == "3") Debug.Log("[Disconnect] Suppressing direct outfit for repair trial.");
                if (omit) Debug.Log("[Disconnect] Suppressing direct pistol records for repair trial.");
                if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_COLD_RETURN") == "1")
                    Debug.Log("[Rejoin] original pistol " + RetainedPistolProof(token,content,snapshot));
                Debug.Log($"[Disconnect] Sent personal pistol index={index} seed={snapshot.Seed}");
            }
        }

        private void SplitTransferred(Throwable child)
        {
            var stack = child.parentMultiGrab;
            var stored = stack.compoundBody.storable;
            // Remove exactly the Storable that the native grid indexed.
            // A restored grid can store one child on behalf of the wrapper.
            var entry = stored;
            if (!stored.IsInStorage)
                foreach (var member in stack.children)
                    if (member && member.Storable && member.Storable.IsInStorage)
                    {
                        entry = member.Storable;
                        break;
                    }
            var storage = entry.inStorage;
            if (trialCoinDef) Debug.Log($"[Stack] Split {stack.children.Count} seed={child.GetComponent<SerializableObjectRoot>().InstanceSeed} storage={storage}");
            if (stored.IsHarnessed) stored.ClearHarnessed();
            if (entry != stored && entry.IsHarnessed) entry.ClearHarnessed();
            storage?.Remove(entry);
            // With two children the game dissolves the wrapper. With three
            // or more, the remaining items still share the original wrapper.
            var rest = stack.children.Count == 2 ?
                (stack.children[0] == child ? stack.children[1] : stack.children[0]).Storable : stored;
            // Dissolving a held pair invokes the native drop and re-grab path.
            DownedFireGate.WithHandCollider(stored.interactable.MainHoldingHand, () => stack.RemoveChild(child));
            if (child.IsMultiGrabChild || child.interactable.Root != child.interactable)
                throw new NativeGearPendingException("Confirmed drop is still attached to a stack.");
            if (storage == null || !rest || rest.IsInStorage || rest.interactable.IsBeingHeld) return;
            if (storage is GridStorage grid && grid.DumpStore(rest,false)) return;
            if (storage is Pocket pocket && pocket.CanStore(rest)) { pocket.Store(rest,false); return; }
            ReleaseRemainder(rest,0);
        }

        internal void ClearOriginal(uint token,SharedItems shared,uint? sequence = null)
        {
            if (!weaponOriginals.TryGetValue(token,out var item)) { RemoveWear(token); return; }
            if (item)
            {
                // A confirmed item may have joined a different stack while offline.
                // Split only that child before resolving the owning rigidbody.
                if (item.throwable && item.throwable.parentMultiGrab)
                    SplitTransferred(item.throwable);
                DetachTransferredMagazine(item);
                var stored = item.Root.GetComponent<Storable>();
                if (stored && stored.IsHarnessed)
                {
                    stored.ClearHarnessed();
                    if (item == trialWeapon && !stored.IsHarnessed)
                        Debug.Log("[Disconnect] PASS released pistol tether.");
                }
                if (stored && stored.IsInStorage) stored.inStorage.Remove(stored);
                if (item == trialPackLoot) Debug.Log("[Disconnect] PASS removed guest backpack loot.");
                if (item == trialPackMag) Debug.Log("[Disconnect] PASS removed guest backpack magazine.");
                // Grips may have changed during the outage. Release only this
                // assembly's current holders, support before primary.
                var main = item.Root.MainHoldingHand;
                var left = player.LeftInteractionHand;
                var right = player.RightInteractionHand;
                bool heldLeft = PersonalHand(left) == item, heldRight = PersonalHand(right) == item;
                void ReleaseMatching(InteractionHand hand)
                {
                    if (PersonalHand(hand) == item) DownedFireGate.Release(hand);
                }
                ReleaseMatching(main == left ? right : left);
                ReleaseMatching(main == left ? left : right);
                bool trialPistol = item == trialWeapon;
                if (trialPistol)
                {
                    if (PersonalHand(left) == item || PersonalHand(right) == item)
                        throw new InvalidOperationException("Drawn trial pistol still held.");
                    if (heldLeft || heldRight)
                    {
                        Debug.Log($"[Disconnect] Released drawn grips left={heldLeft} right={heldRight}");
                        Debug.Log("[Disconnect] PASS released drawn pistol from hand.");
                    }
                }
                ReconcileMagazine(token,sequence,item,shared);
                shared.ConsumeAssembly(item);
                if (trialPistol) Debug.Log("[Disconnect] PASS removed guest pistol assembly.");
                weaponTokens.Remove(item);
            }
            else ReconcileMagazine(token,sequence,item,shared);
            weaponOriginals.Remove(token);
            if (lossBatch > 0 && sequence.HasValue)
                Debug.Log($"[OutfitLoss] cleared seq={sequence.Value} token={token}");
            gearAt = 0;
        }

        internal bool DropPersonal(SharedItems shared,uint content,ExtractedItem data,TrackedPose anchor) =>
            SpawnPersonal(content,data,new Vector3(anchor.X,anchor.Y-.25f,anchor.Z),shared.Deploy);

        private bool SpawnPersonal(uint content,ExtractedItem data,Vector3 point,Func<Interactable,bool> accept)
        {
            if (!catalog.TryGetValue(content,out var def)) return false;
            bool simple = data.Gun == null && data.Rounds == null;
            if (!simple && (data.Gun != null ? !def.HasProperty<ItemFirearmDef>() : !def.HasProperty<ItemRoundContainerDef>())) return false;
            var spawned = new List<GameObject>();
            try
            {
                if (simple)
                {
                    if (!def.HasProperty<ItemStorableDef>()) return false;
                    var prefab = def.Prefab.GetHandle();
                    try { if (!SimpleLoot(prefab.Object,def)) return false; }
                    finally { prefab.Release(); }
                }
                // Validate attachment prefabs before instantiating anything from a peer snapshot.
                if (data.Gun != null)
                    foreach (var mount in data.Gun.Mounts)
                    {
                        if (!catalog.TryGetValue(mount.Item,out var accessory)) return false;
                        var handle = accessory.Prefab.GetHandle();
                        try { if (!handle.Object || !handle.Object.GetComponent<Attachment>()) return false; }
                        finally { handle.Release(); }
                    }
                var obj = Items.SpawnItem(def,point,Quaternion.identity);
                if (!obj) return false;
                spawned.Add(obj);
                if ((simple && !SimpleLoot(obj,def)) || !obj.TryGetComponent<Interactable>(out var root) ||
                    !obj.TryGetComponent<SerializableObjectRoot>(out var serial) ||
                    (data.Gun != null ? !PrivateExtraction.RestoreWeapon(obj,data,spawned,catalog) :
                        !PrivateExtraction.Restore(obj,data,catalog))) return false;
                serial.InstanceSeed = data.Seed;
                if (!accept(root)) return false;
                spawned.Clear();
                Debug.Log($"[Disconnect] Restored personal {def.name} seed={data.Seed} chamber={data.Gun?.Chamber} rounds={data.Rounds?.Length} mounts={data.Gun?.Mounts.Length}");
                return true;
            }
            catch (Exception error) { Debug.LogWarning("[Disconnect] Declined gear drop. " + error.Message); return false; }
            finally
            {
                foreach (var obj in spawned) if (obj) { obj.SetActive(false); Object.Destroy(obj); }
            }
        }

        private void EquipTrialMagazine()
        {
            var obj = Items.SpawnItem(catalog.TrialItem("extref://footlong.base/M1911A1_7rd_Magazine"),
                player.Head.position+Vector3.up,Quaternion.identity);
            var ammo = catalog.TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911");
            if (!obj.GetComponent<Magazine>().LoadWithRound(ammo,5)) throw new InvalidOperationException("Trial rig ammo.");
            var stored = obj.GetComponent<Storable>();
            for (int i=8; i<18; i++)
                if (mounts[i] && mounts[i].CanStore(stored))
                {
                    mounts[i].Store(stored,false);
                    return;
                }
            throw new InvalidOperationException("No chest pocket for trial magazine.");
        }

        private void EquipTrialPistol()
        {
            TrialBelt();
            var obj = HandoffTrial.TravelPistol(catalog,player.Head.position+Vector3.up);
            trialWeapon = obj.GetComponent<Interactable>();
            var well = obj.GetComponent<FirearmBase>().GetMagazineWell(0);
            if (!well.HasLockedMagazine &&
                !(bool)HarmonyLib.AccessTools.Method(typeof(MagazineWell),"LockMagazine").Invoke(well,new object[] { true }))
                throw new InvalidOperationException("Test pistol magazine failed to lock.");
            PrepareTrialPrimers(well.CurrentMagazine);
            var stored = trialWeapon.Root.GetComponent<Storable>();
            if (!rightHolster || !rightHolster.CanStore(stored)) throw new InvalidOperationException("Missing test holster.");
            rightHolster.Store(stored,false);
            Debug.Log("[Disconnect] Equipped trial pistol.");
        }
    }
}
