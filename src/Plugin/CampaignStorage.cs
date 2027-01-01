using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Footlong;
using Footlong.Serialization;
using Footlong.Content;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignStorage : IDisposable
    {
        private static CampaignStorage active;
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.stash");
        private readonly Dictionary<ulong, CampaignAccount> accounts = new Dictionary<ulong, CampaignAccount>();
        private readonly Dictionary<ulong, Guid> owners = new Dictionary<ulong, Guid>();
        private readonly PoseSession session;
        private readonly Wallets wallets;
        private readonly string slot;
        internal readonly CampaignStock Stock;
        internal CampaignOrders Orders { private get; set; }
        private readonly bool trial;
        internal OrderCreditTrial CreditTest { get; private set; }

        public CampaignStorage(PoseSession session, Wallets wallets, string directory, bool trial, RewardJournal.SessionBuffer rewardBuffer)
        {
            this.session = session;
            this.wallets = wallets;
            this.trial = trial;
            slot = directory;
            session.UploadScope = CampaignAccount.UploadScope(slot);
            CampaignAccount.RecoverTrade(directory);
            int recoveredTubes = CampaignAccount.RecoverTubes(directory);
            if (recoveredTubes > 0) Debug.Log($"[Tube] Recovered held extractions count={recoveredTubes}");
            Stock = new CampaignStock(directory);
            journal = new RewardJournal(slot,json => JsonConvert.DeserializeObject<Payout>(json),
                RewardAccount,RefreshReward,message => Debug.LogWarning("[Orders] " + message),rewardBuffer);
            session.ProfileJoined += Bind;
            if (OwnSaves.Active) StartDeliveries();
        }

        private string Folder(ulong player) => Path.Combine(slot, player == session.LocalId ? "host" : "guests");

        private HostExtraction hostExtraction;
        internal void RetryExtraction(long now) => hostExtraction?.Retry(now);

        private void Bind(ulong player, Guid profile)
        {
            var account = new CampaignAccount(Folder(player), profile);
            if (player == session.LocalId)
                hostExtraction = new HostExtraction(Folder(player), account, message => Debug.LogWarning("[Tube] " + message));
            LinkCash(player, account);
            wallets.Bind(player, account);
            accounts.Add(player, account);
            owners.Add(player, profile);
            currentPlayers[profile] = player;
            Debug.Log($"[Stash] Loaded host={player == session.LocalId} items={account.Stash.Count}");
        }

        private static CompoundObjectState Load(string record) =>
            JsonConvert.DeserializeObject<CompoundObjectState>(record, SaveManager.GetJsonSettings());

        private bool RepeatTrial => trial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REPEAT") == "1";

        internal static bool TradeParkEnabled => Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE") == "1" &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE_PARK") == "1";
        internal ulong TradeParkOwner { get; private set; }
        internal int TradeParkSeed { get; private set; }
        internal uint TradeParkHubId { get; private set; }
        internal ExtractedItem TradeParkSnapshot { get; private set; }
        private string tradeContainer, tradePistol;
        private bool tradeLockVerified;

        internal static int PriorTrialItems => CampaignTravel.FullTrial &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REPEAT") == "1" ? 1 : 0;

        public void OpenHub(CombatItems items, Player player, SharedItems shared, CampaignTransit transit, bool returning)
        {
            // Recovery leases name stash indices, including duplicates. Protect them
            // before Prepare and between retries until Arrived retires the checkpoint.
            // A deposit only appends and does not invalidate existing indices.
            bool Recovering() => transit.Requested && transit.Recovery != Guid.Empty;
            if (trial && Recovering() && CampaignTravel.RestartTrial)
                transit.ProbeMissingGuest(session);
            bool probing = false, probed = false;
            var initialized = new HashSet<Guid>();
            session.DescribeTrade = record => Describe(record,items);
            session.TradeRecord = (id,index) => !Recovering() && accounts.TryGetValue(id,out var account) &&
                index >= 0 && index < account.Stash.Count ? account.Stash[index] : null;
            session.SettleTrade = (seller,buyer,index,record,price) =>
            {
                if (Recovering()) return false;
                if (probing) throw new InvalidOperationException("Open mutation path during recovery.");
                Action<int> checkpoint = null;
                if (trial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE") == "1" &&
                    Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PURCHASE") == "write")
                    checkpoint = installed =>
                    {
                        if (installed != 1) return;
                        Debug.Log("[Trade] Seller installed, buyer staged.");
                        File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("RETUBED_COOP_PURCHASE_LAB"),
                            "committed"),"seller");
                        // The disposable host watcher interrupts this process at the decision boundary.
                        System.Threading.Thread.Sleep(10000);
                        throw new TimeoutException("Trade interruption watcher did not run.");
                    };
                if (!CampaignAccount.Trade(slot,wallets,seller,buyer,index,record,price,checkpoint)) return false;
                kept.Remove(record);
                if (trial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE") == "1")
                {
                    var from = new CampaignAccount(Folder(seller),owners[seller]);
                    var to = new CampaignAccount(Folder(buyer),owners[buyer]);
                    if (from.Stash.Count != 0 || from.Balance != 10 || to.Stash.Count != 2 ||
                        to.Balance != 20 || to.Stash[1] != record || Load(record).Objects.Count != 3)
                        throw new InvalidOperationException("Trade saved the wrong item or balance.");
                    Debug.Log("[Trade] PASS reopened both accounts and matched all three weapon parts");
                    if (TradeParkEnabled)
                    {
                        if (seller != session.LocalId || buyer == seller || TradeParkOwner != 0 ||
                            Load(to.Stash[0]).Objects[0].ItemDef.GetAsset() != items.TrialItem("extref://footlong.base/MetalContainer_Small"))
                            throw new InvalidOperationException("Unexpected trade park participants or buyer loadout.");
                        TradeParkOwner = buyer;
                        tradeContainer = to.Stash[0];
                        tradePistol = record;
                        TradeParkSeed = Load(record).Objects[0].InstanceSeed;
                    }
                }
                session.PublishBalances(wallets);
                return true;
            };
            session.MoveStashItem = (id, index, body, epoch, now) =>
            {
                if (index < 0)
                {
                    var held = shared.FindBody(body);
                    if (!held || shared.CurrentHolder(held, now) != id || !shared.Matches(held, epoch)) return false;
                    return Put(id, held, shared);
                }
                if (Recovering()) return false;
                if (probing) throw new InvalidOperationException("Open mutation path during recovery.");
                Vector3 point;
                if (id == session.LocalId)
                    point = player.RightInteractionHand.ControllerRefTransform().position;
                else
                {
                    if (!session.Tracks.TryGetValue(id, out var track) || now - track.ReceivedAt > 400)
                    {
                        if (trial && id == TradeParkOwner) Debug.Log("[TradePark] Refused withdrawal without fresh tracking.");
                        return false;
                    }
                    var pose = track.Latest.RightHand;
                    if (ItemLease.DistanceSquared(pose, track.Latest.Head) > 2.25f) return false;
                    point = new Vector3(pose.X, pose.Y, pose.Z);
                }
                if (trial) point = player.Head.position + Vector3.up * .35f +
                    Vector3.right * (id == session.LocalId ? -.45f : .45f);
                if (trial && TradeParkOwner != 0 && id == TradeParkOwner && index == 1 && !tradeLockVerified)
                {
                    var before = shared.TrialStashRoots();
                    using (accounts[id].LockDepositTrial())
                    {
                        try
                        {
                            Draw(id,index,shared,point);
                            throw new InvalidOperationException("Buyer withdrawal missed the account lock.");
                        }
                        catch (IOException) { }
                    }
                    VerifyTradeAccounts(false);
                    if (shared.Count != before.Length || before.Except(shared.TrialStashRoots()).Any())
                        throw new InvalidOperationException("Failed withdrawal changed shared roots.");
                    tradeLockVerified = true;
                    Debug.Log("[TradePark] PASS locked withdrawal preserved both accounts and all shared roots.");
                    return false;
                }
                return Draw(id, index, shared, point);
            };
            session.ReadStash = id =>
            {
                var account = accounts[id];
                bool seed = trial && !returning && initialized.Add(owners[id]);
                if (seed && RepeatTrial)
                {
                    if (account.Stash.Count != 1 || account.Balance != (id == session.LocalId ? 40 : 0) ||
                        Load(account.Stash[0]).Objects[0].ItemDef.GetAsset() != items.TrialItem("extref://footlong.base/MetalContainer_Small"))
                        throw new InvalidDataException("Prior extraction or wallet missing.");
                    Debug.Log($"[Stash] Reusing previous extraction host={id == session.LocalId} balance={account.Balance}");
                }
                if (seed && (!RepeatTrial || PriorTrialItems > 0))
                {
                    if (account.Stash.Count != PriorTrialItems) throw new InvalidOperationException("Unexpected starting stash.");
                    bool trading = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE") == "1";
                    var fixture = HandoffTrial.TravelTrial || (trading && id == session.LocalId) ? HandoffTrial.TravelPistol(items, player.Head.position) :
                        Items.SpawnItem(items.TrialItem("extref://footlong.base/MetalContainer_Small"),
                        player.Head.position, Quaternion.identity);
                    try
                    {
                        var state = ObjectSerialization.SaveObjectState(fixture);
                        Debug.Log($"[Stash] Fixture objects={state.Objects.Count} groups={state.Affixments.Count} supported={Supported(state)}");
                        account.Save(trading && id != session.LocalId ? 30 : account.Balance, JsonConvert.SerializeObject(state, SaveManager.GetJsonSettings()));
                        wallets.Refresh(id);
                        account = new CampaignAccount(Folder(id), owners[id]);
                        if (account.Stash.Count != PriorTrialItems+1) throw new InvalidDataException("Missing trial loadout.");
                    }
                    finally { shared.ConsumeAssembly(fixture.GetComponent<Interactable>()); }
                }
                var ids = new uint[account.Stash.Count];
                for (int i = 0; i < ids.Length; i++)
                {
                    var state = Load(account.Stash[i]);
                    if (Supported(state) &&
                        state.Objects[0].ItemDef.GetAsset() is ItemDef def) items.TryGetId(def, out ids[i]);
                }
                // Real callbacks, with a second stop before any side effect if the
                // guard regresses. Probe a nonempty guest stash on the reader only.
                if (!probed && trial && transit.Requested && CampaignTravel.RestartTrial && id != session.LocalId &&
                    ids.Length > 0 && FieldVendos.TrialProfile("Host"))
                {
                    probing = true;
                    try
                    {
                        if (!Recovering() || session.TradeRecord(id,0) != null ||
                            session.MoveStashItem(id,0,0,0,0) ||
                            session.SettleTrade(id,session.LocalId,0,account.Stash[0],0))
                            throw new InvalidOperationException("Unexpected open recovery stash.");
                    }
                    finally { probing = false; }
                    probed = true;
                    Debug.Log("[Transit] PASS refused withdrawal, listing and sale before recovery.");
                }
                return ids;
            };
        }

        // Only accept a single assembly. A multi-grab can contain unrelated items.
        private static bool Supported(CompoundObjectState state)
        {
            if (state == null || state.Objects.Count == 0) return false;
            if (state.Objects.Count == 1) return state.Affixments.Count == 0;
            if (state.Affixments.Count != 1 || state.Affixments[0].IsMultiGrab ||
                !(state.Objects[0].ItemDef.GetAsset() is ItemDef root) || !root.HasProperty<ItemFirearmDef>()) return false;
            var indices = state.Affixments[0].ObjectIndices;
            return indices != null && indices.OrderBy(i => i).SequenceEqual(Enumerable.Range(0,state.Objects.Count));
        }

        internal static bool Complete(Interactable root, int count)
        {
            if (!root) return false;
            if (!root.virtualRigidbody) return count == 1 && root.Rigidbody && !root.IsCompoundBody && root.throwable;
            var group = root.virtualRigidbody.parent;
            // The hinged or sliding barrel of some guns is a second body in the group.
            var barrel = ManualGun.BarrelBody(root.GetComponent<FirearmBase>());
            int own = group && barrel && group.childBodies.Contains(barrel) ? 1 : 0;
            if (count+own == 1) return !group;
            return group && group.root == root.virtualRigidbody && group.childBodies.Count == count+own &&
                group.childBodies.All(b => b && (b == barrel || b == group.root || b.GetComponent<Magazine>() || b.GetComponent<Attachment>()));
        }

        // Waits in that player's account until their game takes it in the Hub.
        internal bool SaveFor(ulong id, Interactable item, SharedItems shared)
        {
            try { return accounts.ContainsKey(id) && Put(id, item, shared); }
            catch (IOException error) { Debug.LogWarning("[Stash] Could not save an item. " + error.Message); return false; }
        }

        private bool Put(ulong id, Interactable held, SharedItems shared)
        {
            if (held.IsCompoundBody || !shared.CanStoreAssembly(held) || !held.TryGetComponent<Storable>(out _) ||
                !held.TryGetComponent<SerializableObjectRoot>(out _)) return false;
            var state = ObjectSerialization.SaveObjectState(held.gameObject);
            if (!Supported(state) || !Complete(held, state.Objects.Count)) return false;
            var account = accounts[id];
            var record = JsonConvert.SerializeObject(state, SaveManager.GetJsonSettings());
            if (!OwnSaves.Active) kept.Add(record); // Normal play moves it into the owner's inventory.
            account.Save(account.Balance, record);
            shared.ConsumeAssembly(held);
            Debug.Log($"[Stash] Stored shared item. objects={state.Objects.Count}");
            return true;
        }

        private CampaignAccount VerifyTradeAccounts(bool drawn, bool extracted = false)
        {
            var seller = session.LocalId;
            var from = new CampaignAccount(Folder(seller),owners[seller]);
            var to = new CampaignAccount(Folder(TradeParkOwner),owners[TradeParkOwner]);
            var buyer = accounts[TradeParkOwner];
            if (from.Stash.Count != 0 || from.Balance != 10 || accounts[seller].Stash.Count != 0 ||
                accounts[seller].Balance != 10 || buyer.Balance != 20 || to.Balance != 20 ||
                !to.Stash.SequenceEqual(buyer.Stash) || to.Stash.Count != (drawn && !extracted ? 1 : 2) ||
                to.Stash[0] != tradeContainer || (!drawn && to.Stash[1] != tradePistol) ||
                File.Exists(Path.Combine(slot,"trade.pending")))
                throw new InvalidDataException("Trade park account mismatch.");
            return to;
        }

        internal void ConfirmTradeGrip(SharedItems shared)
        {
            var root = shared.FindBody(TradeParkHubId);
            var snapshot = root ? PrivateExtraction.Capture(root.gameObject,shared.Catalog) : null;
            var saved = Load(tradePistol).Objects;
            if (snapshot?.Gun == null || snapshot.Seed != TradeParkSeed || snapshot.Gun.Mounts.Length != 1 ||
                snapshot.Gun.Chamber == 0 || snapshot.Gun.Fired || snapshot.Rounds?.Length != 3 ||
                snapshot.Rounds.Any(r => r.Fired) ||
                root.GetComponent<SerializableObjectRoot>().ItemDef.GetAsset() != saved[0].ItemDef.GetAsset() ||
                !saved.Skip(1).Any(o => o.InstanceSeed == snapshot.Gun.MagazineSeed &&
                    o.ItemDef.GetAsset() == shared.Catalog[snapshot.Gun.Magazine]) ||
                !saved.Skip(1).Any(o => o.InstanceSeed == snapshot.Gun.Mounts[0].Seed &&
                    o.ItemDef.GetAsset() == shared.Catalog[snapshot.Gun.Mounts[0].Item]))
                throw new InvalidDataException("Traded pistol changed before departure.");
            TradeParkSnapshot = snapshot;
        }

        private bool Draw(ulong id, int index, SharedItems shared, Vector3 point)
        {
            var account = accounts[id];
            if (index < 0 || index >= account.Stash.Count) return false;
            var state = Load(account.Stash[index]);
            if (!Supported(state)) return false;
            var objects = ObjectSerialization.RestoreObjects(state, point, Quaternion.identity);
            if (objects == null) return false;
            var item = objects.Length != 0 && objects[0] ? objects[0].GetComponent<Interactable>() : null;
            if (objects.Length != state.Objects.Count || !Complete(item, objects.Length) ||
                objects.Any(o => !o) || !shared.Deploy(item))
            {
                Debug.LogWarning($"[Stash] Incomplete restore expected={state.Objects.Count} got={objects.Length} group={item?.virtualRigidbody?.parent?.childBodies.Count}");
                foreach (var obj in objects) if (obj) UnityEngine.Object.Destroy(obj);
                return false;
            }
            try { account.Remove(index); }
            catch { shared.ConsumeAssembly(item); throw; }
            if (trial && TradeParkOwner != 0 && id == TradeParkOwner && index == 1)
            {
                VerifyTradeAccounts(true);
                if (!tradeLockVerified || TradeParkHubId != 0 || shared.LooseId(item) == 0 ||
                    item.GetComponent<SerializableObjectRoot>().InstanceSeed != TradeParkSeed)
                    throw new InvalidOperationException("Unexpected buyer withdrawal.");
                TradeParkHubId = shared.LooseId(item);
                Debug.Log($"[TradePark] PASS withdrawal retry id={TradeParkHubId} seed={TradeParkSeed}");
            }
            else if (trial && new CampaignAccount(Folder(id), owners[id]).Stash.Count != PriorTrialItems)
                throw new InvalidOperationException("Missing stash debit.");
            Debug.Log("[Stash] Public Hub withdrawal host=" + (id == session.LocalId));
            return true;
        }

        public void BeginFacility()
        {
            session.DescribeTrade = null;
            session.TradeRecord = null;
            session.SettleTrade = null;
            session.ReadStash = null;
            session.MoveStashItem = null;
            if (trial)
            {
                CreditTest?.Dispose();
                CreditTest = new OrderCreditTrial();
            }
            if (active == this) return;
            active = this;
            patch.Patch(AccessTools.Method(typeof(Facility), "ExtractLoot"),
                prefix: new HarmonyMethod(typeof(CampaignStorage), nameof(Before)),
                postfix: new HarmonyMethod(typeof(CampaignStorage), nameof(After)));
        }

        private static void Before(List<CompoundObjectState> ___extractedLoot, out int __state)
        {
            __state = ___extractedLoot.Count;
        }

        private static void After(List<CompoundObjectState> ___extractedLoot, int __state)
        {
            if (active == null || __state >= ___extractedLoot.Count) return;
            var added = ___extractedLoot.GetRange(__state, ___extractedLoot.Count - __state);
            active.Append(active.session.LocalId, added);
        }

        internal CompoundObjectState ReopenTrialWithdrawal(ulong player, bool traded = false)
        {
            if (!trial) throw new InvalidOperationException("Trial account required.");
            if (traded)
            {
                if (player != TradeParkOwner || !blockedTrialWrite || TradeParkSnapshot == null)
                    throw new InvalidOperationException("Missing purchased weapon or failed save proof.");
                var saved = Load(VerifyTradeAccounts(true,extracted:true).Stash[1]);
                if (saved.Objects.Count != 3 || saved.Objects[0].InstanceSeed != TradeParkSeed ||
                    saved.Objects[0].ItemDef.GetAsset() != Load(tradePistol).Objects[0].ItemDef.GetAsset())
                    throw new InvalidDataException("Wrong weapon credited to buyer.");
                return saved;
            }
            var account = new CampaignAccount(Folder(player), owners[player]);
            return Load(account.Stash.Single());
        }

        private bool blockedTrialWrite;
        private readonly Dictionary<uint,string> heldTubes = new();

        internal void CancelTube(uint id)
        {
            if (!heldTubes.TryGetValue(id,out var held)) return;
            // Never return a physical copy until its pending recovery is gone.
            File.Delete(held);
            heldTubes.Remove(id);
        }

        internal bool HeldTube(uint id) => heldTubes.ContainsKey(id);

        public bool TryExtractGuest(ulong player, uint id, Interactable item, long now, bool traded = false, Action staged = null, Action installed = null)
        {
            // Save the original host object, never a serialized graph supplied by a peer.
            var state = ObjectSerialization.SaveObjectState(item.gameObject, !item.GetComponent<FirearmBase>());
            if (!Supported(state) || (item.GetComponent<FirearmBase>() && !Complete(item,state.Objects.Count)))
                throw new InvalidDataException("Invalid guest extraction.");
            var account = accounts[player];
            int before = account.Stash.Count;
            Stock.RequireClean();
            bool lockedPurchase = false;
            try
            {
                bool block = trial && !blockedTrialWrite && (traded ||
                    Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SAVE_RETRY") == "1");
                using var locked = block ? account.LockExtractionTrial(false) : null;
                using var alternate = block && staged == null ? account.LockExtractionTrial(true) : null;
                lockedPurchase = traded && locked != null;
                Action checkpoint = null;
                if (staged != null)
                {
                    if (!lockedPurchase) throw new InvalidOperationException("Expected a blocked primary stage.");
                    checkpoint = () =>
                    {
                        locked.Dispose();
                        staged();
                    };
                }
                Append(player, new List<CompoundObjectState> { state },checkpoint,now,id);
                if (staged != null) throw new InvalidOperationException("Missed extraction interruption.");
            }
            catch (Exception error) when (account.Stash.Count == before &&
                (error is IOException || error is UnauthorizedAccessException || error is InvalidDataException))
            {
                if (traded)
                {
                    if (staged != null || !lockedPurchase || !(error is IOException) || player != TradeParkOwner) throw;
                    VerifyTradeAccounts(true);
                    if (installed != null) Orders.CheckBlockedFirearm();
                }
                if (trial && !blockedTrialWrite && (lockedPurchase || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SAVE_RETRY") == "1"))
                {
                    blockedTrialWrite = true;
                    Debug.Log("[Tube] PASS locked guest stash left extraction uncommitted.");
                }
                else Debug.LogWarning($"[Tube] Guest stash write failed. {error.Message}");
                return false;
            }
            if (blockedTrialWrite) Debug.Log("[Tube] PASS guest stash saved after retry.");
            if (RepeatTrial) Debug.Log($"[Tube] Guest extracted seed={state.Objects[0].InstanceSeed}");
            CancelTube(id);
            installed?.Invoke();
            // A listener failure after the durable deposit must not leave a second copy.
            try
            {
                bool probe = trial && traded && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE_OBJECTIVES") == "1";
                bool arms = trial && traded && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_ARMS_ORDER") == "1";
                Orders.CreditExtraction(player,state,now,probe ? CreditTest.TrialOrder : null,arms);
            }
            catch (Exception error) when (!trial) { Debug.LogException(error); }
            CreditTest?.VerifyTube(state.Objects.Count);
            return true;
        }

        internal void StageTravel(List<SharedItems.Carry> carried, int first)
        {
            foreach (var group in carried.Skip(first).GroupBy(c => c.Owner))
            {
                var account = accounts[group.Key];
                var entries = group.ToArray();
                var records = entries.Select(e => JsonConvert.SerializeObject(e.Saved,SaveManager.GetJsonSettings())).ToArray();
                var staged = account.StageTravel(records);
                for (int i=0; i<entries.Length; i++) entries[i].Checkpoint = staged[i];
                if (!trial) continue;
                var reopened = new CampaignAccount(Folder(group.Key),owners[group.Key]);
                if (!reopened.Stash.SequenceEqual(account.Stash) || reopened.Balance != account.Balance)
                    throw new InvalidDataException("Travel checkpoint reload failed.");
                for (int i=0; i<entries.Length; i++)
                {
                    var saved = Load(reopened.Stash[reopened.Stash.Count-entries.Length+i]);
                    if (saved.Objects.Count != entries[i].Saved.Objects.Count ||
                        saved.Objects[0].InstanceSeed != entries[i].Saved.Objects[0].InstanceSeed)
                        throw new InvalidDataException("Travel checkpoint lost assembly.");
                }
                Debug.Log($"[Carry] PASS durable travel checkpoint count={entries.Length}");
            }
        }

        internal void FinishTravel(SharedItems.Carry entry)
        {
            var account = accounts[entry.Owner];
            account.FinishTravel(entry.Checkpoint);
            if (!trial) return;
            var reopened = new CampaignAccount(Folder(entry.Owner),owners[entry.Owner]);
            if (reopened.Balance != account.Balance || !reopened.Stash.SequenceEqual(account.Stash))
                throw new InvalidDataException("Travel debit reload failed.");
            Debug.Log("[Carry] PASS durable travel debit");
        }

        private void Append(ulong player, List<CompoundObjectState> added, Action staged = null, long now = 0, uint tube = 0)
        {
            var account = accounts[player];
            var records = new string[added.Count];
            for (int i = 0; i < records.Length; i++)
                records[i] = JsonConvert.SerializeObject(added[i], SaveManager.GetJsonSettings());
            int before = account.Stash.Count;
            try
            {
                if (player == session.LocalId) account.Save(account.Balance,records);
                else
                {
                    Orders.PrepareFirearm(account,added.Single(),records.Single(),now);
                    try { account.SaveExtraction(records.Single(),staged); }
                    catch (Exception e) when (tube != 0 && account.Stash.Count == before &&
                        (e is IOException || e is UnauthorizedAccessException))
                    {
                        if (!heldTubes.ContainsKey(tube))
                        {
                            try { heldTubes.Add(tube,account.HoldTube(slot,records.Single())); }
                            catch (Exception unavailable) when (HostExtraction.SaveError(unavailable))
                            {
                                Debug.LogWarning("[Tube] Recovery storage unavailable. Keep the host open.");
                            }
                        }
                        throw;
                    }
                }
            }
            catch (Exception error) when (player == session.LocalId && account.Stash.Count == before && HostExtraction.SaveError(error))
            {
                hostExtraction.Defer(records);
                Debug.LogWarning($"[Tube] Host stash write deferred. {error.Message}");
                return;
            }
            if (!trial) return;
            var reopened = new CampaignAccount(Folder(player), owners[player]);
            if (reopened.Balance != account.Balance || reopened.Stash.Count != account.Stash.Count)
                throw new InvalidDataException("Co-op account reload mismatch.");
            for (int i = 0; i < records.Length; i++)
            {
                var json = reopened.Stash[reopened.Stash.Count - records.Length + i];
                var saved = JsonConvert.DeserializeObject<CompoundObjectState>(json, SaveManager.GetJsonSettings());
                if (json != records[i] || saved.Objects.Count != added[i].Objects.Count ||
                    saved.Objects[0].InstanceSeed != added[i].Objects[0].InstanceSeed ||
                    saved.Objects[0].ItemDef.GetAsset() != added[i].Objects[0].ItemDef.GetAsset())
                    throw new InvalidDataException("Co-op stash item reload mismatch.");
            }
            Debug.Log($"[Stash] PASS reload host={player == session.LocalId} items={reopened.Stash.Count}");
        }

        public void VerifyHost(CombatItems items, Vector3 position)
        {
            if (!trial) throw new InvalidOperationException("Account fixture requires a disposable profile.");
            var id = session.LocalId;
            var host = accounts[id];
            if (host.Stash.Count != PriorTrialItems || host.Balance != (RepeatTrial ? 40 : 0)) throw new InvalidOperationException("Unexpected host state.");
            var fixture = Items.SpawnItem(items.TrialItem("extref://footlong.base/MetalContainer_Small"),
                position, Quaternion.identity);
            try
            {
                int intended = 0;
                if (RepeatTrial)
                {
                    // Leave a second, visually identical item loose in the facility.
                    // Only the original goes through the native extraction path.
                    var abandoned = Items.SpawnItem(items.TrialItem("extref://footlong.base/MetalContainer_Small"),
                        position + Vector3.forward * 1.5f, Quaternion.identity);
                    intended = fixture.GetComponent<SerializableObjectRoot>().InstanceSeed;
                    int loose = abandoned.GetComponent<SerializableObjectRoot>().InstanceSeed;
                    if (intended == loose) throw new InvalidDataException("Ambiguous trial extraction identities.");
                    Debug.Log($"[Tube] Host extracting seed={intended} abandoned={loose}");
                }
                bool lockHost = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HOST_RETRY") == "1";
                using (var locked = lockHost ? new FileStream(Path.Combine(Folder(id),owners[id].ToString("N")+".account.new"),
                    FileMode.OpenOrCreate,FileAccess.Write,FileShare.None) : null)
                {
                    Singleton<Facility>.I.ExtractLoot(new List<Storable> { fixture.GetComponent<Storable>() });
                    if (lockHost && (host.Stash.Count != PriorTrialItems || hostExtraction.Count != 1))
                        throw new InvalidOperationException("Expected deferred host stash.");
                }
                if (lockHost)
                {
                    hostExtraction = new HostExtraction(Folder(id), host, message => Debug.LogWarning(message));
                    if (hostExtraction.Count != 0 || host.Stash.Count != PriorTrialItems+1 ||
                        Load(host.Stash[PriorTrialItems]).Objects[0].ItemDef.GetAsset() != items.TrialItem("extref://footlong.base/MetalContainer_Small"))
                        throw new InvalidDataException("Missing recovered host item.");
                    Debug.Log("[Tube] PASS locked host stash recovered from disk.");
                }
                if (host.Stash.Count != PriorTrialItems+1 || (!RepeatTrial && (!wallets.Deposit(id, uint.MaxValue, 50) ||
                    wallets.Withdraw(id, 30, () => false) || !wallets.Withdraw(id, 10, () => true))))
                    throw new InvalidOperationException("Host storage fixture failed.");
                var reopened = new CampaignAccount(Folder(id), owners[id]);
                if (reopened.Balance != 40 || reopened.Stash.Count != PriorTrialItems+1 || !reopened.Stash.SequenceEqual(host.Stash))
                    throw new InvalidDataException("Host wallet changed stash.");
                if (RepeatTrial && Load(reopened.Stash[PriorTrialItems]).Objects[0].InstanceSeed != intended)
                    throw new InvalidDataException("Wrong host extraction identity.");
                Debug.Log("[Stash] PASS native host extraction and saved wallet=40");
            }
            finally { UnityEngine.Object.Destroy(fixture); }
        }

        public void Dispose()
        {
            CreditTest?.Dispose();
            CreditTest = null;
            blockedReward?.Dispose();
            session.ProfileJoined -= Bind;
            if (active != this) return;
            active = null;
            patch.UnpatchSelf();
        }
    }
}
