using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Net;
using BepInEx;
using Footlong;
using Footlong.PortCompat;
using UnityEngine;
using UnityEngine.SceneManagement;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace RetubedCoop
{
    [BepInDependency(CampaignTravel.ShuffleId, BepInDependency.DependencyFlags.SoftDependency)]
    // The mod had this ID up to 0.3.2. Both hook the same game code.
    [BepInIncompatibility("org.retubed.coop")]
    [BepInPlugin("lionmanofgod.coop", "Multiplayer by LionManOfGod", "0.57.6")]
    public sealed partial class PresencePlugin : BaseUnityPlugin
    {
        private readonly Stopwatch clock = new Stopwatch();
        private readonly Dictionary<ulong, Transform[]> avatars = new Dictionary<ulong, Transform[]>();
        private readonly Dictionary<ulong, HeldGunView[]> guns = new Dictionary<ulong, HeldGunView[]>();
        private readonly List<ulong> removed = new List<ulong>();
        private AvatarSource appearance;
        private readonly GearRecoveryPrompt recoveryPrompt = new GearRecoveryPrompt();
        private bool trialLook, capturedLook, sawDraw;
        private readonly Dictionary<ulong, PlayerView> viewsByPlayer = new Dictionary<ulong, PlayerView>();
        private PoseSession session;
        private PoseSession simulated;
        private RoomDifficulty difficulty;
        private CampaignTravel campaign;
        private readonly RewardJournal.SessionBuffer rewardBuffer = new();
        private CampaignStorage storage;
        private CampaignOrders orders;
        private OrderCredit orderCredit;
        private OrderDeliveries deliveries;
        private OrderGreetings greetings;
        private OrderRewards rewards;
        private PersonalRewards personal;
        private OwnRewards ownRewards;
        private int ownSlot;
        private bool rewardTriggered;
        private string StoreRestart => smoke && pair && campaign != null ? Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PURCHASE") : null;
        private bool ReadSecondDelivery => smoke && pair && campaign != null &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GIVE") == "threat2-read";
        private string PayoutRestart => smoke && pair && campaign != null ? Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PAYOUT") : null;
        private bool RewardTrial => smoke && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REWARD") == "1";
        private CampaignWrist wrist;
        private HubNpc hubNpc;
        private WorkOrderManager.WorkOrderSaveData beforeGuest;
        private readonly List<SharedItems.Carry> carried = new List<SharedItems.Carry>();
        private StashPanel stashPanel;
        private uint sequence;
        private long nextSend;
        private int sceneHandle;
        private bool smoke;
        private bool pair;
        private ThirdTrial third;
        private bool PassiveObserver => third?.Passive == true;
        private long pauseAt;
        private long resumeAt;
        private long resumedPackets;
        private bool sawDisconnect;
        private bool DisconnectTrial => smoke && session.Playing &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_DISCONNECT") == "1";
        private bool guest;
        private readonly Dictionary<ulong, RemoteTarget> targets = new Dictionary<ulong, RemoteTarget>();
        private ProximityVoice voice;
        private VoicePage voicePage;
        private bool appFocused = true, appPaused;
        private PingTrial pingTrial;
        private PingDisplay pings;
        private SharedItems shared;
        private Wallets wallets = new Wallets();
        private SharedAtms bank;
        private SharedStores stores;
        private SandboxItems sandboxItems;
        private HubInventory hubInventory;
        private HubLoans hubLoans;
        private Handovers handovers;
        private LevelRecycler recycler;
        private bool bankingTrial;
        private bool TradeTrial => smoke && pair && campaign != null && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE") == "1";
        private bool CashRestart => StoreRestart == "write" && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_CASH") == "1";
        private HandoffTrial handoff;
        private ReviveTrial revive;
        private ThreatTrial trial;
        private ReturnFireTrial reply;
        private EnemyReplication enemies;
        private FacilityDrones drones;
        private GuestFire fire;
        private CombatItems items;
        private bool combat;
        private bool combatTest;
        private bool captured;
        private Squad squad = new Squad();
        private Squad.Member local;
        private DownedFireGate gate;
        private NativeHealing nativeHealing;
        private HealingTrial healingTrial;
        private EffectTrial effectTrial;
        private GunTrial gunTrial;
        private InfiniteAmmo ammo;
        private GuestQuadDamage quadDamage;
        private Life appliedPhase;
        private MaterialPropertyBlock tint;
        private uint? appliedRevision;
        private long lastReport;
        private long lastHealthSend;
        private long confirmedHitAt;
        private long lastAppliedAt;
        private readonly Dictionary<ulong, HealthSnapshot> health = new Dictionary<ulong, HealthSnapshot>();
        private Player player;
        private BlastDisplay blasts;
        private Material markerMaterial;

        private SceneCleanup cleanup;

        private bool shopTrial, shopReader, shopObserver;
        private HubManager shopHub;
        private uint? nativeShopMask;
        private HubNpc.GuestShops guestProjection;
        private bool overlayTrial, menuShops;
        private long menuShopWaitUntil;
        private bool MenuShopHub => menuShops && session != null && !session.Playing && !session.Sandbox &&
            !session.Returning && !session.CampaignSeed.HasValue && campaign?.Rejoining == null;
        private HostMerchantFlags hostFlags;

        private void InstallShopTrial()
        {
            if (!pair || !smoke || menu || launchId == Guid.Empty ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HUB_SHOPS") != launchId.ToString("D")) return;
            string selected = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SHOP_RESCUED");
            if (string.IsNullOrEmpty(selected)) return; // Census-only run.
            string target = Environment.GetEnvironmentVariable("RETUBED_COOP_HOST");
            shopReader = !string.IsNullOrEmpty(target);
            bool independent = selected is "slot" or "empty";
            if (lostHostTrial || !string.IsNullOrEmpty(RejoinTrial) ||
                !FieldVendos.TrialProfile(shopReader ? "Guest" : "Host") ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_BIND") != "127.0.0.1" ||
                shopReader && target != "127.0.0.1" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_SLOT") != "1" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_RESUME") == "1" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GIVE") != "hidden" ||
                independent != (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HOST_STOCK") == "1") ||
                !independent && selected is not ("guest" or "host"))
                throw new InvalidOperationException("Invalid disposable shop trial.");
            for (var dir = new DirectoryInfo(profileFolder); dir != null; dir = dir.Parent)
                if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Unexpected shop trial profile directory.");
            var purchase = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PURCHASE");
            if (!string.IsNullOrEmpty(purchase))
            {
                var evidence = new DirectoryInfo(Path.Combine(new DirectoryInfo(profileFolder).Parent.Parent.Parent.FullName,
                    "purchase-" + launchId.ToString("D")));
                if (purchase != "read" || selected != "slot" ||
                    Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_STORE") != "0" ||
                    Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SHOP_COLD") != launchId.ToString("D") ||
                    !evidence.Exists || (evidence.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    !string.Equals(evidence.FullName,Environment.GetEnvironmentVariable("RETUBED_COOP_PURCHASE_LAB"),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Invalid projected shop replay.");
            }
            shopTrial = true;
            overlayTrial = independent && !shopReader;
            if (overlayTrial || shopReader)
            {
                HubShopRuntime.ObserveTrial(overlayTrial);
                shopObserver = true;
            }
        }

        private bool PrepareShopTrial()
        {
            if (returned || session.Playing || session.Sandbox || campaign.Transit.Requested ||
                campaign.Rejoining != null || hubNpc?.HiddenTest != true || guest != shopReader)
                throw new InvalidOperationException("Unexpected station in shop trial.");
            return PrepareShopHub();
        }

        private bool PrepareShopHub()
        {
            shopHub = UnityEngine.Object.FindFirstObjectByType<HubManager>();
            if (!shopHub || shopHub.gameObject.scene != SceneManager.GetActiveScene()) return false;
            if (!guest) return menuShops || overlayTrial || (nativeShopMask ??= HubShopRuntime.NativeVisibility(shopHub)).HasValue;
            if (GuestShopLifetime.Faulted || GuestShopLifetime.Pending)
                throw new InvalidOperationException("Unclean guest shop startup.");
            var shops = UnityEngine.Object.FindObjectsByType<Store>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                .Where(s => s && s.gameObject.scene == shopHub.gameObject.scene).ToArray();
            return shops.Length == 5 && shops.All(GuestShopLifetime.Ready) &&
                UnityEngine.Object.FindObjectsByType<StoreCheckOut>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                    .Where(t => t && t.gameObject.scene == shopHub.gameObject.scene).All(GuestShopLifetime.Idle);
        }

        private void ObserveOriginalHostShop(HubManager hub)
        {
            if (!overlayTrial || !shopHub || shopHub != hub || shopRestore != null)
                throw new InvalidOperationException("Invalid native host shop observation.");
            int nativeScene = hub.gameObject.scene.handle;
            InspectHubShops(nativeScene);
            BeginShopRestoreTrial(nativeScene,() => HostShopLifetime.ReadyForSales,RetireHostShopTrial);
        }

        private static bool RetireHostShopTrial()
        {
            if (HostShopLifetime.Faulted) throw new InvalidOperationException("Host shop lifetime fault.");
            return HubShopRuntime.DrainStopped();
        }

        private bool CheckShopView()
        {
            if (shopRestore == null || !shopHub || shopHub.gameObject.scene.handle != sceneHandle)
                throw new InvalidOperationException("Missing native shop observation.");
            if (!guest) return wrist.ShopMask.HasValue;
            if (GuestShopLifetime.Faulted || guestProjection == null)
                throw new InvalidOperationException("Guest shop projection unavailable.");
            return stores.GuestShopsReady && guestProjection.Apply(wrist.ShopMask);
        }

        private void Start() => Extras.Open(Config);

        private void Awake()
        {
            string key = Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION");
            RoomBrowser.OwnVersion = Info.Metadata.Version.ToString();
            Extras.OpenFirst(Config);
            GuideShirt.Open();
            Rescues.Open();
            LostTargets.Open(new HarmonyLib.Harmony("lionmanofgod.coop.targets"));
            GameSound.Open();
            Present.Open();
            RunSaves.Open();
            LooseItems.Open();
            Mirrors.Open();
            ExitLoot.Start();
            try
            {
                // The lab scripts name a session. Normal Play uses the chosen save.
                if (string.IsNullOrEmpty(key))
                {
                    key = OwnSaves.Begin();
                    PrepareOwnTrial();
                }
                string expected = Environment.GetEnvironmentVariable("RETUBED_COOP_DATA");
                if ((!RecompPaths.Redirected && !OwnSaves.Active) || string.IsNullOrEmpty(expected) ||
                    !string.Equals(Path.GetFullPath(expected), Path.GetFullPath(RecompPaths.PersistentDataPath),
                        StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Co-op requires isolated user data.");
                smoke = Environment.GetEnvironmentVariable("RETUBED_COOP_SMOKE") == "1";
                pair = smoke && Environment.GetEnvironmentVariable("RETUBED_COOP_PAIR") == "1";
                ShuffleRequirement.Verify();
                // A rule for every test: the headset is six feet above the floor.
                if (smoke || ownTrial != null || raidTrial != null) OwnFigure.TrialHeight = 1.83f;
                BindOptions();
                Clothes.Open(smoke || ownTrial != null ? Path.Combine(expected, "My clothes") : Path.Combine(Paths.ConfigPath, "RETUBED Co-op", "My clothes"));
                Friendship.Open(Path.Combine(expected, "RETUBED Co-op", "friends"));
                VoiceBank.Open(smoke || ownTrial != null ? Path.Combine(expected, "Voices") : Path.Combine(Paths.ConfigPath, "RETUBED Co-op", "Voices"));
                if (raidTrial == "bots") VoicesInTrial();
                PatchBump();
                if (ownTrial != null && raidTrial == "outfits" && RecompPaths.Redirected)
                    bumping.Patch(HarmonyLib.AccessTools.Method(typeof(Store), "Start"),
                        prefix: new HarmonyLib.HarmonyMethod(typeof(PresencePlugin), nameof(TrialStarterShop)));
                if (smoke)
                {
                    Application.runInBackground = true;
                    // The replacement guest measures real startup, including scene
                    // loading. Keep its native frame rate through that measurement.
                    if (ColdReturnTrial && RejoinTrial == "read" &&
                        Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SHORT_SLIDES") != "1")
                        Logger.LogInfo($"[ColdStart] Native frame limit {Application.targetFrameRate}, vSync {QualitySettings.vSyncCount}.");
                    else Application.targetFrameRate = 45;
                }
                launchId = Guid.Parse(key);
                PrepareLostHostTrial();
                cleanup = new SceneCleanup();
                profileFolder = expected;
                clock.Start();
                menu = Environment.GetEnvironmentVariable("RETUBED_COOP_MENU") == "1";
                InstallShopTrial();
                PrepareShopRepeat();
                // Observe native Store.Start before a direction is chosen.
                // Claim only the specific station connection in Connect.
                if (menu && !smoke)
                {
                    HubShopRuntime.ObserveMenu(launchId,profileFolder);
                    menuShops = shopObserver = true;
                }
                if (OwnSaves.Active)
                {
                    Logger.LogInfo("Co-op is ready. Use the multiplayer screen in the Hub with any save.");
                    return;
                }
                if (menu)
                {
                    if (smoke && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PRIVATE") == "1")
                        privateRoom = PrivateRoom.LoopbackTrial();
                    else if (!smoke && Environment.GetEnvironmentVariable("RETUBED_COOP_TAILSCALE") == "1")
                        privateRoom = new PrivateRoom(IPAddress.Parse(Environment.GetEnvironmentVariable("RETUBED_COOP_BIND")),
                            Environment.GetEnvironmentVariable("RETUBED_COOP_PEERS"));
                    PrepareColdReturn();
                    trialGuest = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RETUBED_COOP_HOST"));
                    return;
                }
                var local = IPAddress.Parse(Environment.GetEnvironmentVariable("RETUBED_COOP_BIND"));
                string target = Environment.GetEnvironmentVariable("RETUBED_COOP_HOST");
                var host = string.IsNullOrEmpty(target) ? null : new IPEndPoint(IPAddress.Parse(target), 28761);
                Connect(local, host, launchId, Environment.GetEnvironmentVariable("RETUBED_COOP_CAMPAIGN") == "1");
            }
            catch (Exception error) { Fail(error); }
        }

        private void Connect(IPAddress local, IPEndPoint host, Guid id, bool depart)
        {
            guest = host != null;
            if (!guest && ownTrial != null && raidTrial == "outfits" && RecompPaths.Redirected) HubNpc.ShopProjection.TrialKillSeller();
            if (shopTrial && (!depart || guest != shopReader || launchId != id || session != null || shopRestore != null))
                throw new InvalidOperationException("Shop trial needs one fresh pair.");
            uint room = RoomFingerprint() ^ (depart ? 0x434F4F50u : 0u);
            session = new PoseSession(id, room, new IPEndPoint(local, host == null ? 28761 : 0), host, privateRoom, internet ? EpicNet.Link(false, host == null) : null);
            session.Bundling = true;
            session.SetName(OwnRoomName);
            if (!guest) session.LeverPulled += OnLever;
            if (serving && !guest) session.BeServer();
            if (hop == null) hopped = false;
            TellMods();
            session.Identity = Friendship.Me;
            Reclaims.Begin(session);
            Reclaims.Said = said => message = said;
            var joined = session;
            Sharing.IsFriend = id => Friendship.Is(joined, id);
            session.SetFriendlyFire(friendlyFire.Value, clock.ElapsedMilliseconds, true);
            fairness?.Dispose();
            fairness = guest ? null : new FriendlyFire(Spares);
            third = ThirdTrial.Prepare(session,id,depart,pair,menu);
            difficulty = new RoomDifficulty(session, pair && depart &&
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_DIFFICULTY") == "1");
            if (depart)
            {
                session.CampaignEnabled = true;
                if (menuShops)
                {
                    HubShopRuntime.ClaimMenu(session,launchId,profileFolder);
                    if (guest) session.WatchMenuBoard();
                }
                else if (shopObserver) HubShopRuntime.ClaimTrial(session);
                string data = CampaignFolder();
                if (!int.TryParse(Environment.GetEnvironmentVariable("RETUBED_COOP_SLOT"), out int slot) ||
                    slot < 1 || slot > 99) throw new InvalidOperationException("Invalid co-op slot.");
                if (smoke && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE_AUDIT") == "1" &&
                    (slot != 1 || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PAYOUT") != "audit" ||
                    Environment.GetEnvironmentVariable("RETUBED_COOP_RESUME") == "1" ||
                    !FieldVendos.TrialProfile(guest ? "Guest" : "Host")))
                    throw new InvalidOperationException("Trade audit requires a fresh isolated pair.");
                if (!guest)
                {
                    string slotFolder = Path.Combine(data, "slot-" + slot);
                    storage = new CampaignStorage(session, wallets, slotFolder, smoke, rewardBuffer);
                    orders = new CampaignOrders(slotFolder, smoke, storage);
                    if (overlayTrial || menuShops)
                    {
                        hostFlags = new HostMerchantFlags(session);
                        if (overlayTrial) hostFlags.BeforeProjection = ObserveOriginalHostShop;
                        orders.MerchantFlags = hostFlags;
                    }
                }
                if (guest) session.RestorePosition = (head,height) =>
                {
                    // There is no last position yet. The respawner has the right one.
                    if (campaign?.Rejoining != null && campaign.Newcomer) return;
                    var feet = new Vector3(head.X,head.Y-height,head.Z);
                    var facing = Quaternion.Euler(0,new Quaternion(head.Qx,head.Qy,head.Qz,head.Qw).eulerAngles.y,0);
                    var actor = player ? player : Singleton<Player>.I;
                    actor.Teleport(feet,facing * Vector3.forward);
                    if (EarlyReturnTrial && resumeAt != 0) earlyAnchorAt = clock.ElapsedMilliseconds;
                    Logger.LogInfo("Returned to last tracked position.");
                };
                campaign = new CampaignTravel(session, guest, smoke, wallets,storage, sameScene?.Raid) { Third = third };
                if (hop != null) campaign.RestoreKit(hop.Kit);
                if (!smoke) campaign.Rest = TickRest;
                campaign.Ends = ShowTally;
                if (!guest) session.DescribeLevel = campaign.Place;
                var profile = CampaignAccount.Profile(data);
                if (OwnSaves.Active)
                {
                    ownSlot = SaveManager.CurrentProfileIndex;
                    session.OwnCash = OwnSaves.Cash;
                    session.HasDelivery = OwnSaves.Has;
                    var guard = session.Guard;
                    session.StoreDelivery = (delivery, record) => OwnSaves.Receive(delivery, record, guard);
                }
                session.SetProfile(profile,data);
                var transit = new CampaignTransit(guest ? data : Path.Combine(data,"slot-" + slot),
                    id, profile, storage, carried, squad, !guest && !returned &&
                    Environment.GetEnvironmentVariable("RETUBED_COOP_RESUME") == "1");
                campaign.Transit = transit;
                // A guest's own tasks keep paying that guest through the game.
                if (!OwnSaves.Active || !guest) rewards = new OrderRewards(session, storage, orders);
                if (OwnSaves.Active) ownRewards = new OwnRewards(guest ? session.Guard : null);
                else personal = new PersonalRewards(data);
                if (!guest) session.Departing += now =>
                {
                    orders?.Save(now, true);
                    handovers?.Depart();
                    if (session.StageNumber == 0 && transit.Recovery == Guid.Empty) { squad.FullHealth(); KeepHealth(); }
                    if (session.Sandbox) { hubLoans?.Depart(now); return; }
                    if (transit.Recovery == Guid.Empty) shared?.Pack(carried, now, storage);
                    hubLoans?.Depart(now);
                    squad.AdvanceStage(session.StageNumber);
                };
            }
            if (smoke && !pair && host == null && IPAddress.IsLoopback(local))
                simulated = new PoseSession(id, room, new IPEndPoint(local, 0), session.LocalEndpoint);
            combatTest = smoke && Environment.GetEnvironmentVariable("RETUBED_COOP_THREAT") == "1";
            combat = depart || combatTest || Environment.GetEnvironmentVariable("RETUBED_COOP_COMBAT") == "1";
            bankingTrial = pair && combat && Environment.GetEnvironmentVariable("RETUBED_COOP_BANK") == "1";
            if (pair && !combat) pingTrial = new PingTrial();
            if (pair && combat && !combatTest && Environment.GetEnvironmentVariable("RETUBED_COOP_REVIVE") == "1")
                revive = new ReviveTrial();
            if (pair && combat && !combatTest && Environment.GetEnvironmentVariable("RETUBED_COOP_HANDOFF") == "1")
                handoff = new HandoffTrial(Environment.GetEnvironmentVariable("RETUBED_COOP_PISTOL") == "1",
                    Environment.GetEnvironmentVariable("RETUBED_COOP_MAGAZINE") == "1");
            if (combatTest && pair && Environment.GetEnvironmentVariable("RETUBED_COOP_REPLY") == "1")
                reply = new ReturnFireTrial();
            if (combatTest && !guest)
                trial = new ThreatTrial();
            Logger.LogInfo(OwnSaves.Active ? $"Co-op connected with save slot {SaveManager.CurrentProfileIndex + 1}." :
                "Co-op ready with isolated data. Waiting for the Hub.");
        }

        private uint saidBuild;
        private uint RoomFingerprint()
        {
            // The halves are apart so that a refusal can say which one differs.
            // The game by the version it shows. Never by the ID of its file: RETUBED compiles the game on each PC, and the ID
            // depends on the .NET there. This mod by what it can play with, so that a small update keeps nobody out.
            string game = Application.unityVersion + "/" + Application.version;
            string identity = "Hub-v7/" + PosePacket.Version + "/" + RoomBrowser.Together;
            if (CampaignTravel.ShuffleAssembly is System.Reflection.Assembly shuffle)
                identity += "/Shuffle/PartyChips1/" + shuffle.ManifestModule.ModuleVersionId;
            if (menuShops) identity += "/HostShops";
            identity += "/KitHold1"; // Paid guests confirm their choice with the layout.
            identity += "/KeepFacility1"; // Earlier hosts expect every survivor to reload.
            identity += "/DoorLeaves1"; // Door damage and debris poses now identify the panel.
            uint build = RoomBrowser.Build(identity, game);
            if (saidBuild == build) return build;
            saidBuild = build;
            var head = Singleton<Player>.I;
            Debug.Log($"[Room] Multiplayer {Info.Metadata.Version}, protocol {PosePacket.Version}.{RoomBrowser.Together}. Game {Application.version}, Unity {Application.unityVersion}, room version {build:X8}. This PC's game file is {typeof(Player).Assembly.ManifestModule.ModuleVersionId}." +
                (ownTrial != null && head && head.Head && head.Playspace ? $" Headset {head.Head.position.y - head.Playspace.position.y:F2} m up." : ""));
            return build;
        }

        private bool sandboxReturn, returned, successfulReturn, testingWipe;
        private int levelShopsBefore;
        private long wipeAt, hubVerifiedAt;

        // A previous Hub can still own an async restock job. Keep the new
        // route bound to this exact destination, never the retired socket or scope.
        private (IPAddress Address,IPEndPoint Host,Guid Key,HubManager Hub,int Scene)? pendingShopReturn;

        // Disposable pair only. The watcher requests an actual socket closure
        // after a failed save and holds reconnection across further retries.
        private (IPAddress Address,IPEndPoint Host,Guid Key,string Gate,long Until)? taskReconnect;

        private void ReopenHub(long now)
        {
            // Let the destination finish activating before observing a later
            // scene transition as cancellation of its pending route.
            HubManager hub = null;
            if (menuShops)
            {
                if (FLSceneManager.IsLoadingNewScene) return;
                hub = UnityEngine.Object.FindFirstObjectByType<HubManager>();
                if (!hub || hub.gameObject.scene != SceneManager.GetActiveScene()) return;
            }
            if (!guest && !session.Sandbox && orders != null && !orders.TrySaveReturn(now))
            {
                message = "Waiting to save host tasks. Check storage and keep the game open.";
                return;
            }
            string gate = null;
            if (guest && smoke && pair && !menu && launchId != Guid.Empty &&
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TASK_OUTAGE") == launchId.ToString("D"))
            {
                if (!FieldVendos.TrialProfile("Guest") || !IPAddress.IsLoopback(session.HostEndpoint.Address))
                    throw new InvalidOperationException("Expected a disposable task outage guest.");
                gate = Path.Combine(Environment.GetEnvironmentVariable("RETUBED_COOP_DATA"), "task-disconnect");
                if (!File.Exists(gate)) return;
            }
            sandboxReturn = session.Sandbox;
            successfulReturn = session.Extracted;
            if (guest && !session.Sandbox) TakenItems.EndRun(session.Extracted || GotOut(session.LocalId));
            var key = session.ReturnSession;
            var address = session.LocalEndpoint.Address;
            var endpoint = session.HostEndpoint;
            waitingForRaid = guest && session.Raid;
            bool meets = Meets, follows = guest && session.WentAhead;
            StopSession();
            if (gate != null)
            {
                taskReconnect = (address,endpoint,key,gate,now+30000);
                Logger.LogInfo("[Orders] Guest socket closed during pending task save.");
                return;
            }
            if (meets) { StartMeeting(follows); return; }
            if (LeaveMatch(successfulReturn)) { LeaveAfterRun(); return; }
            if (menuShops && !HubShopRuntime.DrainStopped())
            {
                pendingShopReturn = (address,endpoint,key,hub,hub.gameObject.scene.handle);
                return;
            }
            OpenReturnRoute(now,address,endpoint,key);
        }

        private bool HandleShopReturn(long now)
        {
            if (pendingShopReturn is not { } route) return false;
            var hub = route.Hub;
            if (!hub || FLSceneManager.IsLoadingNewScene || !hub.gameObject.scene.isLoaded ||
                hub.gameObject.scene.handle != route.Scene || SceneManager.GetActiveScene().handle != route.Scene)
            {
                pendingShopReturn = null;
                CloseStation();
                message = "Hub changed. Return cancelled.";
                return true; // Normal stopped-session cleanup resumes next frame.
            }

            bool ready = HubShopRuntime.DrainStopped();
            var actor = Singleton<Player>.I;
            if (actor && hub.mainExtruder)
            {
                // Travel closes discovery and removes the station. Only offer
                // Disconnect here, including on the frame retirement finishes.
                if (station == null || !station.Visible || station.Machine != hub.mainExtruder)
                {
                    station?.Dispose();
                    station = new HubStation(hub.mainExtruder,actor,smoke,NetName);
                    station.ShowShopWait(""); // Ignore a held trigger on arrival.
                }
                string status = HubShopRuntime.Faulted ? "Shop changed. Reload the Hub." : "Waiting for shops to reopen...";
                if (station.Input(actor,true,status) == HubStation.Disconnect)
                {
                    pendingShopReturn = null;
                    message = "Return cancelled";
                    station.ShowShopWait(message);
                    return true;
                }
            }
            if (ready)
            {
                pendingShopReturn = null;
                OpenReturnRoute(now,route.Address,route.Host,route.Key);
            }
            return true;
        }

        private void OpenReturnRoute(long now,IPAddress address,IPEndPoint endpoint,Guid key)
        {
            returned = true;
            Connect(address, endpoint, key, true);
            if (menu && !guest)
                discovery = new HubDiscovery(address, RoomFingerprint(), roomCode, key, privateRoom, null, internet ? EpicNet.Link(true, true) : null);
            deadline = now + (waitingForRaid ? RaidWaitMs : 120000);
            session.WaitsForRaid = guest && waitingForRaid;
            if (waitingForRaid) message = "Your raid is still going. You rejoin when it ends.";
            waitingForRaid = false;
            Logger.LogInfo(successfulReturn ? "Reopened co-op Hub after extraction." : "Reopened co-op Hub after squad wipe.");
            LeaveAfterRun();
        }

        private void CheckReturnedHub(long now)
        {
            if (!session.HasPage || (session.Tracks.Count != 1 && !(RewardTrial && rewardTriggered)) || (guest && !session.LocalHealth.HasValue) ||
                (menu && guest && !arrived)) return;
            if (RewardTrial && hubVerifiedAt != 0)
            {
                if (!guest && !rewardTriggered)
                {
                    if (now < hubVerifiedAt) return;
                    storage.TrialReward(items, orders);
                    rewardTriggered = true;
                    hubVerifiedAt = now + 2000;
                }
                if (session.StashCount != CampaignStorage.PriorTrialItems + 2 || session.LocalBalance != (guest ? 23 : 63) ||
                    session.EarnedXP < 11 || session.Earned.Meat != 3 || session.Earned.Metal != 4 ||
                    session.Earned.Mustard != 5 || ExperienceManager.CurrentExperience < 11 ||
                    EconomyManager.CurrentMeat < 3 || EconomyManager.CurrentMetal < 4 || EconomyManager.CurrentMustard < 5)
                    return;
                if (guest && !rewardTriggered)
                {
                    rewardTriggered = true;
                    hubVerifiedAt = now + 700;
                }
                if (now >= hubVerifiedAt)
                {
                    personal.TrialSpend(session);
                    Logger.LogInfo("PASS shared task payout and private stash.");
                }
            }
            else if (session.StashCount != (sandboxReturn ? 0 : 1 + CampaignStorage.PriorTrialItems) || appliedPhase != Life.Standing || player.CurrentHealth != player.MaxHealth ||
                (!guest && wallets.Balance(session.LocalId) != (sandboxReturn ? 0 : 40)))
                throw new InvalidOperationException($"Unexpected Hub state stash={session.StashCount} phase={appliedPhase} health={player.CurrentHealth}/{player.MaxHealth} balance={session.LocalBalance} guest={guest}.");
            if (hubVerifiedAt == 0) hubVerifiedAt = now + (guest ? 1200 : menu ? 3800 : 2500);
            if (now < hubVerifiedAt) return;
            if (!guest && !sandboxReturn && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_STORE") is "1" or "handheld")
            {
                int expected = successfulReturn ? 0 : levelShopsBefore;
                if (levelShopsBefore < 1 || storage.Stock.LevelStockCount != expected)
                    throw new InvalidOperationException($"Store return mismatch before={levelShopsBefore} expected={expected} actual={storage.Stock.LevelStockCount}");
                Logger.LogInfo($"[Store] PASS Hub return extracted={successfulReturn} saved level shops={expected}");
            }
            if (!sandboxReturn) campaign.VerifyHistory(successfulReturn);
            Logger.LogInfo(sandboxReturn ? "PASS sandbox return with unchanged account" : successfulReturn ? "PASS party extracted to Hub with full health and private stash" :
                "PASS squad wipe returned party to Hub with full health and private stash");
            Logger.LogInfo("PASS Hub capture with independent desktop peer");
            StopSession();
            StartCoroutine(QuitAfterCleanup());
        }

        private void LateUpdate()
        {
            // The frame can end anywhere below. What it has to say goes out now.
            LagLog.Hitch(session != null && session.Playing);
            LagLog.Begin();
            try { UpdateFrame(); }
            finally
            {
                session?.Flush();
                LagLog.End();
                if (session != null && session.Playing) SightCheck.Tick(Singleton<Player>.I);
                LagLog.Frame(session, guest, enemies?.Count ?? 0, clock.ElapsedMilliseconds);
            }
        }

        private void UpdateFrame()
        {
            RaidMode.ReleaseFiles();
            MoveTrialHand();
            UpdateLanding();
            try { UpdateGrind(); }
            catch (Exception error) { Logger.LogError("[Grind] " + error); grind.Release(); exitPulled = null; raidExit = 0; }
            Reclaims.Update(session, clock.ElapsedMilliseconds);
            ShowCount(clock.ElapsedMilliseconds);
            LogTraffic(clock.ElapsedMilliseconds);
            UpdateGuide();
            UpdateClothesStation();
            Clothes.Update(session);
            MirrorClothes.Update();
            UpdateRunSquads(clock.ElapsedMilliseconds);
            UpdateRoomPage(clock.ElapsedMilliseconds);
            TickServer(clock.ElapsedMilliseconds);
            if (session?.Playing == true && LacksMods()) return;
            BotVoice.Update();
            try
            {
                PumpInternet(clock.ElapsedMilliseconds);
                SceneCleanup.Drain();
                long now = clock.ElapsedMilliseconds;
                LivePause.Set(session != null);
                HeldGunView.Shapes = session == null ? null : id => session?.WordOf(id, GunShape.Channel);
                GunShape.Tell(session, player, items, now);
                HeldRounds.Said = session == null ? null : id => session?.WordOf(id, HeldRounds.Channel);
                HeldRounds.Tell(session, player, items, now);
                Stowed.Said = session == null ? null : id => session?.WordOf(id, Stowed.Channel);
                Stowed.Tell(session, appearance, shared, items, !guest, now);
                if (session?.Playing == true) FoldAll();
                if (guest && session != null) shared?.ShowLying(session.HostId);
                if (session != null) OwnGear.Start();
                OwnGear.On = session != null && appliedPhase == Life.Standing;
                OwnFigure.Fallen = session != null && appliedPhase != Life.Standing;
                CrashLeaver();
                if (sameScene != null && WaitInPlace(now)) return;
                if (lostHubAt != 0) { VerifyLostHub(now); return; }
                if (returningAfterFailure) return;
                if (OwnSaves.Active && session != null && ownSlot != SaveManager.CurrentProfileIndex)
                {
                    // Rewards belong to the slot that opened the room.
                    session.DisconnectHub();
                    StopSession();
                    message = "Save changed. Host or join again.";
                    return;
                }
                if (taskReconnect is { } held)
                {
                    if (now >= held.Until) throw new TimeoutException("Guest waiting for host task storage.");
                    if (!File.Exists(held.Gate + ".resume")) return;
                    taskReconnect = null;
                    OpenReturnRoute(now,held.Address,held.Host,held.Key);
                    return;
                }
                if (HandleShopReturn(now)) return;
                // Runs before station input and its session-null early return.
                // The hidden trial drives this same drain from its proof coroutine.
                if (menu && shopObserver && session == null && !HubShopRuntime.DrainStopped())
                {
                    if (station != null && station.Visible)
                        station.ShowShopWait(HubShopRuntime.Faulted ? "Shop changed. Reload the Hub." :
                            "Release the scanner and close any shop dialogue.");
                    return;
                }
                if (menu && campaign?.Rejoining != null && !session.RejoinConfirmed)
                {
                    var actor = Singleton<Player>.I;
                    if (actor && station != null && station.Visible &&
                        station.Input(actor,true,"Checking level...") == HubStation.Disconnect)
                    {
                        StopSession();
                        message = "Rejoin cancelled";
                        return;
                    }
                }
                else if (menu && session?.CampaignSeed == null) UpdateStation(now);
                else if (menu && !guest && session != null && discovery != null && !session.Sandbox) KeepRoom(now);
                else CloseStation();
                if (session == null && (!smoke || !menu)) return;
                CheckTrialGuestFailure(now);
                if (smoke && now > (third != null ? 360000 : CampaignTravel.FullTrial ? 1200000 : RejoinTrial != null || CampaignTravel.ChainTrial || RewardTrial ? 480000 : campaign != null && (session.StageNumber > 0 || sandboxReturn || session.Sandbox) ? 300000 : pair ? 180000 : 90000))
                    throw new TimeoutException("Hub smoke test timed out.");
                if (session == null) return;
                difficulty?.Tick(now);
                storage?.Stock.RequireClean();
                storage?.RetryExtraction(now);
                storage?.RetryRewards(now);
                if (!session.Sandbox && player) orders?.Save(now);
                if (campaign != null && (sceneHandle != 0 || campaign.Rejoining != null))
                {
                    if (session.Playing && player && sceneHandle != SceneManager.GetActiveScene().handle)
                    {
                        StopSession();
                        return;
                    }
                    LagLog.Step("gear");
                    session.Pump(now);
                    LagLog.Step("network");
                    if (guest)
                    {
                        bool trial = DisconnectTrial && AvatarSource.BlockedGearTrial;
                        if (CheckHostLink(now,trial)) return;
                        if (trial) appearance?.ObserveBlockedTrial(session.WaitingForGear);
                    }
                    UpdateGuestReturn();
                    if (smoke && guest && campaign.RejectedTrialLayout)
                    {
                        if (!session.TravelFailed || session.Playing || trialDrops.Count != 0 || rejoinedAt != 0)
                            throw new InvalidOperationException("Mismatched guest changed equipment or entered play.");
                        StopSession();
                        enabled = false;
                        StartCoroutine(QuitAfterCleanup());
                        return;
                    }
                    if (campaign.Rejoining != null && session.TravelFailed && (!smoke || RejoinTrial == "offline"))
                    {
                        AbortGuestReturn();
                        if (RejoinTrial == "offline")
                        {
                            if (!CanReturn(now) || !Singleton<Player>.I || !station.Visible ||
                                !UnityEngine.Object.FindFirstObjectByType<HubManager>())
                                throw new InvalidOperationException("Failed return did not preserve the Hub.");
                            Logger.LogInfo("[Rejoin] PASS offline host left guest in Hub with retry available.");
                            CloseStation();
                            enabled = false;
                            StartCoroutine(QuitAfterCleanup());
                        }
                        return;
                    }
                    if (smoke && pair && campaign.Transit != null && campaign.Transit.ProbeReplacement(session,guest))
                    {
                        StopSession();
                        enabled = false;
                        StartCoroutine(QuitAfterCleanup());
                        return;
                    }
                    if (smoke && session.HubClosed) throw new InvalidOperationException("Test host left the Hub.");
                    if (campaign.Rejoining != null && session.RejoinLayoutVerified && !session.Playing && !session.TravelFailed)
                        RecoverGuestPose(now);
                    if (campaign.Wait(session, guest, now, LeaveScene))
                    {
                        if (restLeave) { StopSession(); return; }
                        if (campaign.BackInHub) ReopenHub(now);
                        return;
                    }
                }
                if (!player)
                {
                    if (sceneHandle != 0 && !session.Playing) { StopSession(); return; }
                    if (!session.Playing && !UnityEngine.Object.FindFirstObjectByType<HubManager>()) return;
                    if (session.Playing && !session.Sandbox && !UnityEngine.Object.FindFirstObjectByType<Facility>()) return;
                    var candidate = UnityEngine.Object.FindFirstObjectByType<Player>();
                    if (!candidate) return;
                    if (campaign != null && !session.Playing)
                    {
                        hubNpc ??= new HubNpc(guest,smoke && pair && !returned ?
                            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GIVE") : null, RepeatShopRejoining && guest);
                        if (!hubNpc.Prepared) return;
                        if (shopTrial && !PrepareShopTrial()) return;
                        if (MenuShopHub && !PrepareShopHub()) return;
                        if (!guest && !orders.TryPrepareHub(beforeGuest,now)) return;
                    }
                    player = candidate;
                    sceneHandle = SceneManager.GetActiveScene().handle;
                    if (campaign != null && !session.Sandbox) wrist = new CampaignWrist(guest, smoke, shopTrial, MenuShopHub ? session : null);
                    if (campaign != null && !session.Playing)
                    {
                        if (guest && beforeGuest == null && !OwnSaves.Active)
                            beforeGuest = CampaignOrders.Snapshot(Singleton<WorkOrderManager>.I);
                        if (!guest)
                        {
                            orders.Open(beforeGuest, returned);
                            if (PayoutRestart == "audit" && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE_AUDIT") == "1" &&
                                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE_OBJECTIVES") == "1")
                                orders.CheckTrialExtraction("reopened");
                            if (TradeExtract && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_ARMS_ORDER") == "1")
                                orders.StartArmsTrial();
                            if (ParkedRewardTrial) storage.StartParkedAssignment();
                            beforeGuest = null;
                        }
                        if (smoke && pair && !returned)
                        {
                            if (!overlayTrial)
                            {
                                InspectHubShops();
                                if (shopTrial) BeginShopRestoreTrial();
                            }
                            campaign.PrepareRescueTrial();
                            campaign.PrepareStarterTrial();
                            campaign.PrepareOfficeTrial();
                            campaign.PrepareHoardingTrial();
                        }
                    }
                    LagLog.Step("arrival: wrist");
                    if (combat)
                    {
                        tint = new MaterialPropertyBlock();
                        local = squad.Join(session.LocalId, player.MaxHealth);
                        if (!guest)
                        {
                            session.AllowVoice = session.AllowPing = CanPing;
                            session.AllowInteraction = id => id == session.LocalId ? local.Phase == Life.Standing :
                                targets.TryGetValue(id,out var actor) && actor.Active && actor.Member.Phase == Life.Standing;
                        }
                        gate = new DownedFireGate(player, guest ? null : targets, () =>
                        {
                            if (guest) session.ReportHazard(clock.ElapsedMilliseconds);
                            else local.Damage(local.Maximum);
                        });
                        if (!guest) session.RespawnAsked = id => squad.Respawn(id);
                        if (!guest) session.ApplyHazard = (id, revision) =>
                        {
                            if (!targets.TryGetValue(id, out var peer) || !peer.Active ||
                                peer.Member.State.Revision != revision || peer.Member.Phase != Life.Standing) return false;
                            peer.Member.Damage(peer.Member.Maximum);
                            return true;
                        };
                        if (!guest) nativeHealing = new NativeHealing(player, local);
                        FindRegen();
                        if (!guest) PortGameEvents.Explosion += OnExplosion;
                        player.OnTakeDamage += Damaged;
                        items = new CombatItems();
                        if (smoke && pair && !guest && handoff != null) InternalMagazineTrial.Run(items,player);
                        shared = new SharedItems(session, items, player, guest, targets);
                        if (!guest && ((campaign != null && !session.Sandbox) || reply != null || handoff?.TestBelt == true))
                        {
                            orderCredit = new OrderCredit(targets,shared);
                            if (handoff != null) handoff.ShotTrial = new OrderCreditTrial();
                        }
                        if (campaign != null && !session.Sandbox)
                            deliveries = new OrderDeliveries(shared,session,clock,smoke && pair && !session.Playing && !returned ?
                                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GIVE") : null);
                        if (campaign != null && !session.Sandbox)
                            greetings = new OrderGreetings(session,clock,targets,smoke && !session.Playing && !returned &&
                                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GREETING") == "1");
                        if (session.Sandbox)
                        {
                            orders?.TestRangeIsolation();
                            MapMods.Begin(targets);
                            sandboxItems = new SandboxItems(shared, guest, smoke, items, player, session, targets);
                        }
                        else if (session.Playing)
                        {
                            if (guest && smoke && CampaignTravel.RestartTrial && campaign.Transit.ResumeStage > 0)
                                campaign.Transit.VerifyTrialWear(player);
                            if (guest && TicketsEnabled) SaveGuestReturn();
                            if (smoke && guest) PrepareHandTrade();
                            if (campaign.Rejoining != null)
                            {
                                sequence = unchecked(session.RejoinSequence + 1);
                                rejoinedAt = now;
                                if (DownedRestart && (!session.RejoinLayoutVerified || campaign.Rejoining.Player != session.LocalId ||
                                    session.LocalHealth?.Phase != Life.Down || session.CanInteract(session.LocalId)))
                                    throw new InvalidOperationException("Unverified downed guest at arrival.");
                                if (guest && !campaign.Newcomer && (!smoke || handTrade) && campaign.Rejoining.Player == session.LocalId)
                                    shared.BeginHandReturn(now);
                                Logger.LogInfo("[Rejoin] Restored guest position and health.");
                            }
                            LagLog.Step("arrival: items");
                            campaign.Transit.Arrived();
                            campaign.CommitLoadout();
                            LagLog.Step("arrival: loadout");
                            if (smoke && !guest && session.StageNumber == 0) levelShopsBefore = storage.Stock.LevelStockCount;
                            drones = new FacilityDrones(session,guest,items,null,smoke);
                            ammo = new InfiniteAmmo(player);
                            if (!guest) quadDamage = new GuestQuadDamage(targets);
                            campaign.Doors.Start(session, guest, smoke && !PassiveObserver && !lostHostTrial && session.StageNumber == 0 &&
                                (RejoinTrial == null || ColdRescueTrial && RejoinTrial == "write"), targets, shared);
                            if (guest && ColdRescueTrial && RejoinTrial == "read") campaign.Doors.StartColdReplay(now);
                            LagLog.Step("arrival: doors");
                            campaign.BindLoot(shared, guest);
                            LagLog.Step("arrival: loot");
                            campaign.World.Start(session,guest,targets,shared,smoke && !PassiveObserver && !lostHostTrial && RejoinTrial == null);
                            LagLog.Step("arrival: world");
                            if (smoke) campaign.SpawnTrialCrowd();
                            if (smoke && session.StageNumber == 0 &&
                                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HEAL") is "1" or "mouth")
                                healingTrial = new HealingTrial(session, shared, guest, player);
                            if (smoke && session.StageNumber == 0 && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_EFFECTS") == "1")
                                effectTrial = new EffectTrial(session,shared,guest,player);
                            if (smoke && session.StageNumber == 0 && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUNS") is "1" or "packs" or "handover" or "things" or "together" or "grip" or "gear" or "knock" or "voice" or "walk")
                                gunTrial = new GunTrial(session,shared,guest,player);
                            handovers?.Dispose();
                            if (!guest) { CarriedLoot.Clear(); CarriedLoot.Credit = (id, items) => orders?.CreditCarried(id, items, clock.ElapsedMilliseconds); }
                            handovers = session.Sandbox ? null : new Handovers(session, shared, player, guest, !smoke || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUNS") is "handover" or "things" or "together" or "grip" or "gear" or "knock",
                                (id, record, at) => orders?.CreditExtraction(id, record, at, null, false), campaign.Doors, !smoke && realHub || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUNS") is "things" or "together" or "grip" or "gear" or "knock");
                            if (gunTrial != null) { gunTrial.Handovers = handovers; gunTrial.Doors = campaign.Doors; GunTrial.TrialArrive = id => arriving[id] = clock.ElapsedMilliseconds + 12000; gunTrial.View = () => viewsByPlayer.Values.FirstOrDefault(v => v.Dressed); }
                            LagLog.Step("arrival: hand-overs");
                            storage?.BeginFacility();
                            if (smoke) { FieldVendos.Census(session,items,guest); campaign.TestChipRemoval(); }
                            recycler = new LevelRecycler(session, shared, items, targets, guest, smoke && !PassiveObserver && !lostHostTrial && session.StageNumber == 0, storage);
                        }
                        else if (campaign != null && !session.Playing)
                        {
                            storage?.OpenHub(items, player, shared, campaign.Transit, returned || RepeatShopRejoining || ReadSecondDelivery || campaign.Transit.Requested || (RejoinTrial != null && !TradePark) || PayoutRestart != null || StoreRestart == "read" || CashRestart);
                            hubInventory = OwnSaves.Active && guest ? new HubInventory(session, shared) : null;
                            hubLoans = OwnSaves.Active ? new HubLoans(session, shared, player, guest, storage == null ? null : storage.SaveFor) : null;
                            if (hubLoans != null && (!smoke && realHub))
                                hubLoans.Real = handovers = new Handovers(session, shared, player, guest, true, null, null, true, hubLoans);
                            shared.MayHold = hubLoans == null || guest || smoke ? null : hubLoans.MayTake;
                            campaign.HoldTravel = hubLoans == null ? null : HoldHub;
                            // Normal play has no co-op stash screen. Rewards go to the player's own inventory.
                            if (!OwnSaves.Active) stashPanel = new StashPanel(session, items, shared, smoke && !PassiveObserver && !RepeatShopRejoining && !ReadSecondDelivery && !CashRestart && StoreRestart != "read" && PayoutRestart == null && (RejoinTrial == null || TradePark) && !returned && !CampaignTravel.RestartTrial, guest, storage);
                        }
                        LagLog.Step("arrival: recyclers");
                        if (campaign != null && !session.Sandbox) stores = new SharedStores(session,squad,wallets,shared,guest,smoke && !PassiveObserver && !returned && !CampaignTravel.RestartTrial,storage?.Stock);
                        if (shopTrial || MenuShopHub)
                        {
                            if ((shopTrial && shopRestore == null) || stores == null || !shopHub || session.Playing)
                                throw new InvalidOperationException("Missing co-op shop baseline.");
                            if (guest) guestProjection = stores.BindGuestShops(shopHub);
                            else if (hostFlags != null) stores.BindHostShops(shopHub,hostFlags.Visibility());
                        }
                        if (!session.Sandbox) bank = new SharedAtms(session, wallets, shared, player,
                            id => (id == session.LocalId || session.ProfilesReady) && session.CanInteract(id),
                            guest, bankingTrial || CashRestart, stores);
                        LagLog.Step("arrival: stores");
                        enemies = new EnemyReplication(session, guest, items, targets, clock);
                        fire = new GuestFire(session, items, targets, clock, guest, smoke && reply != null, gun => appearance?.GunToken(gun,recycler) ?? 0) { Shift = guest ? null : enemies.Shift };
                        if (!guest) enemies.Bullet = fire.Claimed;
                        if (!guest && reply != null) reply.ObserveRequests(session,fire);
                        OpenEvents();
                    }
                    LagLog.Step("arrival: enemies");
                    string mode = Environment.GetEnvironmentVariable("RETUBED_COOP_VOICE");
                    bool talkTrial = smoke && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUNS") is "voice" or "walk" || raidTrial is "sounds" or "trio";
                    if (pingTrial != null || talkTrial || (!smoke && mode != "Off"))
                    {
                        // Normal play follows the player's own choice in the wrist menu.
                        Func<MicMode> chosen = () => session.Server && !guest ? MicMode.Off : microphone.Value;
                        if (smoke || mode != "Menu") chosen = () => !smoke && mode == "PushToTalk" ? MicMode.HoldLeftStick : MicMode.Off;
                        voice = new ProximityVoice(session, avatars, chosen, () => microphoneDevice.Value,
                            pingTrial != null || talkTrial, guest, talkTrial);
                        voice.SetFocused(appFocused);
                        voice.SetPaused(appPaused);
                    }
                    // The way out of the room is on this page, so it does not depend on a working microphone.
                    if (voice != null || !smoke) voicePage = new VoicePage(session, voice, microphone, microphoneDevice, printGear, customClothes, nameTags, ownFigure, RoomText, LeaveFromWrist, LeaveText);
                    LagLog.Step("arrival: voice");
                    if (items == null) items = new CombatItems();
                    appearance = new AvatarSource(player, items);
                    session.RestoreAppearanceCounters(appearance.ResumeCounters);
                    if (session.Playing)
                    {
                        bool travelStacks = RejoinTrial == "write" && (AvatarSource.RestartStacks || AvatarSource.TravelHands) &&
                            (RepeatHandsTrial || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN_SECOND") == "1");
                        if (travelStacks)
                        {
                            if (AdvanceBeforeRestart || RepeatHandsTrial) appearance.EquipDisconnectTrial();
                            if (AvatarSource.TravelHands) appearance.CheckTravelHands(session.StageNumber,shared);
                            else
                            {
                                appearance.CheckTravelStacks(session.StageNumber);
                                if (!guest && !AdvanceBeforeRestart && !KeepTrial) appearance.CheckTravelSplit(shared);
                            }
                        }
                        if (guest)
                        {
                            appearance.TransferredTogether = session.TransferredTogether;
                            session.CanRemoveWearable = (token,sequence) => appearance.CanClearOriginal(token,sequence,shared) &&
                                (!DisconnectTrial || appearance.TrialPermitClear(token));
                            session.GearBlocked = reason => Logger.LogWarning("Waiting for transferred gear. " + reason);
                            session.RemoveWearable = (token,sequence) =>
                            {
                                if (DisconnectTrial) appearance.TrialCountClear(token);
                                appearance.ClearOriginal(token,shared,sequence);
                            };
                            var retained = session.TakeRetained();
                            if (retained != null)
                            {
                                if (campaign.Newcomer) Logger.LogInfo("[Join] In the running level.");
                                else appearance.RestoreRetained(retained);
                                campaign.Rejoining = null;
                                campaign.Newcomer = false;
                            }
                            if (DisconnectTrial && !travelStacks && !AdvanceBeforeRestart && RejoinTrial != "read") appearance.EquipDisconnectTrial();
                        }
                        else
                        {
                            session.DropWearable = (id,slot,content,seed,head) =>
                                !KeepTrial && appearance.DropWear(shared,slot,content,seed,head);
                            session.SpawnPersonal = (content,data,anchor) => !KeepTrial && appearance.DropPersonal(shared,content,data,anchor);
                        }
                    }
                    trialLook = smoke && pair && campaign == null && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_LOOK") == "1";
                    if (trialLook) appearance.DressTrial(guest);
                    if (combatTest && guest && RemoteHitbox.ArmorTrial) appearance.ArmorTrial();
                    if (guest && smoke && session.Playing && !session.Sandbox && HandoffTrial.TravelTrial && !CampaignTravel.RestartTrial)
                        appearance.TrialBelt();
                    if (guest && handoff != null && handoff.TestBelt) appearance.TrialBelt();
                    placed = true;
                    Logger.LogInfo(session.Sandbox ? "Sandbox player found." : session.Playing ? "Facility player found." : "Hub player found.");
                }
                if (sceneHandle != SceneManager.GetActiveScene().handle)
                {
                    StopSession();
                    return;
                }

                LagLog.Step("arrival");
                bool npcReady = true;
                if (hubNpc != null && !guest)
                {
                    wrist.CannedMeatVisible = hubNpc.HostVisible;
                    if (shopTrial || MenuShopHub)
                    {
                        if (hostFlags != null && HostShopLifetime.Faulted)
                        {
                            if (smoke) throw new InvalidOperationException("Host merchant failed before publication.");
                            // Nobody can buy, but the room goes on. Guests must see the same shops as before.
                            ShopsShut();
                            wrist.ShopMask ??= hostFlags.Visibility();
                        }
                        else if (hostFlags == null) wrist.ShopMask = nativeShopMask;
                        else if (!HostShopLifetime.ReadyForSales) wrist.ShopMask = null;
                        else wrist.ShopMask ??= hostFlags.Visibility();
                    }
                    npcReady = hubNpc.Apply(wrist.CannedMeatVisible);
                }
                wrist?.Tick(session, now, greetings);
                if (hubNpc != null && guest) npcReady = hubNpc.Apply(wrist.CannedMeatVisible);
                if (!menu || !guest || arrived) stashPanel?.Update(player, now, station?.Panel);
                if (smoke && npcReady && stashPanel?.Verified == true) deliveries?.Test(now,stashPanel.Redrawn,storage,orders);
                if (smoke && !returned && stashPanel != null)
                    campaign.TrialStashDone = hubNpc?.HiddenTest != true && !ReadSecondDelivery && deliveries?.Ready != false && difficulty.Ready && (guest || greetings?.Ready != false) && StoreRestart == null && PayoutRestart == null &&
                        (TradeTrial ? TradePark && stashPanel.Verified && tradePark.HubReady : RejoinTrial != null || stores?.Testing != true && stashPanel.Verified && (guest || !HandoffTrial.TravelTrial ||
                        shared.States().Any(s => s.Owner != 0 && s.Owner != session.LocalId &&
                            s.Hand == Side.Right && HandoffTrial.Equipped(s) &&
                            session.Tracks.TryGetValue(s.Owner, out var peer) && now - peer.ReceivedAt <= 150 &&
                            peer.Latest.RightGrip.Id == s.Id && peer.Latest.RightGrip.Epoch == s.Epoch)));
                if (campaign == null) session.Pump(now);
                fire?.ResolveShots(now);
                simulated?.Pump(now);
                bool publishAppearance = false;
                if (now >= nextSend && player.Head && player.LeftInteractionHand && player.RightInteractionHand)
                {
                    Transform left = player.LeftInteractionHand.ControllerRefTransform();
                    Transform right = player.RightInteractionHand.ControllerRefTransform();
                    if (left && right)
                    {
                        var frame = new PoseFrame(sequence++, session.PacketTime(now), Capture(player.Head),
                            Capture(left), Capture(right));
                        if (combatTest && guest)
                        {
                            frame = new PoseFrame(frame.Sequence, frame.TimeMilliseconds,
                                Offset(frame.Head), Offset(frame.LeftHand), Offset(frame.RightHand));
                            if (RemoteHitbox.ArmorTrial)
                            {
                                var h = frame.Head;
                                frame = new PoseFrame(frame.Sequence,frame.TimeMilliseconds,h,
                                    new TrackedPose(h.X-.5f,h.Y-.45f,h.Z,0,0,0,1),
                                    new TrackedPose(h.X+.5f,h.Y-.45f,h.Z,0,0,0,1));
                            }
                        }
                        if (combat)
                        {
                            var a = HeldGunView.Held(player.LeftInteractionHand);
                            var b = HeldGunView.Held(player.RightInteractionHand);
                            // A guest can already be holding a drawn preview
                            // on the frame before the extractor returns it.
                            if (a && recycler?.IsPreview(a.GetComponent<Interactable>()) == true) a = null;
                            if (b && recycler?.IsPreview(b.GetComponent<Interactable>()) == true) b = null;
                            var leftGun = shared.Registered(player.LeftInteractionHand) ? default :
                                HeldGunView.Capture(items, a, frame.Head, appearance.GunToken(a,recycler));
                            var rightGun = reply != null && guest ? reply.TrialGun :
                                guest && smoke && session.Sandbox && RangeScores.TrialPistol ?
                                    HeldGunView.Capture(items, RangeScores.TrialPistol, frame.Head, appearance.GunToken(RangeScores.TrialPistol,recycler)) :
                                a == b || shared.Registered(player.RightInteractionHand) ? default : HeldGunView.Capture(items, b, frame.Head, appearance.GunToken(b,recycler));
                            frame = new PoseFrame(frame.Sequence, frame.TimeMilliseconds, frame.Head,
                                frame.LeftHand, frame.RightHand, leftGun, rightGun);
                        }
                        if (!smoke && combat)
                        {
                            var lh = player.LeftInteractionHand;
                            var rh = player.RightInteractionHand;
                            bool live = appliedPhase == Life.Standing;
                            SelectRescue(frame,live && lh.GripInput && !lh.IsHoldingSomething && shared.FreeToRescue(Side.Left),
                                live && rh.GripInput && !rh.IsHoldingSomething && shared.FreeToRescue(Side.Right));
                        }
                        if (shared != null && guest)
                        {
                            if (smoke && sandboxItems != null) frame = sandboxItems.Reach(frame, now);
                            else if (smoke && !PassiveObserver && stashPanel != null && !(stashPanel.Verified && deliveries?.ThreatTwo == true))
                                frame = stores?.Testing == true && stashPanel.Verified && (!shopTrial || CheckShopView())
                                    ? stores.Reach(frame) : stashPanel.Reach(frame);
                            else if (handoff != null) frame = handoff.Reach(shared, appearance.Mounts(frame), now);
                            else if (!smoke)
                            {
                                var lh = player.LeftInteractionHand;
                                var rh = player.RightInteractionHand;
                                bool active = appliedPhase == Life.Standing;
                                bool gripLeft = active && !PoseFrame.Covers(helpingHand, Side.Left) && lh.GripInput && (!lh.IsHoldingSomething || shared.HoldsStock(Side.Left));
                                bool gripRight = active && !PoseFrame.Covers(helpingHand, Side.Right) && rh.GripInput && (!rh.IsHoldingSomething || shared.HoldsStock(Side.Right));
                                if (inventoryTrial && inventoryShared != 0) { frame = InventoryPose(frame); gripRight = inventoryPressed && !(realGiveTrial && rh.IsHoldingSomething && !shared.HoldsStock(Side.Right)); gripLeft = boxPull; }
                                if (OwnSaves.Active && !session.Sandbox)
                                    shared.Unbox(frame, ref gripLeft, ref gripRight, active && lh.TriggerInputRaw && !lh.IsHoldingSomething,
                                        active && rh.TriggerInputRaw && !rh.IsHoldingSomething, now);
                                if (hubInventory != null && !session.Playing && !session.Sandbox)
                                {
                                    gripLeft = hubInventory.Hold(Side.Left, gripLeft, frame.LeftHand, now);
                                    gripRight = hubInventory.Hold(Side.Right, gripRight, frame.RightHand, now);
                                }
                                frame = shared.RequestLive(appearance.Mounts(frame), gripLeft, gripRight, Pressure(lh), Pressure(rh), active, helpingHand, now);
                            }
                        }
                        if (guest && session.Playing && handTrade) frame = HandTradePose(frame,now);
                        else if (guest && session.Playing && TradePark) frame = HolsterPurchase(frame,now);
                        else if (guest && session.Playing && TradeExtract)
                            frame = ReleasedPurchase == 0 ? DrawPurchase(frame,now) : recycler.ExtractorTrial.Reach(frame);
                        else if (guest && session.Playing && RejoinTrial == "read") frame = appearance.Mounts(frame);
                        else if (guest && session.Playing && ColdRescueTrial && RejoinTrial == "write" && !campaign.Doors.Verified)
                            frame = campaign.Doors.Reach(frame);
                        if (guest && GridRestartTrial && session.Playing && !gridStored)
                            frame = recycler.ExtractorTrial.Reach(frame);
                        if (session.Playing && !session.Sandbox && smoke && guest && !PassiveObserver && !lostHostTrial && session.StageNumber == 0 && RejoinTrial == null)
                        {
                            if (campaign.TrialHub) frame = campaign.ExitPose(frame);
                            else if (campaign.TrialExit) frame = campaign.CarryPose(shared, appearance.Mounts(frame));
                            else if (campaign.Loot.Verified) frame = recycler.Reach(frame);
                            else if (!campaign.Doors.Verified) frame = campaign.Doors.Reach(frame);
                            else if (drones?.FireTrialActive == true) frame = drones.FirePose(frame,fire,now);
                            else if (healingTrial != null) frame = healingTrial.Reach(frame, now);
                            else if (effectTrial != null) frame = effectTrial.Reach(frame,now);
                            else if (gunTrial != null) frame = gunTrial.Reach(frame,now);
                            else frame = campaign.Loot.Reach(shared, frame, now);
                        }
                        if (session.Playing && !session.Sandbox && smoke && guest && session.StageNumber > 0 && RejoinTrial == null)
                            frame = campaign.CarryPose(shared, appearance.Mounts(frame));
                        if (bankingTrial || CashRestart || (StoreRestart == "read" && SharedAtms.HandoffTrial)) frame = bank.Reach(frame, now);
                        if (revive != null)
                        {
                            frame = revive.Reach(frame, session, guest, BodyFor);
                            SelectRescue(frame,revive.Squeezing,revive.SqueezingRight);
                        }
                        if ((!smoke || revive != null) && combat && helping != 0)
                        {
                            var grab = frame.GrabBody(helping, helpingHand, Impact.OwnStrength() > 0);
                            if (grab.IsValid) frame = grab;
                        }
                        if (combat && !guest) squad.Track(session.LocalId, frame, now);
                        if (!pair || !guest || !Paused(now))
                        {
                            if (trialLook)
                            {
                                var p = frame.Head;
                                var yaw = Quaternion.Euler(0,player.Head.eulerAngles.y,0);
                                TrackedPose TestHand(float x)
                                {
                                    var point = player.Head.position + yaw*new Vector3(x,-.46f,.28f);
                                    return new TrackedPose(point.x,point.y,point.z,yaw.x,yaw.y,yaw.z,yaw.w);
                                }
                                var hand = TestHand(.39f);
                                var gun = HeldGunView.Held(player.RightInteractionHand);
                                var drawn = appearance.TrialPose(gun, hand, p);
                                frame = new PoseFrame(frame.Sequence,frame.TimeMilliseconds,p,TestHand(-.39f),hand,default,drawn);
                            }
                            if (trialLook) frame = appearance.Mounts(frame);
                            if (guest && session.Playing && !session.Sandbox)
                                frame = frame.WithMovement(OrderCredit.Movement(player));
                            if (smoke && guest && stashPanel?.Verified == true && greetings != null)
                            {
                                frame = greetings.TrialPose(frame,now);
                                if (deliveries != null) frame = deliveries.Reach(frame);
                            }
                            // Whoever stands beside the host can put things in these pockets.
                            if (!guest && !smoke && combat && appearance != null && !session.IsServer(session.LocalId) && Beside(frame.Head)) frame = appearance.Mounts(frame);
                            session.Publish(frame);
                            publishAppearance = true;
                            if (trialLook && guest) appearance.CheckDraw(frame.RightGun);
                        }
                        if (simulated != null && !Paused(now))
                        {
                            simulated.Publish(new PoseFrame(frame.Sequence, frame.TimeMilliseconds,
                                Offset(frame.Head), Offset(frame.LeftHand), Offset(frame.RightHand)));
                        }
                        // Keep the beat: waiting for the next frame each time would make 30 a second into 22.
                        nextSend = now - nextSend > 33 ? now + 33 : nextSend + 33;
                    }
                }
                LagLog.Step("messages");
                Render();
                LagLog.Step("players");
                if (combat) ShowOwnBody();
                ShowArrivals(now);
                if (campaign != null && !session.Sandbox) orderCredit?.VisitAreas(player,session,clock.ElapsedMilliseconds);
                if (markerMaterial && player.Head)
                {
                    if (combat && guest && blasts == null) blasts = new BlastDisplay(session,player.Head,markerMaterial);
                    if (pings == null) pings = new PingDisplay(session, markerMaterial);
                    if (!smoke && appliedPhase != Life.Out && appliedPhase != Life.Wiped) pings.Input(player, now);
                    pings.Render(player.Head.position, player.Head.up, now);
                }
                if (combat)
                {
                    if (session.Playing && !session.Sandbox)
                    {
                        campaign.Doors.Update(now);
                        campaign.World.Update(now);
                        campaign.Loot?.Sweep(shared, guest, now);
                    }
                    LagLog.Step("level");
                    enemies.Update(now);
                    LagLog.Step("enemies");
                    RoomUpgrades.Update(now);
                    hubActors?.Update(now);
                    if (drones?.FireTrialActive == true && campaign.Doors.Verified) drones.PrepareFire(fire,targets,now);
                    if (drones != null) { drones.IdOf ??= enemies.IdOf; drones.Update(now); }
                    if (guest && combatTest && !captured)
                    {
                        var eye = Offset(Capture(player.Head));
                        captured = enemies.CaptureTrialView(new Vector3(eye.X, eye.Y, eye.Z),
                            Path.Combine(RecompPaths.PersistentDataPath, "guest-view.png"));
                    }
                    if (!guest) shared.TickEffects(now);
                    SyncHealth(now);
                    if (session.Playing && !session.Sandbox) UpdateTally();
                    LagLog.Step("machines");
                    if (session.Raid)
                    {
                        BindRaid();
                        LagLog.Step("raid start");
                        campaign.Raid.Players = RaidEyes;
                        campaign.Raid.Tick(now);
                        ShowRaidNote();
                        if (TickMeeting(now)) return;
                        if (TickRaid(now)) return;
                    }
                    else if (session.Playing && !session.Sandbox && TickMeeting(now)) return;
                    if (!guest && session.Playing && squad.Wiped)
                    {
                        session.EndWipedRun(now);
                        return;
                    }
                    if (!guest && session.Playing && carried.Count > 0) shared.Unpack(carried, now, storage);
                    sandboxItems?.Update(now);
                    MapMods.Update();
                    LagLog.Step("raid");
                    shared.Update(now, smoke);
                    LagLog.Step("items");
                    if (third?.BeltArmed == true) shared.CheckDisconnect(now,third.Actor);
                    if (guest && !TradePeerReady) ObserveTradePeer(now);
                    if (!guest && TradePark) tradePark.Update(session,storage,shared,now);
                    bank?.Update(now);
                    LagLog.Step("cash machines");
                    personal?.Update(session);
                    ownRewards?.Update(session, now);
                    if (handovers != null) handovers.Atms = bank;
                    if (deliveries != null) deliveries.Ask = handovers?.Asks;
                    if (guest) Sharing.With = session.Others == 1 && session.NameOf(session.Tracks.Keys.First(id => !session.IsServer(id))) is string friend ? "With " + friend : "With another player";
                    handovers?.Update(now);
                    LagLog.Step("hand-overs");
                    if (!session.Playing) hubLoans?.Update(now);
                    storage?.DeliverLocal(now);
                    LagLog.Step("deliveries");
                    UpdateBlueprints(now);
                    LagLog.Step("blueprints");
                    UpdateOwnTrial(now);
                    LagLog.Step("trial");
                    if (session == null) return; // The trial closed its room.
                    stores?.Update(now,stashPanel?.Verified == true);
                    if (MenuShopHub && guest)
                    {
                        bool shut = !smoke && GuestShopLifetime.Faulted;
                        if (shut) ShopsShut();
                        else if (GuestShopLifetime.Faulted || guestProjection == null || !HubShopRuntime.IsBound(guestProjection))
                            throw new InvalidOperationException("Guest shop projection lost.");
                        bool ready = !shut && wrist.ShopMask.HasValue && stores.GuestShopsReady && guestProjection.Apply(wrist.ShopMask);
                        session.ConfirmMenuShops(now,ready ? wrist.ShopMask : null);
                        if (ready || shut || !wrist.ShopMask.HasValue) menuShopWaitUntil = 0;
                        else if (menuShopWaitUntil == 0) menuShopWaitUntil = now + PoseSession.MenuBoardTimeoutMs;
                        else if (now >= menuShopWaitUntil) throw new TimeoutException("Guest shop stock could not be isolated.");
                    }
                    LagLog.Step("stores");
                    recycler?.Update(now);
                    LagLog.Step("recyclers");
                }
                if (publishAppearance) appearance.Publish(session, now, shared, recycler);
                if (voice != null && player.Head)
                {
                    try { voice.Update(player.Head, appliedPhase <= Life.Down, now, player.RightInteractionHand); }
                    catch (Exception error) when (!smoke)
                    {
                        Logger.LogWarning("Voice unavailable. " + error.Message);
                        voicePage?.VoiceGone();
                        voice.Dispose();
                        voice = null;
                    }
                }
                if (player.Head) voicePage?.Update(now);
                if (third != null && session.Playing)
                {
                    third.Observe(now,viewsByPlayer);
                    if (PassiveObserver)
                    {
                        if (!third.Finished() || !campaign.VerifyActors(true,enemies)) return;
                        Debug.Log("[Third] PASS observer tracking");
                        Logger.LogInfo("PASS campaign layout agreement and facility tracking");
                        Logger.LogInfo("PASS Hub capture with independent desktop peer");
                        StopSession();
                        StartCoroutine(QuitAfterCleanup());
                        return;
                    }
                }
                if (hubNpc?.HiddenTest == true)
                {
                    if (shopTrial && (!CheckShopView() || stores.Testing)) return;
                    if (!npcReady) return;
                    if (repeatShop != null && hubVerifiedAt == 0 && !RepeatShopReady()) return;
                    if (shopTrial && StoreRestart == "read")
                    {
                        if (hubVerifiedAt == 0)
                        {
                            if (!stores.CheckRestart(player,"read",coldStarter:true)) return;
                            stores.CheckColdStarter();
                            Logger.LogInfo("[Store] PASS purchase restart read");
                        }
                    }
                    else if (!RepeatShopRejoining && stashPanel?.Verified != true) return;
                    if (hubVerifiedAt == 0) hubVerifiedAt = now + (guest ? 7000 : 9500);
                    if (now < hubVerifiedAt) return;
                    if (shopTrial && !CheckShopRestoreTrial(wrist.ShopMask)) return;
                    ObserveShopRepeat();
                    StopSession();
                    StartCoroutine(shopTrial ? FinishShopRestoreTrial() : QuitAfterCleanup());
                    return;
                }
                if (deliveries != null && (deliveries.ThreatTrial || ReadSecondDelivery))
                {
                    if (!npcReady) return;
                    if (ReadSecondDelivery)
                    {
                        // A peer can close cleanly while this side is finishing its observation window.
                        if (hubVerifiedAt == 0 && (!session.ProfilesReady || session.Tracks.Count != 1)) return;
                        if (!session.HasPage || session.StashCount != 0 || session.LocalBalance != 0 ||
                            (session.EarnedXP != 100 && session.EarnedXP != 125)) return;
                        if (!guest && hubVerifiedAt == 0) deliveries.VerifyRestoredTwo();
                    }
                    else if (!deliveries.ThreatDone) return;
                    if (hubVerifiedAt == 0) hubVerifiedAt = now + (deliveries.ThreatTwo ? (guest ? 15000 : 16200) : (guest ? 5500 : 6500));
                    if (now < hubVerifiedAt) return;
                    Logger.LogInfo("[Delivery] PASS threat Hub complete");
                    StopSession();
                    StartCoroutine(QuitAfterCleanup());
                    return;
                }
                if (deliveries?.RewardTrial == true)
                {
                    if (!deliveries.Paid || !session.HasPage || session.LocalBalance != 26 || session.StashCount != 2 ||
                        session.Earned.Meat != 6 || session.Earned.Metal != 8 || session.Earned.Mustard != 10 ||
                        session.EarnedXP < 14) return;
                    if (hubVerifiedAt == 0) hubVerifiedAt = now + (guest ? 1800 : 4200);
                    if (now < hubVerifiedAt) return;
                    Logger.LogInfo("[Delivery] PASS personal reward page after native handoff");
                    StopSession();
                    StartCoroutine(QuitAfterCleanup());
                    return;
                }
                if (TradeTrial && StoreRestart is "write" or "read")
                {
                    if (StoreRestart == "write")
                    {
                        if (!guest || !File.Exists(Path.Combine(Environment.GetEnvironmentVariable("RETUBED_COOP_PURCHASE_LAB"),
                            "committed"))) return;
                    }
                    else
                    {
                        if (!session.HasPage || !session.ProfilesReady || session.Tracks.Count != 1 ||
                            session.LocalBalance != (guest ? 20 : 10) || session.StashCount != (guest ? 2 : 0) ||
                            session.Offers.Any(o => o.Token != 0)) return;
                        if (hubVerifiedAt == 0) hubVerifiedAt = now + (guest ? 1000 : 4000);
                        if (now < hubVerifiedAt) return;
                    }
                    Logger.LogInfo("[Trade] PASS trade restart " + StoreRestart);
                    StopSession();
                    StartCoroutine(QuitAfterCleanup());
                    return;
                }
                if (TradeTrial && !TradePark)
                {
                    if (stashPanel?.Verified != true) return;
                    if (hubVerifiedAt == 0) hubVerifiedAt = now + (guest ? 1000 : 4200);
                    if (now < hubVerifiedAt) return;
                    Logger.LogInfo("[Trade] PASS private stash sale");
                    StopSession();
                    StartCoroutine(QuitAfterCleanup());
                    return;
                }
                if (StoreRestart is "write" or "read")
                {
                    if (stores == null || !stores.CheckRestart(player,StoreRestart)) return;
                    Logger.LogInfo("[Store] PASS purchase restart " + StoreRestart);
                    StopSession();
                    StartCoroutine(QuitAfterCleanup());
                    return;
                }
                if (PayoutRestart == "audit")
                {
                    if (!rewardTriggered)
                    {
                        if (!session.HasPage || !session.ProfilesReady || session.Tracks.Count != 1 ||
                            session.RewardId == Guid.Empty) return;
                        if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE_AUDIT") == "1")
                        {
                            if (!ReopenedTrade()) return;
                            if (!guest && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_ARMS_ORDER") == "1")
                                orders.CheckArmsTrial("reopened");
                        }
                        else
                        {
                            if (session.LocalBalance != (guest ? 23 : 63) ||
                                session.StashCount < 2 || session.Earned.Meat != 3 || session.Earned.Metal != 4 ||
                                session.Earned.Mustard != 5 || session.EarnedXP < 11) return;
                            personal.CheckTrialRemainder(session);
                        }
                        Logger.LogInfo($"[Orders] Reopened ledger={session.RewardId:N} cash={session.LocalBalance} stash={session.StashCount} xp={session.EarnedXP}");
                        rewardTriggered = true;
                        hubVerifiedAt = now + (guest ? 800 : 4500);
                    }
                    if (now < hubVerifiedAt) return;
                    Logger.LogInfo("[Orders] PASS payout restart audit");
                    StopSession();
                    StartCoroutine(QuitAfterCleanup());
                    return;
                }
                if (PayoutRestart is "write" or "read")
                {
                    bool recover = PayoutRestart == "read";
                    if (!rewardTriggered)
                    {
                        if (!session.HasPage || session.Tracks.Count != 1 || !session.ProfilesReady) return;
                        if (!guest)
                        {
                            // Allow the recovered board to reach the guest before
                            // the test completes and removes the assignment.
                            if (recover && hubVerifiedAt == 0) hubVerifiedAt = now + 3500;
                            if (recover && now < hubVerifiedAt) return;
                            storage.TrialInterruptedReward(items,orders,recover);
                            if (!recover) orders = null; // Preserve the pre-payment checkpoint on test shutdown.
                        }
                        else if (recover && (session.LocalBalance != 10 || session.EarnedXP != 4 ||
                            session.StashCount != 2 || session.Earned.Meat != 6 || session.Earned.Metal != 8 ||
                            session.Earned.Mustard != 2)) return;
                        rewardTriggered = true;
                        hubVerifiedAt = now + (guest ? 800 : 5000);
                    }
                    if (now < hubVerifiedAt) return;
                    Logger.LogInfo("[Orders] PASS payout restart " + PayoutRestart);
                    StopSession();
                    StartCoroutine(QuitAfterCleanup());
                    return;
                }
                if (lostHostTrial && session.Playing) { CheckLostHostTrial(now); return; }
                if (smoke && returned) { CheckReturnedHub(now); return; }
                if (smoke && session.Sandbox)
                {
                    if (avatars.Count == 1) sandboxItems.Check(session, now);
                    return;
                }
                if (testingWipe)
                {
                    if (!guest && now >= wipeAt)
                    {
                        local.Damage(local.Maximum);
                        foreach (var remote in targets.Values) remote.Member.Damage(remote.Member.Maximum);
                    }
                    return;
                }
                if (RejoinTrial != null && session.Playing)
                {
                    if (AdvanceBeforeRestart)
                    {
                        if (!guest && session.Tracks.Count > 0) campaign.AdvanceRestartTrial();
                        return;
                    }
                    if (ColdRescueTrial && RejoinTrial == "write")
                    {
                        if (!campaign.Doors.Verified) return;
                        if (!guest && sawDisconnect && !campaign.Doors.ColdHostReady(now)) return;
                    }
                    if (!guest && !injuredGuest && targets.Count == 1)
                    {
                        foreach (var remote in targets.Values)
                        {
                            var member = remote.Member;
                            if (ColdRescueTrial && (!member.Connected || member.Phase != Life.Standing || member.Health != member.Maximum))
                                throw new InvalidOperationException("Expected a healthy guest after the rescue.");
                            member.Damage(27);
                        }
                        injuredGuest = true;
                    }
                    if (GridRestartTrial && !gridStored)
                    {
                        if (!recycler.ExtractorTrial.ParkTrial(now)) return;
                        gridStored = true;
                    }
                    if (guest && TradePark && !purchaseStored) return;
                    if (guest && RejoinTrial == "write" && pauseAt == 0 && player.CurrentHealth == player.MaxHealth - 27)
                    {
                        pauseAt = now + 3500;
                        if (EarlyReturnTrial) resumeAt = pauseAt + 8000;
                    }
                    if (guest && RejoinTrial == "write" && pauseAt != 0 && now >= pauseAt)
                    {
                        if (EarlyReturnTrial && !earlyResumed)
                        {
                            CheckEarlyGuest(now);
                            return;
                        }
                        Logger.LogInfo("[Rejoin] PASS quitting original guest.");
                        StopSession();
                        StartCoroutine(QuitAfterCleanup());
                        return;
                    }
                    if (ParkedRewardTrial && !guest && sawDisconnect && !parkedRewardPaid && (!EarlyReturnTrial || earlyResumed) &&
                        session.RewardGuests().Any(session.Parked))
                    {
                        storage.PayParkedAssignment(items);
                        parkedRewardPaid = true;
                    }
                    if (guest && TradeExtract && ReleasedPurchase != 0 && InterruptedPurchase()) return;
                    if (RejoinTrial == "read" || (!guest && sawDisconnect))
                    {
                        if (guest && DownedRestart && (session.LocalHealth?.Phase != Life.Down || session.CanInteract(session.LocalId)))
                            throw new InvalidOperationException("Downed guest gained input before reconciliation.");
                        if (guest && ColdRescueTrial) campaign.Doors.CheckReplayDeadline(now);
                        if (session.Tracks.Count == 0 || (guest ? !session.LocalHealth.HasValue :
                            session.RouteChanges < (RepeatHandsTrial ? 2 : 1) || session.Accepted < resumedPackets + 20)) return;
                        if (guest && (now < 1000 + rejoinedAt || !TradePeerReady)) return;
                        if (guest && handTrade && (!handFollowing || now < purchaseAt + 1200)) return;
                        if (guest && ColdRescueTrial && !campaign.Doors.ColdReplayReady()) return;
                        if (DownedRestart)
                        {
                            var owner = guest ? session.LocalId : session.Tracks.Keys.Single();
                            if (!FieldVendos.TrialProfile(guest ? "Guest" : "Host"))
                                throw new InvalidOperationException("Expected isolated downed return.");
                            var folder = new DirectoryInfo(Environment.GetEnvironmentVariable("RETUBED_COOP_DATA"));
                            string ready = Path.Combine(folder.Parent.Parent.Parent.FullName,"downed-return-"+owner);
                            if (returnDeadline == 0) returnDeadline = now + 15000;
                            var actors = enemies.TrialReturnActors();
                            var board = wrist.TrialReturnOrders(session);
                            if (now > returnDeadline)
                                throw new TimeoutException($"Downed evidence timeout guest={guest} actors={enemies.Count} board={board != null} ready={File.Exists(ready)}");
                            if (actors == null || board == null || (!guest && !File.Exists(ready)) ||
                                !campaign.VerifyActors(guest,enemies)) return;
                            var tokens = session.ReturnTokens(owner);
                            if (session.CanInteract(owner) || tokens.Length != 8 || (guest && !trialDrops.SetEquals(tokens)))
                                throw new InvalidOperationException("Changed downed permissions or transferred items.");
                            if (guest)
                            {
                                using var marker = new FileStream(ready,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                            }
                            Logger.LogInfo($"[Rejoin] Verified downed state owner={owner} tokens={string.Join(",",tokens)} orders={board} actors={actors}");
                        }
                        if (TradeExtract && !ExtractPurchase(now)) return;
                        if (ParkedRewardTrial && guest)
                        {
                            if (session.RewardId == Guid.Empty || session.LocalBalance < 5 || session.EarnedXP < 2 ||
                                EconomyManager.CurrentMeat < 3 || EconomyManager.CurrentMetal < 4 ||
                                EconomyManager.CurrentMustard < 1 || ExperienceManager.CurrentExperience < 2) return;
                            Logger.LogInfo($"[Orders] PASS resumed reward cash={session.LocalBalance} xp={session.EarnedXP} meat={session.Earned.Meat} metal={session.Earned.Metal} mustard={session.Earned.Mustard}");
                        }
                        if (guest)
                        {
                            if (DownedRestart)
                            {
                                var state = session.LocalHealth.Value;
                                if (state.Phase != Life.Down || state.Health != 0 || player.CurrentHealth != 1 ||
                                    session.CanInteract(session.LocalId) || trialDrops.Count != 8)
                                    throw new InvalidOperationException("Invalid downed return, input gate or gear receipts.");
                                Logger.LogInfo($"[Rejoin] PASS downed return stage={session.StageNumber} owner={session.LocalId} health=0 actions=False drops={trialDrops.Count}");
                            }
                            else if (player.CurrentHealth != player.MaxHealth - 27 || session.LocalHealth.Value.Health != player.CurrentHealth)
                                throw new InvalidOperationException("Guest damage was lost across restart.");
                            else if (KeepTrial || ColdReturnTrial && trialDrops.Count == 0)
                            {
                                if (trialDrops.Count != 0) throw new InvalidOperationException("Unexpected guest drops.");
                                appearance.CheckRetainedTrial();
                                if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REPEAT_HANDS") == "2")
                                    appearance.CheckLooseGrab(shared,recycler);
                                Logger.LogInfo("[Rejoin] PASS preserved guest damage and retained equipment.");
                            }
                            else if (AvatarSource.RestartStacks || AvatarSource.TravelHands)
                            {
                                if (trialDrops.Count != 12) throw new InvalidOperationException("Expected twelve guest drops, got " + trialDrops.Count);
                                Logger.LogInfo("[Rejoin] PASS preserved guest damage and twelve drop receipts.");
                            }
                            else if (trialDrops.Count != 8) throw new InvalidOperationException("Expected eight confirmed guest drops, got " + trialDrops.Count);
                            else Logger.LogInfo("[Rejoin] PASS preserved guest damage and eight drop receipts.");
                        }
                        if (!guest && TradePark && !tradePark.Verified) return;
                        if (!guest && GridRestartTrial) recycler.ExtractorTrial.VerifyTrialReturn();
                        Logger.LogInfo("[Rejoin] PASS live facility tracking resumed.");
                        StopSession();
                        StartCoroutine(QuitAfterCleanup());
                        return;
                    }
                    return;
                }
                if (smoke && (campaign == null || session.Playing) && avatars.Count == (third == null ? 1 : 2) && session.Accepted >= 20 &&
                    (pair || (simulated != null && simulated.Accepted >= 20)))
                {
                    if (drones != null && !drones.Verified) return;
                    if (campaign?.World?.Verified == false) return;
                    RemoteTarget probe = null;
                    if (third != null && !guest) targets.TryGetValue(third.Actor,out probe);
                    else foreach (var target in targets.Values) probe = target;
                    if (!guest && (probe == null || probe.Writes < 3)) return;
                    if (campaign != null && session.StageNumber > 0)
                    {
                        if (CampaignTravel.ChainTrial)
                        {
                            campaign.ContinueChain(player, local, shared, enemies);
                            return;
                        }
                        if (!campaign.CheckRespawn(player, local) || !campaign.CheckCarry(shared) || !campaign.VerifyActors(guest, enemies)) return;
                        Logger.LogInfo("PASS whole party reached next facility");
                        Logger.LogInfo("PASS Hub capture with independent desktop peer");
                        StopSession();
                        StartCoroutine(QuitAfterCleanup());
                        return;
                    }
                    if (campaign != null && campaign.TrialHub) { campaign.TestHub(); return; }
                    if (campaign != null && campaign.TrialExit) { campaign.TestNext(shared); return; }
                    if (campaign != null && !guest && !campaign.Loot.CheckHostPocket(shared, now)) return;
                    if (campaign != null && !campaign.Doors.Verified) return;
                    if (healingTrial != null)
                    {
                        if (healingTrial.Check(now, local, probe)) healingTrial = null;
                        return;
                    }
                    if (effectTrial != null)
                    {
                        if (effectTrial.Check(now,probe)) effectTrial = null;
                        return;
                    }
                    if (gunTrial != null)
                    {
                        if (gunTrial.Check(now,probe)) gunTrial = null;
                        return;
                    }
                    if (campaign != null && !campaign.Loot.Verified)
                    {
                        campaign.Loot.Check(shared, session, guest, now);
                        return;
                    }
                    if (recycler != null && !recycler.Verified)
                    {
                        recycler.Check();
                        return;
                    }
                    if (bankingTrial && !bank.Verified) return;
                    if (pauseAt == 0)
                    {
                        if (third != null)
                        {
                            if (!third.StartPause(appearance,shared,now,wallets)) return;
                        }
                        else if (guest && DisconnectTrial) appearance.DrawTetherTrial();
                        pauseAt = now + 1000;
                        resumeAt = pauseAt + (DisconnectTrial ? 32500 : RemoteTrack.TimeoutMs + 900);
                    }
                    if (!guest && DisconnectTrial && third == null) shared.CheckDisconnect(now);
                    if (guest && DisconnectTrial && now >= pauseAt+5000 && (Paused(now) || now >= resumeAt+2000))
                    {
                        appearance.ChangeTrialPack(!Paused(now));
                        if (!Paused(now)) appearance.VerifyBlockedTrial(session.WaitingForGear);
                    }
                    if (trialLook && guest && capturedLook && now > resumeAt + 1500) appearance.DrawTrial();
                    if (trialLook && (!capturedLook || (guest ? appearance.DrawFrames < 10 : !sawDraw))) return;
                    if (now < resumeAt + (guest ? 2500 : 1000)) return;
                    if (!guest && (!sawDisconnect || session.Accepted < resumedPackets + 10)) return;
                    if (pingTrial != null && (!voice.Verified || pings == null ||
                        !pingTrial.Done(session, pings, player.Head.position, guest, now))) return;
                    if (handoff != null && !handoff.Done(shared, player, session, guest, now, viewsByPlayer)) return;
                    if (revive != null && !revive.Done(now, player, local, probe, session)) return;
                    if (trial != null)
                    {
                        if (confirmedHitAt == 0)
                        {
                            if (!trial.Update(player, probe, now, reply, local)) return;
                            if (RemoteHitbox.ArmorTrial) trial.FireAtHand(player,probe,items);
                            confirmedHitAt = now;
                            Logger.LogInfo("PASS live Sosig selected visible remote player");
                        }
                        if (LieTrial.On && !LieTrial.Done) { if (!LieTrial.Started) StartCoroutine(LieTrial.Run(player, probe, items, appearance.Look, Marker)); return; }
                        if (now - confirmedHitAt < 850) return;
                        if (RemoteHitbox.ArmorTrial && probe.Armor.Count != 0)
                        {
                            if (now - confirmedHitAt > 8000) throw new InvalidOperationException("Host retained removed armor.");
                            return;
                        }
                        if (reply != null && !reply.HostDone(trial.Observer, fire, now - confirmedHitAt)) return;
                        if (RemoteHitbox.ArmorTrial)
                        {
                            trial.CheckHand(player,probe);
                            if (!probe.Armor.Reduced) throw new InvalidOperationException($"No protected hits, regions={probe.Armor.Count}");
                            Logger.LogInfo("[Armor] PASS native protection reduced guard damage and cleared after removal.");
                        }
                        Logger.LogInfo($"Final host target health={probe.Health:R}");
                        if (simulated != null && (!simulated.LocalHealth.HasValue ||
                            simulated.LocalHealth.Value.Health != probe.Health)) return;
                    }
                    if (combatTest && guest)
                    {
                        if (appliedRevision.GetValueOrDefault() < 2 || now - lastAppliedAt < 1400) return;
                        if (RemoteHitbox.ArmorTrial && !appearance.TrialRemoveArmor(now)) return;
                        if (player.CurrentHealth != session.LocalHealth.Value.Health || player.CurrentHealth >= player.MaxHealth)
                            throw new InvalidOperationException("Native health diverged from the host.");
                        if (reply != null)
                        {
                            var eye = Offset(Capture(player.Head));
                            if (!reply.GuestDone(items, fire, session, new Vector3(eye.X, eye.Y, eye.Z), now)) return;
                        }
                        if (!enemies.Verified) throw new InvalidOperationException("Enemy view trial incomplete.");
                        Logger.LogInfo($"Final guest target health={player.CurrentHealth:R}");
                        Logger.LogInfo($"PASS native guest health updated to {player.CurrentHealth}");
                    }
                    if (third != null && !third.Finished()) return;
                    if (campaign != null && !campaign.VerifyActors(guest, enemies)) return;
                    if (campaign != null)
                    {
                        foreach (var id in avatars.Keys)
                            if (!viewsByPlayer.TryGetValue(id, out var avatar) || !avatar.Dressed)
                                throw new InvalidOperationException("Missing remote body, outfit or gloves after scene load.");
                        Logger.LogInfo("PASS mirror body, outfit and gloves in facility");
                    }
                    if (!guest) Logger.LogInfo("PASS avatar expiry and recovery after interrupted tracking");
                    if (!guest)
                    {
                        probe.VerifyFilter(player.AIEntity, !combat || local.Phase == Life.Standing);
                        Logger.LogInfo("PASS native AI writer and opposing-team threat filter for both targets");
                    }
                    if (session.Playing && !guest && !campaign.TrialExit) storage.CreditTest?.VerifyKills(player, probe, shared, targets);
                    if (session.Playing && !campaign.TrialExit && !guest)
                    {
                        storage.VerifyInternalMagazineStash(items,player.Head.position,shared);
                        storage.VerifyHost(items,player.Head.position);
                        if (third != null) session.VerifyBurst(wallets);
                    }
                    if (session.Playing) Logger.LogInfo("PASS campaign layout agreement and facility tracking");
                    if (session.Playing && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HUB_EXIT") == "1")
                    {
                        campaign.TestHub();
                        return;
                    }
                    if (session.Playing && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_WIPE") == "1")
                    {
                        testingWipe = true;
                        wipeAt = now + 4000;
                        return;
                    }
                    if (session.Playing && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_NEXT") == "1")
                    {
                        if (!guest) local.Damage(local.Maximum);
                        campaign.TestNext(shared);
                        return;
                    }
                    Logger.LogInfo(pair ? "PASS Hub capture with independent desktop peer" :
                        "PASS Hub capture, two-way loopback and avatar creation");
                    StopSession();
                    handoff?.Cleanup();
                    trial?.Cleanup();
                    reply?.Cleanup();
                    StartCoroutine(QuitAfterCleanup());
                }
            }
            catch (Exception error)
            {
                if (!smoke && campaign?.Rejoining != null)
                {
                    Logger.LogError(error);
                    AbortGuestReturn();
                    return;
                }
                if (CarriesOn(error)) return;
                Fail(error);
            }
        }

        private static byte Pressure(InteractionHand hand) => (byte)Mathf.RoundToInt(255 * Mathf.Clamp01(
            Singleton<Footlong.Input>.I.GetAxis1D(Footlong.Input.XRKeyCode.Trigger, hand.xrHand)));

        private bool CanPing(ulong id)
        {
            if (id == session.LocalId) return local.Phase <= Life.Down;
            return targets.TryGetValue(id, out var target) && target.Member.Phase <= Life.Down;
        }

        private void Damaged(Footlong.Damage.DamageSummary hit)
        {
            // Player.Damage invokes this event before deciding whether to start solo death.
            // Keep the scripted survivor alive through crossfire until the trial downs them.
            // The unattended route driver waits motionless in the spawn volume.
            // Keep its scripted 30% respawn value between departure checks.
            if (smoke && CampaignTravel.FullTrial && !guest && session != null && session.StageNumber > 0 &&
                local.Phase == Life.Standing)
            {
                player.SetHealth(local.Health);
                return;
            }
            if (trial?.TestSwitch == true && local.Phase == Life.Standing)
            {
                player.SetHealth(player.MaxHealth);
                return;
            }
            if (!guest && local.Phase == Life.Standing)
            {
                float lost = Mathf.Max(0, local.Health - player.CurrentHealth);
                local.Damage(lost);
                if (lost > 0) Grudge(session.LocalId, hit.source.entity);
                if (hit.amount > 0) { OnHurt(session.LocalId, player.Head, hit.position, hit.amount); Shove(session.LocalId, player.Head, hit.position, hit.direction, hit.amount); }
            }
            if (player.CurrentHealth <= 0) player.SetHealth(1);
        }

        private readonly RaycastHit[] reachHits = new RaycastHit[32];
        private string obstruction;

        private bool ClearReach(TrackedPose from, TrackedPose to)
        {
            var eye = new Vector3(from.X, from.Y, from.Z);
            var delta = new Vector3(to.X, to.Y, to.Z) - eye;
            int hits = Physics.RaycastNonAlloc(eye, delta.normalized, reachHits, delta.magnitude,
                Singleton<AIManager>.I.environmentLayerMask & ~(1 << 11), QueryTriggerInteraction.Ignore);
            if (hits == reachHits.Length) return false;
            for (int i = 0; i < hits; i++)
            {
                var c = reachHits[i].collider;
                if (!c || c.transform.IsChildOf(player.transform) || c.GetComponentInParent<PlayerHitbox>() ||
                    c.GetComponentInParent<RemoteHitbox>()) continue;
                if (revive != null && obstruction != c.name)
                {
                    obstruction = c.name;
                    Debug.Log($"[CoopTrial] Reach blocked by {c.name} layer={c.gameObject.layer} root={c.transform.root.name}");
                }
                return false;
            }
            return true;
        }

        private void SyncHealth(long now)
        {
            HealthSnapshot state;
            if (guest)
            {
                if (!session.LocalHealth.HasValue) return;
                state = session.LocalHealth.Value;
            }
            else
            {
                foreach (var entry in session.Tracks)
                    squad.Track(entry.Key, entry.Value.Latest, entry.Value.ReceivedAt);
                SimulateBody(session.LocalId,local,now);
                foreach (var entry in targets) SimulateBody(entry.Key,entry.Value.Member,now);
                squad.Home = MayRespawn;
                MendParty();
                if (session.Server) KeepServer(now);
                squad.Tick(now, session.WaitingForPartyPoses(now) || ServerWaits(now));
                MendWounds(session.LocalId, local, now);
                foreach (var entry in targets) MendWounds(entry.Key, entry.Value.Member, now);
                if (revive != null && now - lastReport >= 1500)
                {
                    lastReport = now;
                    foreach (var entry in targets)
                    {
                        var other = entry.Value.Member;
                        var head = local.Pose.Head;
                        var hand = other.Pose.LeftHand;
                        Debug.Log($"[CoopTrial] Reach {new Vector3(head.X,head.Y,head.Z)} from {new Vector3(hand.X,hand.Y,hand.Z)} ages={now-local.Seen}/{now-other.Seen} clear={ClearReach(other.Pose.Head,head)} progress={local.State.Progress}/{other.State.Progress}");
                    }
                }
                state = local.State;
                bool resend = now - lastHealthSend >= 150;
                SendHealth(session.LocalId, state, resend);
                foreach (var entry in targets)
                {
                    entry.Value.SyncLife();
                    if (!smoke || !tradePark.DelayHealth(session,entry.Key,shared,now))
                        SendHealth(entry.Key, entry.Value.Member.State, resend);
                }
                if (resend) lastHealthSend = now;
            }
            revive?.BeforeGate(player, items, state.Phase);
            gate.Set(session.AwaitingHazard ? Life.Down : state.Phase, hostExtracted);
            revive?.AfterGate(player, state.Phase);
            StandAtBody(state);
            if (state.Phase == Life.Down) CatchUp(now);
            ShowHolding();
            float native = state.Phase == Life.Standing ? state.Health : 1;
            if (guest && state.Phase == Life.Standing && appliedPhase == Life.Standing) LostHealth(player.CurrentHealth, native);
            if (player.CurrentHealth != native) player.SetHealth(native);
            if (appliedRevision != state.Revision)
            {
                if (state.Phase != Life.Down || appliedPhase != Life.Down)
                    Logger.LogInfo($"Applied host health revision {state.Revision}: {state.Health} ({state.Phase})");
                appliedRevision = state.Revision;
                if (appliedPhase == Life.Down && state.Phase == Life.Standing) wokeAt = now;
                appliedPhase = state.Phase;
                lastAppliedAt = now;
            }
            TickRespawn(state, now);
            ShowStars(session.LocalId, state);
            foreach (var entry in avatars)
            {
                HealthSnapshot teammate;
                if (guest)
                {
                    if (!session.HealthStates.TryGetValue(entry.Key, out teammate)) continue;
                }
                else teammate = targets[entry.Key].Member.State;
                ShowStars(entry.Key, teammate);
                NoteRespawn(entry.Key, teammate, now);
                var head = entry.Value[0];
                var renderer = head.GetChild(0).GetComponent<Renderer>();
                var color = teammate.Phase == Life.Standing ? new Color(.05f, .8f, .95f) :
                    teammate.Phase == Life.Down ? Color.Lerp(Color.red, Color.green, teammate.Progress / (float)Squad.WakeFull) :
                    Color.gray;
                if (viewsByPlayer.TryGetValue(entry.Key, out var avatar) && avatar.HasBody)
                {
                    renderer.enabled = false;
                    var links = BodyFor(entry.Key);
                    if (revive != null && !revive.Captured && teammate.Progress >= 2000 && links != null)
                    {
                        avatar.CaptureFall();
                        revive.Captured = true;
                    }
                }
                tint.SetColor("_BaseColor", color);
                renderer.SetPropertyBlock(tint);
            }
        }

        private void SendHealth(ulong id, HealthSnapshot state, bool resend)
        {
            if (!resend && health.TryGetValue(id, out var previous) &&
                (previous.Revision == state.Revision || (previous.Phase == Life.Down && state.Phase == Life.Down)))
                return;
            health[id] = state;
            session.PublishHealth(id, state);
        }

        private bool Paused(long now) => pauseAt != 0 && now >= pauseAt && now < resumeAt;

        private TrackedPose Offset(TrackedPose pose)
        {
            var delta = combatTest && guest ? new Vector3(-1.41f, 0, -1.24f) :
                trial?.Displacement ?? Vector3.right;
            return new TrackedPose(pose.X + delta.x, pose.Y, pose.Z + delta.z, pose.Qx, pose.Qy, pose.Qz, pose.Qw);
        }

        internal static TrackedPose Capture(Transform source)
        {
            Vector3 p = source.position;
            Quaternion q = source.rotation;
            return new TrackedPose(p.x, p.y, p.z, q.x, q.y, q.z, q.w);
        }

        private Transform Marker(string label, float diameter)
        {
            if (!markerMaterial)
            {
                // The port loads URP shaders from game bundles outside Shader.Find's registry.
                var shader = Array.Find(Resources.FindObjectsOfTypeAll<Shader>(),
                    candidate => candidate.name == "Universal Render Pipeline/Unlit" && candidate.isSupported);
                if (!shader || !shader.isSupported)
                    throw new InvalidOperationException("Hub marker shader unavailable.");
                markerMaterial = new Material(shader);
                markerMaterial.SetColor("_BaseColor", new Color(.05f, .8f, .95f));
            }
            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.GetComponent<Renderer>().sharedMaterial = markerMaterial;
            marker.name = "Co-op " + label;
            marker.GetComponent<Collider>().enabled = false;
            var anchor = new GameObject(marker.name + " anchor").transform;
            marker.transform.SetParent(anchor, false);
            marker.transform.localScale = new Vector3(diameter, diameter, diameter * 1.25f);
            return anchor;
        }

        internal static void Move(Transform marker, TrackedPose pose, float blend)
        {
            var position = new Vector3(pose.X, pose.Y, pose.Z);
            var rotation = new Quaternion(pose.Qx, pose.Qy, pose.Qz, pose.Qw);
            if ((marker.position - position).sqrMagnitude > 4f) blend = 1;
            marker.SetPositionAndRotation(Vector3.Lerp(marker.position, position, blend),
                Quaternion.Slerp(marker.rotation, rotation, blend));
        }

        private long returnDeadline;
        private bool DownedRestart => smoke && RejoinTrial != null && session.StageNumber == 1 &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN_DOWN") == "1";

        private readonly TrackedPose[] shownPlaces = new TrackedPose[7];
        private void Render()
        {
            removed.Clear();
            foreach (var avatar in avatars)
            {
                ulong id = avatar.Key;
                if (!session.Parked(id))
                {
                    if (!session.Tracks.ContainsKey(id) || GotOut(id) || session.IsServer(id)) removed.Add(id);
                    else if (!guest && !targets[id].Member.Connected)
                    {
                        squad.Join(id,player.MaxHealth);
                        targets[id].SetConnected(true);
                        if (DisconnectTrial && RejoinTrial != null)
                        {
                            targets[id].VerifyFilter(player.AIEntity, local.Phase == Life.Standing);
                            targets[id].CheckParking(false);
                        }
                        if (EarlyReturnTrial && !earlyResumed) CheckEarlyHost(id);
                        else if (ColdReturnTrial || ColdRescueTrial || TradePark) MeasureColdReturn(id);
                        Logger.LogInfo(targets[id].Member.Phase == Life.Down ?
                            "Reconnected to downed avatar." : "Reconnected to standing avatar.");
                        if (DisconnectTrial && session.RouteChanges > 0)
                            Logger.LogInfo("PASS verified new guest endpoint on reconnect.");
                    }
                    continue;
                }
                if (session.Looks.TryGetValue(id,out var frozen) && viewsByPlayer.TryGetValue(id,out var view))
                    view.SyncParkedWear(frozen,combat ? guns[id] : null);
                // In a raid the body stands there and can be shot until its player is back.
                if (session.Raid && !session.Released(id)) continue;
                if (!guest && targets[id].Member.Connected)
                {
                    if (RepeatHandsTrial && session.RouteChanges == 1)
                    {
                        session.VerifyLooseTrial(id);
                        Logger.LogInfo("[Rejoin] PASS four loose pickups confirmed after restart.");
                    }
                    if (TradePark || ColdReturnTrial || ColdRescueTrial || EarlyReturnTrial && !earlyResumed) earlyLastPose = session.ParkedTrialTime(id);
                    if (DisconnectTrial && RejoinTrial != null) targets[id].CheckParking(true);
                    if (DownedRestart)
                    {
                        var member = targets[id].Member;
                        if (member.Phase != Life.Standing || member.Health != member.Maximum - 27)
                            throw new InvalidOperationException("Expected original wounded guest.");
                        member.Damage(member.Maximum);
                        Logger.LogInfo($"[Rejoin] Downed original guest before parking stage={session.StageNumber} owner={id}");
                    }
                    squad.Leave(id);
                    targets[id].SetConnected(false);
                    if (DisconnectTrial && RejoinTrial != null)
                    {
                        targets[id].VerifyFilter(player.AIEntity, local.Phase == Life.Standing);
                        targets[id].CheckParking(false);
                    }
                    if (third != null && id != third.Actor)
                        throw new InvalidOperationException("Passive observer parked during trial.");
                    sawDisconnect = true;
                    resumedPackets = session.Accepted;
                    Logger.LogInfo("Keeping disconnected avatar in level.");
                }
            }
            foreach (var id in removed) RemoveAvatar(id);
            if (smoke && third == null && removed.Count != 0)
            {
                sawDisconnect = true;
                resumedPackets = session.Accepted;
            }
            foreach (var entry in session.Tracks)
            {
                if (GotOut(entry.Key) || session.IsServer(entry.Key)) continue;
                float blend = 1 - Mathf.Exp(-Time.unscaledDeltaTime * 20);
                if (!avatars.TryGetValue(entry.Key, out var markers))
                {
                    markers = new[] { Marker("head", .2f), Marker("left", .09f), Marker("right", .09f) };
                    avatars.Add(entry.Key, markers);
                    if (combat) guns.Add(entry.Key, new[] { new HeldGunView { Owner = entry.Key, Side = Side.Left }, new HeldGunView { Owner = entry.Key, Side = Side.Right } });
                    if (!guest)
                    {
                        var target = new RemoteTarget(player, markers[0], squad.Join(entry.Key, player.MaxHealth));
                        targets.Add(entry.Key, target);
                        ulong owner = entry.Key;
                        target.Hurt = (who, at, amount) => { Grudge(owner, who.LastAttacker); OnHurt(owner, markers[0], at, amount); Shove(owner, markers[0], at, Vector3.zero, amount); };
                        if (combat)
                        {
                            target.AttachHitboxes(player, markers[1], markers[2]);
                        }
                    }
                    blend = 1;
                    Logger.LogInfo("Remote tracking connected.");
                    // In the Hub a guest finds the others already there.
                    if (combat || !guest) arriving[entry.Key] = clock.ElapsedMilliseconds + 12000;
                }
                PoseFrame frame = entry.Value.Latest;
                bool even = entry.Value.Show(clock.Elapsed.TotalMilliseconds, shownPlaces);
                float follow = blend == 1 ? 1 : 1 - Mathf.Exp(-Time.unscaledDeltaTime * (even ? 70 : 20));
                Move(markers[0], even ? shownPlaces[0] : frame.Head, follow);
                Move(markers[1], even ? shownPlaces[1] : frame.LeftHand, follow);
                Move(markers[2], even ? shownPlaces[2] : frame.RightHand, follow);
                if (combat)
                {
                    var pairViews = guns[entry.Key];
                    var left = pairViews[0].Render(items, even ? session.VisibleGun(entry.Key,frame.LeftGun).At(shownPlaces[3], shownPlaces[4]) : session.VisibleGun(entry.Key,frame.LeftGun), follow);
                    var right = pairViews[1].Render(items, even ? session.VisibleGun(entry.Key,frame.RightGun).At(shownPlaces[5], shownPlaces[6]) : session.VisibleGun(entry.Key,frame.RightGun), follow);
                    if (!guest)
                    {
                        var actor = targets[entry.Key];
                        actor.OrderTrack = entry.Value;
                        actor.OrderOwner = entry.Key;
                        actor.OrderLook = session.Looks.TryGetValue(entry.Key,out var outfit) ? outfit : null;
                        targets[entry.Key].Arms = new Footlong.AI.ArmedComp(false, left.present || right.present)
                        {
                            firearmAimA = left, firearmAimB = right
                        };
                    }
                }
                if (session.Looks.TryGetValue(entry.Key, out var look) && look.Seen[0])
                {
                    if (!viewsByPlayer.TryGetValue(entry.Key, out var view))
                        viewsByPlayer.Add(entry.Key, view = new PlayerView(items, markers) { Owner = combat ? entry.Key : 0, Id = entry.Key });
                    if (combat && !guest) targets[entry.Key].Armor.Update(items, look);
                    view.Speech = voice?.Level(entry.Key) ?? 0;
                    view.Wear(Clothes.For(entry.Key), Clothes.IsHidden(entry.Key));
                    view.Update(look, blend, combat ? guns[entry.Key] : null, BodyFor(entry.Key),
                        view.Emerging ? shared?.HeldBy(entry.Key) : null);
                    if (view.Wounds == 0 && view.Dressed) Repaint(entry.Key, view);
                    if (smoke && RejoinTrial == "write" && AvatarSource.TravelHands)
                        view.CheckRemoteStacks(look,session.StageNumber,shared,entry.Key,guest);
                    view.ShowTag(session.NameOf(entry.Key) ?? "Player", player.Head.position, TagColor(entry.Key));
                    if (combat && !guest)
                    {
                        view.AlignHands(targets[entry.Key], frame, look, shared.SupportHand(entry.Key,frame));
                        view.AlignBody(targets[entry.Key]);
                    }
                    if (trialLook && !capturedLook && pauseAt != 0 && clock.ElapsedMilliseconds > resumeAt + 500)
                    {
                        if (frame.LeftSlot.Capacity != Holster.Occupied && frame.RightSlot.Capacity != Holster.Occupied)
                            throw new InvalidOperationException("Remote belt missing occupied holster.");
                        Debug.Log($"[Look] Received native holsters L={frame.LeftSlot.Capacity} R={frame.RightSlot.Capacity}");
                        if (frame.Slot(Side.FirstPocket).Capacity == 0 ||
                            (!guest && frame.Slot(Side.FirstPocket + 8).Capacity == 0))
                            throw new InvalidOperationException("Missing remote belt or rig mount.");
                        view.Capture(look, guest);
                        capturedLook = true;
                    }
                    if (trialLook && capturedLook && !guest && !sawDraw && look.Count == 0 && frame.RightSlot.Capacity > 0 && frame.RightSlot.Capacity < Holster.Occupied && view.HasLooseMagazine && view.ChangedTrialGear(look) && view.HasHandMagazine(look, guns[entry.Key][1]))
                    {
                        sawDraw = true;
                        Debug.Log("[Look] PASS personal spare magazine visible in left hand.");
                        Debug.Log("[Look] PASS live outfit swap, hat removal, default gloves and retained belt.");
                        Debug.Log("[Look] PASS remote holster cleared. Magazine and Magma45 visible on drawn pistol.");
                    }
                }
            }
        }

        private void RemoveAvatar(ulong id)
        {
            if (viewsByPlayer.TryGetValue(id, out var viewPlayer))
            {
                viewPlayer.Dispose();
                viewsByPlayer.Remove(id);
            }
            if (targets.TryGetValue(id, out var target))
            {
                squad.Leave(id);
                target.Dispose();
                targets.Remove(id);
            }
            if (guns.TryGetValue(id, out var views))
            {
                foreach (var view in views) view.Dispose();
                guns.Remove(id);
            }
            foreach (var marker in avatars[id]) if (marker) Destroy(marker.gameObject);
            avatars.Remove(id);
            Forget(id);
            if (stars.TryGetValue(id, out var ring)) { ring.Dispose(); stars.Remove(id); }
            Logger.LogInfo("Remote tracking removed.");
        }

        private static System.Collections.IEnumerator QuitAfterCleanup()
        {
            // Allow deferred Destroy and native joint teardown to run with the scene still alive.
            yield return null;
            yield return null;
            Application.Quit();
        }

        // One thing that vanished at the wrong moment must not end everybody's run. The next frame starts afresh.
        // What the mod itself declares wrong still ends the session, and so does an error that stays.
        private bool placed;
        private float slips;
        private long lastSlip;
        private bool CarriesOn(Exception error)
        {
            if (smoke || ownTrial != null || !placed || session == null ||
                error is not (NullReferenceException or MissingReferenceException or KeyNotFoundException or IndexOutOfRangeException)) return false;
            long now = clock.ElapsedMilliseconds;
            slips = Mathf.Max(0, slips - (now - lastSlip) / 250f) + 1;
            lastSlip = now;
            if (slips > 60) return false;
            if (slips < 4) Logger.LogError(error);
            return true;
        }

        private bool shopsShut;
        private void ShopsShut()
        {
            if (shopsShut) return;
            shopsShut = true;
            message = "A shopkeeper died. Shops open again after a run.";
            Logger.LogWarning("[Shops] A shopkeeper died. The shops stay shut in this Hub. The room goes on.");
        }

        private void Fail(Exception error)
        {
            Logger.LogError(error);
            if ((smoke && !guest) || MenuShopHub) session?.DisconnectHub();
            if (MenuShopHub) message = "Hub session ended. Check shops and reconnect.";
            StopSession();
            handoff?.Cleanup();
            if (smoke || ownTrial != null) Application.Quit(1);
        }

        private void OnApplicationQuit()
        {
            ReturnSettings();
            if (session == null || session.Sandbox) return;
            try { orders?.SaveFinal(clock.ElapsedMilliseconds, quitting: true); }
            catch (Exception error) { Logger.LogError(error); }
        }

        private void StopSession()
        {
            pendingShopReturn = null;
            menuShopWaitUntil = 0;
            entering = false;
            LeaveRaid();
            LeaveRunSquads();
            fairness?.Dispose();
            fairness = null;
            MapMods.Leave();
            EndRest();
            restLeave = false;
            try { StopCampaign(); }
            finally
            {
                // Never let a failed native restore leave the old role, room
                // advertisement or gameplay socket available to a later join.
                var oldSession = session;
                var oldDiscovery = discovery;
                var flags = hostFlags;
                hostFlags = null;
                discovery = null;
                RoomUpgrades.Close();
                session = null;
                try { flags?.Dispose(); }
                finally
                {
                    try { if (shopObserver) HubShopRuntime.Close(oldSession); }
                    finally
                    {
                        try { oldSession?.Dispose(); }
                        finally { oldDiscovery?.Dispose(); }
                    }
                }
            }
        }

        private void StopCampaign()
        {
            var endingRewards = personal;
            personal = null;
            ownRewards = null;
            try { endingRewards?.Dispose(); }
            catch (Exception error) { Logger.LogError(error); }
            rewards?.Dispose();
            rewards = null;
            var closingOrders = orders;
            orders = null;
            if (session != null && !session.Sandbox)
            {
                try { closingOrders?.SaveFinal(clock.ElapsedMilliseconds, quitting: false); }
                catch (Exception error) { Logger.LogError(error); }
            }
            // Travel calls LeaveScene before native hand serialization.
            // Only release the desktop grips early at session shutdown.
            appearance?.ReleaseTravelHands();
            try { LeaveScene(); }
            finally
            {
                if (hostFlags != null)
                {
                    hostFlags.Dispose();
                    hostFlags = null;
                }
            }
            campaign?.Dispose();
            campaign = null;
            storage?.Dispose();
            storage = null;
            simulated?.Dispose();
            simulated = null;
            difficulty?.Dispose();
            difficulty = null;
            carried.Clear();
            returned = testingWipe = false;
            hubVerifiedAt = 0;
            sceneHandle = 0;
            local = null;
            appliedPhase = Life.Standing;
            squad = new Squad();
            wallets = new Wallets();
            sequence = 0;
            ticketStage = -1;
            nextTicketCheck = 0;
            arrived = spawning = false;
        }

        private void LeaveScene()
        {
            ClearBodies();
            CloseEvents();
            HideOwnBody();
            helping = 0;
            helpingHand = Side.None;
            leftHold.Release();
            rightHold.Release();
            placed = shopsShut = false;
            if (player && local != null) player.OnTakeDamage -= Damaged;
            deliveries?.Dispose();
            deliveries = null;
            greetings?.Dispose();
            greetings = null;
            orderCredit?.Dispose();
            orderCredit = null;
            hubNpc?.Dispose();
            hubNpc = null;
            wrist?.Dispose();
            wrist = null;
            campaign?.Doors?.Dispose();
            campaign?.World?.Dispose();
            voicePage?.Dispose();
            voicePage = null;
            voice?.Dispose();
            voice = null;
            blasts?.Dispose();
            blasts = null;
            pings?.Dispose();
            pings = null;
            nativeHealing?.Dispose();
            LeaveRegen();
            nativeHealing = null;
            healingTrial = null;
            effectTrial = null;
            gunTrial = null;
            quadDamage?.Dispose();
            quadDamage = null;
            ammo?.Dispose();
            ammo = null;
            if (session != null)
            {
                session.ApplyHazard = null;
                session.AllowInteraction = null;
            }
            PortGameEvents.Explosion -= OnExplosion;
            gate?.Dispose();
            gate = null;
            stashPanel?.Dispose();
            stashPanel = null;
            recycler?.Dispose();
            recycler = null;
            menuShopWaitUntil = 0;
            if (shopTrial || menuShops)
            {
                if (menuShops && guest) session?.ConfirmMenuShops(0,null);
                if (guestProjection != null && HubShopRuntime.IsBound(guestProjection)) GuestShopLifetime.Retire();
                hostFlags?.LeaveHub();
                guestProjection = null;
                shopHub = null;
                nativeShopMask = null;
            }
            stores?.Dispose();
            stores = null;
            bank?.Dispose();
            bank = null;
            sandboxItems?.Dispose();
            sandboxItems = null;
            hubInventory = null;
            if (campaign != null) campaign.HoldTravel = null;
            handovers?.Dispose();
            handovers = null;
            hubLoans?.Dispose();
            hubLoans = null;
            tradePark.CleanupPickup();
            shared?.Dispose();
            shared = null;
            fire?.Dispose();
            fire = null;
            drones?.Dispose();
            drones = null;
            enemies?.Dispose();
            enemies = null;
            if (session != null) { session.DropWearable = null; session.RemoveWearable = null; session.CanRemoveWearable = null; session.GearBlocked = null; session.SpawnPersonal = null; }
            appearance?.CleanupTrial();
            appearance?.ReleaseLoose();
            appearance = null;
            recoveryPrompt.Dispose();
            player = null;
            appliedRevision = null;
            health.Clear();
            removed.Clear();
            removed.AddRange(avatars.Keys);
            foreach (var id in removed) RemoveAvatar(id);
            if (markerMaterial) Destroy(markerMaterial);
            markerMaterial = null;
        }

        private void OnApplicationFocus(bool focused)
        {
            appFocused = focused;
            voice?.SetFocused(focused);
        }

        private void OnApplicationPause(bool paused)
        {
            appPaused = paused;
            voice?.SetPaused(paused);
        }

        private void OnDestroy()
        {
            sameScene?.Release();
            LivePause.Set(false);
            OwnGear.Stop();
            OwnFigure.Stop();
            BotVoice.Stop();
            CloseGuide();
            OptionsPage.Close();
            RaidScreen.Stop();
            try { startupTrial?.UnpatchSelf(); CloseStation(); StopSession(); cleanup?.Dispose(); EpicNet.Close(); }
            finally
            {
                try
                {
                    if (shopObserver)
                    {
                        try { HubShopRuntime.DrainStopped(); }
                        finally
                        {
                            HubShopRuntime.Dispose();
                            shopObserver = false;
                        }
                    }
                }
                finally { LostHostGuard.End(); }
            }
        }
    }
}
