using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        private readonly Dictionary<Storable,uint> tokens = new();
        private readonly Dictionary<uint,Storable> originals = new();
        private uint nextToken;
        internal void ResumeCounters(uint[] parts, uint token)
        {
            System.Array.Copy(parts, look.Sequence, parts.Length);
            nextToken = token;
        }
        private Storable trialHat;

        // A rig is rebuilt empty. Each occupied source pocket needs an
        // independent, successful drop before the host claims the rig.
        private static bool SupportedWear(Storable item, int slot, out SerializableObjectRoot root)
        {
            root = null;
            if (!item || !item.wearable || !item.wearable.Def || (int)item.wearable.Def.slot != slot ||
                ItemWearableDef.IsCosmetic(item.wearable.Def.slot) || !item.interactable ||
                item.interactable.IsCompoundBody || !item.TryGetComponent(out root) ||
                item.GetComponentsInChildren<SerializableObjectRoot>(true).Length != 1 ||
                (slot != 4 && (item.GetComponentInChildren<Bag>(true) || item.GetComponentInChildren<GridStorage>(true)))) return false;
            foreach (var component in root.Components)
                if (!(component.Target is Pocket) && !(slot == 4 && component.Target is GridStorage)) return false;
            return true;
        }

        private readonly Dictionary<Storable,Pocket[]> carrierPockets = new();

        private readonly Dictionary<Storable,GridStorage[]> packGrids = new();

        // During native deserialization the storage entry may be the first
        // child, while the object displayed by the grid is the whole stack.
        private static bool StoredStack(Storable entry,out MultiGrabInstance stack)
        {
            if (entry.TryGetComponent(out stack)) return true;
            var child = entry.interactable ? entry.interactable.throwable : null;
            if (!child || !child.IsMultiGrabChild || !child.parentMultiGrab) return false;
            stack = child.parentMultiGrab;
            return stack.children.Contains(child);
        }

        private bool AppendPack(Storable pack,ref uint mask)
        {
            if (!packGrids.TryGetValue(pack,out var grids))
                packGrids.Add(pack, grids=pack.GetComponentsInChildren<GridStorage>(true));
            int next = look.Count;
            foreach (var grid in grids)
            {
                if (!grid) return false;
                int occupied = 0;
                foreach (var entry in grid.GetStored())
                {
                    if (!entry || !ReferenceEquals(entry.inStorage,grid)) return false;
                    occupied++;
                    if (StoredStack(entry,out var stack))
                    {
                        if (stack.children.Count < 2) return false;
                        foreach (var child in stack.children)
                        {
                            if (!child || child.parentMultiGrab != stack || !child.IsMultiGrabChild ||
                                !AppendStoredItem(child.interactable,ref next,ref mask)) return false;
                        }
                    }
                    else if (!AppendStoredItem(SharedItems.Primary(entry.interactable),ref next,ref mask)) return false;
                }
                if (occupied != grid.StoredCount) return false;
            }
            look.GridCount = next-look.Count;
            look.Count = next;
            return true;
        }

        // Loose rounds remember whether they were fired, so they are no simple loot.
        // They only have to be seen here. Nothing is given back on their account.
        internal const int RoundsShown = 6;
        private static int Shown(MultiGrabInstance stack, int room)
        {
            int count = stack.children.Count;
            if (stack.children.All(c => c && c.GetComponent<Round>())) return Mathf.Min(count, RoundsShown, room);
            return count > room ? 0 : count;
        }

        private bool AppendStoredItem(Interactable item, ref int next, ref uint mask, bool seen = false)
        {
            if (!item || next >= Appearance.Capacity || LevelRecycler.IsActivePreview(item) ||
                System.Array.IndexOf(pocketRoots,item,0,next) >= 0 ||
                !item.TryGetComponent<SerializableObjectRoot>(out var root) ||
                !catalog.TryGetId(root.ItemDef.GetAsset(),out look.Items[next]) ||
                (!item.GetComponent<Magazine>() && !item.GetComponent<FirearmBase>() &&
                    !(seen && item.GetComponent<Round>()) && !SimpleLoot(item.gameObject,root.ItemDef.GetAsset(),true))) return false;
            pocketRoots[next] = item;
            look.Mounts[next] = new TrackedPose(0,0,0,0,0,0,1);
            look.Scale[next] = 1;
            mask |= 1u << next++;
            return true;
        }

        private void AppendPocketStack(Storable entry,MultiGrabInstance stack,Transform proxy,Quaternion inv)
        {
            int next = look.Count;
            uint mask = 0;
            float scale = Mathf.Abs(proxy.lossyScale.x);
            // The last places are for what the hands hold.
            int count = Shown(stack, Appearance.Capacity - next);
            if (stack.children.All(c => c && c.GetComponent<Round>())) count = Mathf.Min(count, Appearance.Capacity - 4 - next);
            if (count < 2 ||
                !(scale > 0 && scale <= 3)) return;
            var origin = entry.PocketOrigin.WorldPosition(entry.transform);
            var undo = Quaternion.Inverse(entry.PocketOrigin.WorldRotation(entry.transform));
            foreach (var child in stack.children.Take(count))
            {
                if (!child || !child.IsMultiGrabChild || child.parentMultiGrab != stack || !child.Storable ||
                    !AppendStoredItem(child.interactable,ref next,ref mask,true)) return;
                var point = child.Storable.PocketOrigin;
                var local = undo * (point.WorldPosition(child.transform)-origin);
                var offset = inv * (proxy.TransformPoint(local)-player.Head.position);
                if (offset.sqrMagnitude > 9) return;
                look.Mounts[next-1] = Pose(offset,inv*proxy.rotation*undo*point.WorldRotation(child.transform));
                look.Scale[next-1] = scale;
            }
            look.Count = next;
        }

        private bool MarkPocket(Interactable root,ref uint mask)
        {
            if (!root) return false;
            int index = System.Array.IndexOf(pocketRoots,root,0,look.Count);
            if (index < 0 || (mask & (1u << index)) != 0) return false;
            mask |= 1u << index;
            return true;
        }

        private bool TryPocketMask(Storable stored,int slot,out uint mask)
        {
            mask = 0;
            if (!carrierPockets.TryGetValue(stored,out var sources))
            {
                if (!SupportedWear(stored,slot,out _)) return false;
                carrierPockets.Add(stored,sources = stored.GetComponentsInChildren<Pocket>(true));
            }
            foreach (var source in sources)
            {
                if (!source || source.virtualPocket) return false;
                if (!source.Occupied)
                {
                    if (!source.IsHarnessing) continue;
                    var tether = source.GetHarnessed();
                    if (!tether || !tether.IsHarnessed || !tether.HarnessedTo.IsStorage(source) ||
                        tether.IsInStorage || slot < 2 || slot > 4) return false;
                    var drawn = SharedItems.Primary(tether.interactable);
                    if (!drawn || LevelRecycler.IsActivePreview(drawn)) return false;
                    int hand = PersonalHand(player.LeftInteractionHand) == drawn ? 0 :
                        PersonalHand(player.RightInteractionHand) == drawn ? 1 : -1;
                    if (hand < 0) return false;
                    uint bit = 1u << (Appearance.Capacity + hand);
                    if ((mask & bit) != 0) return false;
                    mask |= bit;
                    continue;
                }
                if (!OwnTether(source)) return false;
                var entry = source.GetMainStored();
                if (!entry || slot < 2 || slot > 4) return false;
                if (StoredStack(entry,out var stack))
                {
                    if (stack.children.Count < 2) return false;
                    foreach (var child in stack.children)
                        if (!child || !child.IsMultiGrabChild || child.parentMultiGrab != stack ||
                            !MarkPocket(child.interactable,ref mask)) return false;
                }
                else if (!MarkPocket(SharedItems.Primary(entry.interactable),ref mask)) return false;
            }
            return true;
        }

        // A drawn item may still be tethered to an empty slot. Never claim
        // its carrier on the strength of a different item or a missing item.
        private static bool OwnTether(IStorage slot)
        {
            var stored = slot.GetMainStored();
            var tether = slot.GetHarnessed();
            if (!tether) return !stored || !stored.IsHarnessed;
            return stored && tether == stored && stored.IsHarnessed &&
                stored.HarnessedTo.IsStorage(slot);
        }

        private void RememberWear(int index)
        {
            var slot = slots[index];
            if (!slot || look.Worn[index] == 0) return;
            var stored = slot.GetMainStored();
            if (!stored || LevelRecycler.IsActivePreview(stored.interactable) || !OwnTether(slot) ||
                !TryPocketMask(stored,index,out uint mask)) return;
            if (index == 4 && (nextToken >= 1024 && !tokens.ContainsKey(stored) || !AppendPack(stored,ref mask))) return;
            if (!tokens.TryGetValue(stored,out uint token))
            {
                if (nextToken >= 1024) return;
                tokens.Add(stored,token=++nextToken);
                originals.Add(token,stored);
            }
            look.PocketMasks[index] = mask;
            look.WearTokens[index] = token;
            look.WearSeeds[index] = stored.GetComponent<SerializableObjectRoot>().InstanceSeed;
        }

        private void ReleaseRemainder(Storable item, int index)
        {
            var root = item.interactable.Root;
            // Splitting a multi-grab can apply throw velocity. Place new gear
            // clear of the player and separate the drops before resuming physics.
            var facing = Quaternion.Euler(0,player.Head.eulerAngles.y,0);
            var point = player.Head.position + facing * new Vector3((index%5-2)*.15f,-.5f+.12f*(index/5),.45f);
            root.transform.position = point;
            var body = root.Rigidbody;
            if (body && !body.isKinematic)
            {
                body.position = point;
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        internal void RemoveWear(uint token)
        {
            if (!originals.TryGetValue(token,out var stored) || !stored) return;
            int loose = 0;
            if (packGrids.TryGetValue(stored,out var grids))
            {
                foreach (var grid in grids)
                {
                    if (!grid) continue;
                    foreach (var item in grid.GetStored().ToArray())
                    {
                        grid.Remove(item);
                        ReleaseRemainder(item,loose++);
                    }
                    if (!grid.IsEmpty) throw new NativeGearPendingException("Empty the backpack to reconnect.");
                }
                packGrids.Remove(stored);
                if (trialHat) Debug.Log("[Disconnect] Cleared guest backpack grids.");
            }
            if (carrierPockets.TryGetValue(stored,out var sources))
            {
                // A guest may have changed pockets during the outage. Release
                // any new contents locally before retiring the original carrier.
                foreach (var source in sources)
                {
                    if (!source) continue;
                    // A newly drawn or swapped item can still point at this
                    // carrier during the outage. Release only this pocket's tether.
                    if (source.IsHarnessing) source.SetHarnessed(null);
                    if (!source.Occupied) continue;
                    var item = source.GetMainStored();
                    if (!item) continue;
                    source.Remove(item);
                    ReleaseRemainder(item,loose++);
                }
                if (trialHat && sources.Length > 0 && grids == null)
                    Debug.Log($"[Disconnect] Cleared guest carrier {stored.name}");
                carrierPockets.Remove(stored);
            }
            if (stored.IsHarnessed) stored.ClearHarnessed();
            stored.inStorage?.Remove(stored);
            if (stored.interactable.IsBeingHeld) stored.interactable.ForceDrop();
            stored.gameObject.SetActive(false);
            Object.Destroy(stored.gameObject);
            originals.Remove(token);
            tokens.Remove(stored);
            if (trialHat == stored) Debug.Log("[Disconnect] PASS removed original guest headwear.");
            gearAt = 0;
        }

        private Interactable trialPackMag, trialPackLoot;
        private Storable offlineLoot;
        private GridStorage trialStackGrid;
        private Pocket trialStackPocket;
        private static bool HandStackTrial => System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HAND_STACK") == "1";
        private static bool PocketStackTrial => System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_POCKET_STACK") == "1";
        private static bool StackRemainderTrial => System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_STACK_REMAINDER") == "1";
        private Throwable firstCoin, secondCoin, offlineCoin;
        private Throwable secondOfflineCoin;
        private int firstOfflineSeed, secondOfflineSeed;
        private ItemDef trialCoinDef;

        private static int CoinSeed(Throwable coin) => coin.GetComponent<SerializableObjectRoot>().InstanceSeed;

        private void AddTrialRemainder()
        {
            secondOfflineCoin = AddTrialCoin(true);
            var stack = firstCoin.parentMultiGrab;
            var coins = new[]{firstCoin,secondCoin,offlineCoin,secondOfflineCoin};
            if (!stack || stack.children.Count != 4 || coins.Distinct().Count() != 4 ||
                coins.Any(coin =>
                    !coin || !coin.IsMultiGrabChild || coin.parentMultiGrab != stack || !stack.children.Contains(coin)))
                throw new System.InvalidOperationException("Expected four distinct coins in one offline stack.");
            firstOfflineSeed = CoinSeed(offlineCoin);
            secondOfflineSeed = CoinSeed(secondOfflineCoin);
            Debug.Log($"[Stack] Confirmed seeds={CoinSeed(firstCoin)},{CoinSeed(secondCoin)} offline seeds={firstOfflineSeed},{secondOfflineSeed}");
        }

        private void CheckTrialRemainder()
        {
            if (firstCoin || secondCoin || !offlineCoin || !secondOfflineCoin ||
                CoinSeed(offlineCoin) != firstOfflineSeed || CoinSeed(secondOfflineCoin) != secondOfflineSeed)
                throw new System.InvalidOperationException("The wrong coin instances survived the transfer.");
            var stack = offlineCoin.parentMultiGrab;
            if (!stack || !stack.gameObject.activeInHierarchy || stack.children.Count != 2 ||
                !stack.compoundBody || !stack.compoundBody.storable || stack.compoundBody.storable.IsInStorage ||
                new[]{offlineCoin,secondOfflineCoin}.Any(coin => !coin.gameObject.activeInHierarchy ||
                    !coin.IsMultiGrabChild || coin.parentMultiGrab != stack || !stack.children.Contains(coin) ||
                    coin.Storable.IsInStorage || coin.interactable.Root != stack.compoundBody.storable.interactable))
                throw new System.InvalidOperationException("Offline pair lost its shared body or remained in storage.");
            if (HandStackTrial)
            {
                if (HeldStack(player.RightInteractionHand) != stack)
                    throw new System.InvalidOperationException("Offline pair lost the original grip.");
                DownedFireGate.Release(player.RightInteractionHand);
            }
            else if (stack.compoundBody.storable.interactable.IsBeingHeld ||
                (PocketStackTrial && (slots[2].Occupied || slots[3].Occupied)))
                throw new System.InvalidOperationException("The offline pair or its old pocket remained occupied.");
            Debug.Log($"[Stack] PASS retained only the two offline coins in one stack seeds={firstOfflineSeed},{secondOfflineSeed}");
        }

        private Throwable AddTrialCoin(bool offline,bool gridOnly=false)
        {
            var obj = Items.SpawnItem(trialCoinDef,player.Head.position+Vector3.up,Quaternion.identity);
            var coin = obj.GetComponent<Throwable>();
            var serial = obj.GetComponent<SerializableObjectRoot>();
            Debug.Log($"[Stack] {trialCoinDef.name} seed={serial.InstanceSeed} offline={offline} simple={SimpleLoot(obj,trialCoinDef)}");
            if ((HandStackTrial || TravelHands) && coin && coin.multiGrabProfile)
            {
                coin.interactable.disableHandlingAudio.Set(60);
                if (offline) firstCoin.parentMultiGrab.AddChild(coin,false);
            }
            else if (!gridOnly && (PocketStackTrial || RestartStacks) && coin && coin.multiGrabProfile)
            {
                if (!trialStackPocket)
                    trialStackPocket = mounts.Take(18).FirstOrDefault(p => p && !p.Occupied && p.CanStore(coin.Storable));
                if (!trialStackPocket || !trialStackPocket.CanStore(coin.Storable))
                    throw new System.InvalidOperationException("No eligible coin pocket.");
                trialStackPocket.Store(coin.Storable,false);
            }
            else if (!coin || !coin.multiGrabProfile || !trialStackGrid.DumpStore(coin.Storable,false))
                throw new System.InvalidOperationException("Trial coin did not fit.");
            return coin;
        }
        private Interactable offlineHandItem;
        private int offlineSeed;
        private bool checkedOffline;

        internal void ChangeTrialPack(bool reconnected)
        {
            if (checkedOffline) return;
            MagazineSwapTrial(reconnected);
            AttachmentSwapTrial(reconnected);
            string mode = System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_DRAW_TETHER");
            bool offlinePickup = HarnessTrial && mode is "Left" or "Swap";
            if (!reconnected)
            {
                if (offlineLoot) return;
                var def = catalog.TrialItem("extref://footlong.base/MetalContainer_Small");
                var loot = Items.SpawnItem(def,player.Head.position+Vector3.up,Quaternion.identity);
                offlineLoot = loot.GetComponent<Storable>();
                offlineSeed = loot.GetComponent<SerializableObjectRoot>().InstanceSeed;
                var grids = slots[4].GetMainStored().GetComponentsInChildren<GridStorage>(true);
                if (!grids.Any(grid => grid.DumpStore(offlineLoot,false)) || !offlineLoot.IsInStorage)
                    throw new System.InvalidOperationException("Offline loot did not fit in trial pack.");
                Debug.Log($"[Disconnect] Added offline loot seed={offlineSeed}");
                if (trialCoinDef)
                {
                    offlineCoin = AddTrialCoin(true);
                    if (!offlineCoin.IsMultiGrabChild || offlineCoin.parentMultiGrab != firstCoin.parentMultiGrab ||
                        offlineCoin.parentMultiGrab.children.Count != 3)
                        throw new System.InvalidOperationException("Offline coin failed to join the original pair.");
                    if (StackRemainderTrial) AddTrialRemainder();
                }
                if (offlinePickup)
                {
                    var hand = player.RightInteractionHand;
                    if (mode == "Swap")
                    {
                        var left = player.LeftInteractionHand;
                        if (PersonalHand(hand) != trialWeapon || left.IsHoldingSomething)
                            throw new System.InvalidOperationException("Wrong hands before offline transfer.");
                        DownedFireGate.Release(hand);
                        var root = trialWeapon.Root;
                        var stored = root.GetComponent<Storable>();
                        if (stored.IsInStorage) stored.inStorage.Remove(stored);
                        left.ForceGrab(root,trialWeapon.GetComponent<FirearmBase>().mainGrip);
                        left.doNotDrop.Set(60);
                        if (PersonalHand(left) != trialWeapon || !stored.IsHarnessed)
                            throw new System.InvalidOperationException("Failed to transfer tethered gun while offline.");
                        Debug.Log("[Disconnect] PASS moved tethered pistol from right to left while offline.");
                    }
                    if (hand.IsHoldingSomething) throw new System.InvalidOperationException("Expected free right hand.");
                    offlineHandItem = Items.SpawnItem(def,hand.ControllerRefTransform().position,Quaternion.identity)
                        .GetComponent<Interactable>();
                    offlineHandItem.disableHandlingAudio.Set(60);
                    hand.ForceGrab(offlineHandItem);
                    hand.doNotDrop.Set(60);
                    if (PersonalHand(hand) != offlineHandItem)
                        throw new System.InvalidOperationException("Failed to grab offline item.");
                    Debug.Log($"[Disconnect] Offline hand seed={offlineHandItem.GetComponent<SerializableObjectRoot>().InstanceSeed}");
                }
                return;
            }
            if (!offlineLoot || offlineLoot.IsInStorage || !offlineLoot.gameObject.activeInHierarchy ||
                offlineLoot.GetComponent<SerializableObjectRoot>().InstanceSeed != offlineSeed ||
                slots[4].Occupied || slots[4].IsHarnessing || trialPackLoot)
                throw new System.InvalidOperationException("Unconfirmed loot lost or original backpack still present.");
            if (HarnessTrial)
            {
                foreach (int i in new[]{0,2,3})
                    if (slots[i].Occupied || slots[i].IsHarnessing)
                        throw new System.InvalidOperationException("Original wearable still tethered " + i);
                Debug.Log("[Disconnect] PASS released wearable tethers.");
            }
            if (offlinePickup)
            {
                var hand = player.RightInteractionHand;
                if (!offlineHandItem || PersonalHand(hand) != offlineHandItem || player.LeftInteractionHand.IsHoldingSomething)
                    throw new System.InvalidOperationException("Reconnect changed the wrong hand.");
                Debug.Log("[Disconnect] PASS right hand kept offline pickup after left pistol removal.");
                DownedFireGate.Release(hand);
            }
            if (StackRemainderTrial) CheckTrialRemainder();
            else if (trialCoinDef)
            {
                if (firstCoin || secondCoin || !offlineCoin || !offlineCoin.gameObject.activeInHierarchy ||
                    offlineCoin.IsMultiGrabChild || offlineCoin.Storable.IsInStorage)
                    throw new System.InvalidOperationException("Confirmed stack originals or missing offline coin.");
                if (HandStackTrial && PersonalHand(player.RightInteractionHand) != offlineCoin.interactable)
                    throw new System.InvalidOperationException("Offline coin lost hand grip.");
                Debug.Log("[Stack] PASS retained only the offline coin.");
                if (HandStackTrial) DownedFireGate.Release(player.RightInteractionHand);
            }
            checkedOffline = true;
            Debug.Log("[Disconnect] PASS retained offline loot and released pack tether.");
        }

        private void EquipTrialPack()
        {
            var mag = Items.SpawnItem(catalog.TrialItem("extref://footlong.base/M1911A1_7rd_Magazine"),
                player.Head.position+Vector3.up,Quaternion.identity);
            var ammo = catalog.TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911");
            if (!mag.GetComponent<Magazine>().LoadWithRound(ammo,2)) throw new System.InvalidOperationException("Trial pack ammo.");
            var stored = mag.GetComponent<Storable>();
            trialPackMag = stored.interactable;
            if (!slots[4].Occupied)
            {
                foreach (var def in ContentLoadManager.GetAssetsOfType<ItemDef>())
                {
                    if (!def || !def.TryGetProperty<ItemWearableDef>(out var wear) || (int)wear.slot != 4 ||
                        !catalog.TryGetId(def,out _)) continue;
                    var obj = Items.SpawnItem(def,player.Head.position+Vector3.up,Quaternion.identity);
                    var pack = obj.GetComponent<Storable>();
                    Debug.Log($"[Disconnect] Pack candidate {def.name} components={string.Join(",",pack.GetComponent<SerializableObjectRoot>().Components.Select(c => c.Target?.GetType().Name))}");
                    if (SupportedWear(pack,4,out _) && pack.GetComponentInChildren<GridStorage>(true))
                    {
                        slots[4].Store(pack,false);
                        break;
                    }
                    Object.Destroy(obj);
                }
            }
            var equipped = slots[4].GetMainStored();
            var grids = equipped.GetComponentsInChildren<GridStorage>(true);
            if (!grids.Any(grid => grid.DumpStore(stored,false)))
                throw new System.InvalidOperationException("No backpack grid for trial magazine.");
            var defLoot = catalog.TrialItem("extref://footlong.base/MetalContainer_Small");
            var loot = Items.SpawnItem(defLoot,player.Head.position+Vector3.up,Quaternion.identity);
            trialPackLoot = loot.GetComponent<Interactable>();
            var serial = loot.GetComponent<SerializableObjectRoot>();
            Debug.Log($"[Disconnect] Pack loot {defLoot.name} seed={serial.InstanceSeed} components={serial.Components.Length} simple={SimpleLoot(loot,defLoot)}");
            if (!grids.Any(grid => grid.DumpStore(loot.GetComponent<Storable>(),false)))
                throw new System.InvalidOperationException("No backpack grid for trial loot.");
            if (RestartStacks || PocketStackTrial || (StackRemainderTrial && !HandStackTrial) ||
                System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_STACK") == "1")
            {
                trialCoinDef = ContentLoadManager.GetAssetsOfType<ItemDef>().First(d =>
                    d && d.TryGetProperty<ItemMoneyDef>(out var money) && money.Denomination == 1);
                trialStackGrid = grids.OrderBy(g => g.StoredCount).First();
                firstCoin = AddTrialCoin(false);
                secondCoin = AddTrialCoin(false);
                if (!firstCoin.IsMultiGrabChild || firstCoin.parentMultiGrab != secondCoin.parentMultiGrab)
                    throw new System.InvalidOperationException("Two coins did not stack.");
                Debug.Log(trialStackPocket ? "[Stack] PASS two candidates in pocket " + trialStackPocket.name :
                    "[Stack] PASS two confirmed candidates in one grid cell.");
                if (RestartStacks)
                {
                    var a = AddTrialCoin(false,true);
                    var b = AddTrialCoin(false,true);
                    if (!a.IsMultiGrabChild || a.parentMultiGrab != b.parentMultiGrab ||
                        a.parentMultiGrab == firstCoin.parentMultiGrab)
                        throw new System.InvalidOperationException("Missing second stack in backpack.");
                }
            }
        }

        private static bool HarnessTrial => System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HARNESS") == "1";

        internal static void PrepareDesktopHands(Player player)
        {
            // Desktop hands can skip VelocityEstimator.OnEnable. Native melee
            // contacts still read the sample buffers when the held items touch.
            foreach (var h in new[] { player.LeftInteractionHand, player.RightInteractionHand })
            {
                var estimator = h.velocityEstimator;
                if (!estimator) continue;
                void Initialize(string name, int count)
                {
                    var field = HarmonyLib.AccessTools.Field(typeof(VelocityEstimator),name);
                    if (field.GetValue(estimator) == null) field.SetValue(estimator,new Vector3[count]);
                }
                Initialize("velocitySamples",estimator.velocityAverageFrames);
                Initialize("angularVelocitySamples",estimator.angularVelocityAverageFrames);
            }
        }

        internal static bool TravelHands => System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRAVEL_HANDS") == "1";
        private bool travelGrip;

        internal void CheckTravelHands(int stage,SharedItems shared)
        {
            PrepareDesktopHands(player);
            travelGrip = true;
            FLSceneManager.BeforeSceneExit += ReleaseTravelHands;
            trialCoinDef = ContentLoadManager.GetAssetsOfType<ItemDef>().First(d =>
                d && d.TryGetProperty<ItemMoneyDef>(out var money) && money.Denomination == 1);
            var hands = new[]{player.LeftInteractionHand,player.RightInteractionHand};
            foreach (var hand in hands)
            {
                if (stage == 0)
                {
                    if (hand.IsHoldingSomething) throw new System.InvalidOperationException("Occupied travel hand.");
                    var a = AddTrialCoin(false);
                    var b = AddTrialCoin(false);
                    MultiGrabInstance.Create(a.multiGrabProfile,new List<Throwable>{a,b},hand,false);
                }
                hand.doNotDrop.Set(120);
            }
            Gear(shared);
            for (int side=0; side<2; side++)
            {
                var group = HeldStack(hands[side]);
                if (!group || group.children.Count != 2)
                    throw new System.InvalidOperationException($"Missing stack in hand {side} at stage {stage}.");
                var seeds = new List<int>();
                for (int i=0; i<look.Count; i++)
                    if (look.StackSide(i) == side && group.children.Contains(pocketRoots[i].throwable))
                        seeds.Add(pocketRoots[i].GetComponent<SerializableObjectRoot>().InstanceSeed);
                seeds.Sort();
                Debug.Log($"[TravelHand] stage={stage} side={side} members={string.Join(",",seeds)}");
                if (seeds.Count != 2) throw new System.InvalidOperationException("Missing hand stack in outfit.");
            }
        }

        internal void ReleaseTravelHands()
        {
            if (!travelGrip) return;
            FLSceneManager.BeforeSceneExit -= ReleaseTravelHands;
            travelGrip = false;
            if (!player) return;
            foreach (var hand in new[]{player.LeftInteractionHand,player.RightInteractionHand})
                if (hand && HeldStack(hand)) DownedFireGate.Release(hand);
        }

        internal void DrawTetherTrial()
        {
            string mode = System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_DRAW_TETHER");
            if (!HandStackTrial && (!HarnessTrial || mode is not ("1" or "Left" or "Both" or "Swap"))) return;
            PrepareDesktopHands(player);
            if (HandStackTrial)
            {
                var right = player.RightInteractionHand;
                if (right.IsHoldingSomething) throw new System.InvalidOperationException("Trial hand occupied.");
                trialCoinDef = ContentLoadManager.GetAssetsOfType<ItemDef>().First(d =>
                    d && d.TryGetProperty<ItemMoneyDef>(out var money) && money.Denomination == 1);
                firstCoin = AddTrialCoin(false);
                secondCoin = AddTrialCoin(false);
                var bundle = MultiGrabInstance.Create(firstCoin.multiGrabProfile,
                    new List<Throwable>{firstCoin,secondCoin},right,false);
                right.doNotDrop.Set(60);
                if (!bundle || HeldStack(right) != bundle || bundle.children.Count != 2)
                    throw new System.InvalidOperationException("Trial grip failed.");
                Debug.Log("[Stack] PASS held two coins in right hand.");
                return;
            }
            bool left = mode == "Left";
            var hand = left ? player.LeftInteractionHand : player.RightInteractionHand;
            if (hand.IsHoldingSomething || !rightHolster || !rightHolster.Occupied)
                throw new System.InvalidOperationException("No free hand or holstered trial gun.");
            var stored = rightHolster.GetMainStored();
            rightHolster.Remove(stored);
            var grip = stored.interactable;
            grip.disableHandlingAudio.Set(60);
            var gun = trialWeapon.GetComponent<FirearmBase>();
            hand.ForceGrab(grip,gun.mainGrip);
            hand.doNotDrop.Set(60);
            if (mode == "Both")
            {
                var support = SharedItems.SupportPoint(gun.gameObject,gun.mainGrip);
                var off = player.LeftInteractionHand;
                if (!support || off.IsHoldingSomething) throw new System.InvalidOperationException("No free support grip.");
                off.ForceGrab(grip,support);
                off.doNotDrop.Set(60);
                if (PersonalHand(off) != trialWeapon || !support.IsBeingHeld || !gun.mainGrip.IsBeingHeld)
                    throw new System.InvalidOperationException("Two-handed trial grip failed.");
            }
            Gear();
            int index = Appearance.Capacity + (left || mode == "Both" ? 0 : 1);
            if (PersonalHand(hand) != trialWeapon || !rightHolster.IsHarnessing ||
                look.PocketMasks[3] != (1u << index))
                throw new System.InvalidOperationException($"Drawn tether missing, mask={look.PocketMasks[3]}.");
            Debug.Log($"[Disconnect] PASS drawn tether mode={mode} index={index}");
        }

        internal void EquipDisconnectTrial()
        {
            if (!slots[0].Occupied)
                slots[0].Store(Items.SpawnItem(catalog.TrialItem("extref://footlong.base/SosigHeadwear_HardHat"),
                    player.Head.position+Vector3.up,Quaternion.identity).GetComponent<Storable>(),false);
            trialHat = slots[0].GetMainStored();
            EquipTrialPistol();
            EquipTrialMagazine();
            EquipTrialPack();
            if (HarnessTrial)
            {
                foreach (int i in new[]{0,2,3})
                    if (!slots[i].SetHarnessed(slots[i].GetMainStored()) || !OwnTether(slots[i]))
                        throw new System.InvalidOperationException("Failed to tether trial wearable " + i);
                if (!rightHolster.SetHarnessed(rightHolster.GetMainStored()) || !OwnTether(rightHolster))
                    throw new System.InvalidOperationException("Failed to tether trial pistol.");
                Debug.Log("[Disconnect] PASS tethered hat, chest, belt and pistol.");
            }
            Gear();
            foreach (int i in new[]{2,3,4})
            {
                var stored = slots[i].GetMainStored();
                var components = stored.GetComponent<SerializableObjectRoot>().Components;
                Debug.Log($"[Disconnect] Rig slot={i} harness={slots[i].IsHarnessing} worn={look.Worn[i]} supported={SupportedWear(stored,i,out _)} mask={look.PocketMasks[i]} token={look.WearTokens[i]} components={string.Join(",",System.Array.ConvertAll(components,c => c.Target?.GetType().Name))}");
            }
            if (!SupportedWear(trialHat,0,out _)) throw new System.InvalidOperationException("Unsupported trial headwear.");
        }

        internal bool DropWear(SharedItems shared,int slot,uint content,int seed,TrackedPose head)
        {
            if (content == 0 || !catalog.TryGetValue(content,out var def) ||
                !def.TryGetProperty<ItemWearableDef>(out var wearable) || (int)wearable.slot != slot ||
                ItemWearableDef.IsCosmetic(wearable.slot)) return false;
            var point = new Vector3(head.X,head.Y,head.Z) + Vector3.down*(.1f + .09f*slot);
            var obj = Items.SpawnItem(def,point,Quaternion.identity);
            if (!obj) return false;
            var item = obj.GetComponent<Storable>();
            if (!SupportedWear(item,slot,out var root) || !shared.Deploy(item.interactable))
            {
                Object.Destroy(obj);
                return false;
            }
            root.InstanceSeed = seed;
            Debug.Log($"[Disconnect] Dropped wearable slot={slot} item={def.name} seed={seed}");
            return true;
        }
    }
}
