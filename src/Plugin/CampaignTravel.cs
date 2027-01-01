using System;
using System.Linq;
using System.Collections.Generic;
using Footlong.Serialization;
using Footlong;
using Footlong.Content;
using UnityEngine;
using HarmonyLib;

namespace RetubedCoop
{
    internal sealed partial class CampaignTravel : IDisposable
    {
        private bool loading, reported;
        internal readonly RaidMode Raid;
        private static CampaignTravel active;
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.campaign");
        private readonly PoseSession network;
        private readonly bool client, smoke;
        private long time, joined;
        private bool launched;

        private readonly CampaignStock stock;

        private static bool RestockAfterLevel()
        {
            if (active == null) return true;
            if (!active.network.Sandbox) active.stock?.CompletedLevel();
            return false;
        }

        public CampaignTravel(PoseSession session, bool guest, bool trial, Wallets wallets,CampaignStorage storage, RaidMode retained = null)
        {
            network = session;
            client = guest;
            smoke = trial;
            active = this;
            SharedSize?.SetValue(null,(Func<int>)SharedLevelSize);
            SharedToggles?.SetValue(null,(Func<int>)SharedLevelToggles);
            this.wallets = wallets;
            stock = storage?.Stock;
            Raid = retained?.Rebind(session, guest) ?? new RaidMode(session,guest);
            FacilityDrones.Install(patch,session,guest);
            PatchHistory(storage?.HistoryPath);
            PatchRescueRoom();
            patch.Patch(AccessTools.Method(typeof(StoreManager),"CompletedFacilityLevel"),
                prefix:new HarmonyMethod(typeof(CampaignTravel),nameof(RestockAfterLevel)));
            PatchLoadout();
            PatchBlueprints();
            network.RaidBlueprints = localBlueprints != null;
            network.LoadoutWallets = wallets;
            network.ValidLoadoutPrice = ValidLoadoutPrice;
            network.GuestKitCommitted = GuestKitCommitted;
            patch.Patch(AccessTools.Method(typeof(Player),nameof(Player.RestoreHolding)),
                prefix:new HarmonyMethod(typeof(CampaignTravel),nameof(BeginRestoreGrip)),
                finalizer:new HarmonyMethod(typeof(CampaignTravel),nameof(EndRestoreGrip)));
            patch.Patch(AccessTools.Method(typeof(InteractionHand),nameof(InteractionHand.ForceGrab)),
                prefix:new HarmonyMethod(typeof(CampaignTravel),nameof(UseStackGrip)));
            patch.Patch(AccessTools.Method(typeof(FacilitySpawnRoom), "SpawnPlayer"),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(SkipReplacementLoadout)));
            PatchSandbox();
            patch.Patch(AccessTools.Method(typeof(FacilityPanel), "GoToFacility",
                new[] { typeof(FacilityRun.Config), typeof(FacilityGameMode) }),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(AllowPanel)));
            patch.Patch(AccessTools.Method(typeof(SosigGrinder), "GrindPlayer"),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(AllowGrinder)));
            patch.Patch(AccessTools.Method(typeof(SosigGrinder), "PlayerFinishedGrinding"),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(FinishPanelGrind)));
            patch.Patch(AccessTools.Method(typeof(InventoryManager), "DumpInInventory",
                new[] { typeof(IEnumerable<CompoundObjectState>) }),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(AllowInventory)));
            patch.Patch(AccessTools.Method(typeof(Facility), "StartRun"),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(BeforeRun)),
                postfix: new HarmonyMethod(typeof(CampaignTravel), nameof(Started)) { after = new[] { ShuffleId } },
                finalizer: new HarmonyMethod(typeof(CampaignTravel), nameof(EndRunSelection)));
            patch.Patch(AccessTools.Method(typeof(FacilityBiome.Stage),nameof(FacilityBiome.Stage.GetLevel)),
                prefix:new HarmonyMethod(typeof(CampaignTravel),nameof(SelectVariant)));
        }

        // RestoreHolding normally supplies no grab point. MultiGrabInstance
        // responds by dropping the bundle and re-grabbing it mid-restore,
        // before the hand's motion samples are ready in a new scene.
        [ThreadStatic] private static InteractionHand restoringHand;
        private static readonly System.Reflection.FieldInfo stackGrip =
            AccessTools.Field(typeof(MultiGrabInstance),"grabPoint");

        private static void BeginRestoreGrip(Player __instance,Footlong.Input.XRHand __0,out InteractionHand __state)
        {
            __state = restoringHand;
            restoringHand = __instance.GetInteractionHand(__0);
            if ((active?.smoke == true && AvatarSource.TravelHands || PresencePlugin.LateHands) && restoringHand)
            {
                AvatarSource.PrepareDesktopHands(__instance);
                restoringHand.doNotDrop.Set(120);
            }
        }

        private static void EndRestoreGrip(InteractionHand __state) => restoringHand = __state;

        private static void UseStackGrip(InteractionHand __instance,Interactable __0,ref GrabPoint __1)
        {
            if (!ReferenceEquals(restoringHand,__instance) || __1 || !__0 ||
                !__0.TryGetComponent<MultiGrabInstance>(out var stack)) return;
            if (stackGrip?.GetValue(stack) is GrabPoint point && point) __1 = point;
            if (active?.smoke == true && AvatarSource.TravelHands) __0.disableHandlingAudio.Set(60);
        }

        internal GuestTicket Rejoining;
        internal bool RejectedTrialLayout;
        // Joins a running level for the first time, with what they had in the Hub.
        internal bool Newcomer;

        // Host: where the party is, for somebody who joins now.
        internal PoseSession.LevelPlace? Place()
        {
            var run = Facility.Run;
            var level = run?.GetCurrentLevel();
            if (level == null || !generated) return null;
            return new PoseSession.LevelPlace(run.currentStage.biome, run.currentStage.stage, level.level.RefId.ToString(), level.seed);
        }

        private static void SkipReplacementLoadout(ref FacilitySpawnRoom.StartingEquipment __0)
        {
            // Everybody still has what they carried.
            if (active != null && active.FirstOfKept) __0 = null;
            if (active?.Rejoining != null)
            {
                // The game hands out a kit on the first level only. Nobody starts without one.
                if (!active.Newcomer) __0 = null;
                else __0 ??= Facility.GetStartingEquipment(Facility.Run, active.Rejoining.LevelSeed + 100);
                if (active.Newcomer) Debug.Log($"[Join] Kit for a player who joins partway: {__0?.lootItems?.Count ?? __0?.itemDefs?.Count ?? 0} items.");
            }
            if (active == null || !active.LoadoutTrial || !active.client || active.currentStage != 0) return;
            if (active.Rejoining != null)
            {
                if (active.Newcomer || __0 != null) throw new InvalidOperationException("Returning player received a second kit.");
                Debug.Log("[Loadout] PASS returning player spawned without a second kit.");
                return;
            }
            int count = __0?.lootItems?.Count ?? __0?.itemDefs?.Count ?? 0;
            if (count == 0 || Facility.Run.config.GetLoadout() != active.ownLoadout) throw new InvalidOperationException("The guest did not get its loadout.");
            Debug.Log($"[Loadout] PASS guest started with {count} items of {active.ownLoadout.name}");
        }

        // The native grinder starts synchronously but calls Facility.StartRun
        // only after moving the player and fading the scene. Until then the
        // host still has a Hub session with no CampaignSeed.
        private SosigGrinder panelGrinder;
        // The others get ten seconds before the host takes them along. Then the lever is pulled again.
        private Action counted;
        private bool goNow;
        internal bool Counting => counted != null;
        // What the countdown is for, so nobody mistakes the campaign for a raid.
        internal string CountedFor { get; private set; } = "The level";
        // Host: true when another PC runs this level. The room goes there first, and the level starts there.
        internal Func<PoseSession.LeverPull, bool> Elsewhere;
        // Everybody has waited already.
        internal bool AtOnce;
        private bool CountFirst(Action pull, string what = "The level", PoseSession.LeverPull asked = default)
        {
            if (goNow || AtOnce || smoke || network.Tracks.Count == 0) return true;
            if (Counting) return false;
            if (asked.Kind != 0 && !asking && Elsewhere?.Invoke(asked) == true) return false;
            counted = pull;
            CountedFor = what;
            network.CountLevel(time, true);
            Debug.Log("[Campaign] The level starts in ten seconds. For: " + what);
            return false;
        }

        private void TickCount()
        {
            if (!Counting || network.LevelIn(time) > 0) return;
            var pull = counted;
            counted = null;
            network.CountLevel(time, false);
            goNow = true;
            try { pull(); }
            finally { goNow = false; }
        }

        internal Action<SosigGrinder, uint> RaidLever;
        // How long the Hub's machine takes for the host, while it runs.
        internal float PanelSeconds => !PullInterrupted && !network.CampaignSeed.HasValue && panelGrinder && panelGrinder.Grinding ? GroupGrind.Length(panelGrinder) : 0;

        internal bool PanelGrinding => PullInterrupted ||
            (!network.CampaignSeed.HasValue && panelGrinder && panelGrinder.Grinding);

        private static bool AllowPanel(FacilityPanel __instance, FacilityRun.Config __0, FacilityGameMode __1,
            SosigGrinder ___Grinder, bool ___Grinding)
        {
            var c = active;
            if (c == null) return true;
            if (c.network.CampaignSeed.HasValue || c.PanelGrinding || ___Grinding || !___Grinder ||
                !___Grinder.isActiveAndEnabled || ___Grinder.Grinding) return false;
            if (!c.HostConfirmed(__0?.GetLoadout())) return false;
            if (__0 != null && OnlyAlone(__0.campaign.ToString()))
            {
                if (!c.client && c.network.Tracks.Count == 0) return true;
                Notice = OnePlayer;
                return false;
            }
            if (c.client && !c.Asks || !c.client && !c.network.PartyReady ||
                __0 == null || !__0.isMultiLevelRun ||
                __0.mode.ToString() != "extref://footlong.base/FacilityGameMode/FGM_Campaign") return false;
            if (c.client) { c.AskCampaign(__0); return false; }
            if (c.Held || c.WaitingForBlueprints) return false;
            return c.CountFirst(() => { if (__instance) __instance.GoToFacility(__0, __1); }, c.network.NextRaid != PoseSession.RaidSquads.Off ? "The raid" : "The campaign", c.PullOf(__0)) && c.BeginPull(__instance,___Grinder,__0,__1);
        }

        private static bool AllowInventory(ref IEnumerable<CompoundObjectState> __0)
        {
            // Completed extractions are already credited to each campaign account.
            if (active == null || !active.network.CampaignSeed.HasValue ||
                !ReferenceEquals(__0, Facility.Run?.GetCurrentLevel()?.results?.extractedLoot)) return true;
            if (!OwnSaves.Active || __0 == null) return false;
            var own = GuestTube.Own(__0);
            if (own.Count > 0) Debug.Log($"[Tube] Sending {own.Count} guest items to the local inventory queue.");
            __0 = own;
            return own.Count != 0;
        }

        private sealed class Exit
        {
            public SosigGrinder Grinder;
            public Door Door;
            public FacilityRun.Level Level;
            public uint Id;
            public bool Available => Grinder && Grinder.isActiveAndEnabled && !Grinder.Locked &&
                (ReferenceEquals(Door, null) || (Door && !Door.IsLocked));
            public bool Near(PoseFrame pose) => Available &&
                Vector3.Distance(Grinder.GetPosition(), new Vector3(pose.Head.X, pose.Head.Y, pose.Head.Z)) <= 4f;
        }
        private readonly List<Exit> exits = new List<Exit>();
        internal string ExitState(SosigGrinder grinder, Vector3 head)
        {
            var e = exits.Find(x => x.Grinder == grinder);
            return e == null ? $"unknown among {exits.Count}" : $"{e.Id} available={e.Available} active={grinder.isActiveAndEnabled} grinderLocked={grinder.Locked} doorLocked={(e.Door ? e.Door.IsLocked : (bool?)null)} level={e.Level != null} away={Vector3.Distance(grinder.GetPosition(), head):F1}";
        }
        private Exit FindExit(uint id) => id > 0 && id <= exits.Count ? exits[(int)id-1] : null;
        internal static bool ChainTrial => HandoffTrial.TravelTrial &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_CHAIN") == "1";
        internal static bool FullTrial => ChainTrial &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_FULL") == "1";
        private bool LastTrialLevel => FullTrial ? Facility.Run.GetNextLevel() == null : currentStage == 2;
        private bool AlternateTrial => smoke && HandoffTrial.TravelTrial &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_ALTERNATE") == "1";
        private Exit TrialTarget(bool hub) => exits.FirstOrDefault(e => e.Available &&
            (hub ? e.Level == null : e.Level != null && (e.Level != Facility.Run.GetNextLevel()) == (AlternateTrial && currentStage == 0)));
        private FacilityRun.Level expectedLevel;
        private uint cardExitId;
        private int currentStage;
        internal CampaignTransit Transit;
        internal static bool RestartTrial => Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRANSIT") == "read";
        private bool continuing;
        private long scoreboardAt;
        private static bool AllowGrinder(SosigGrinder __instance)
        {
            var c = active;
            if (c == null) return true;
            if (c.Asks)
            {
                if (!__instance.sceneToLoad.IsEmpty) c.AskRange(__instance.sceneToLoad.GetAsset());
                return false;
            }
            if (!c.network.CampaignSeed.HasValue)
                return !c.client && !c.Held && !c.PanelGrinding && c.network.PartyReady && c.StartDestination(__instance);
            if (c.network.Sandbox)
            {
                if (c.network.Playing && !__instance.Locked && __instance.sceneToLoad.RefId == CommonSceneDefs.Hub.RefId.ToString())
                    c.network.PullExit(c.time, true);
                return false;
            }
            var exit = c.exits.Find(e => e.Grinder == __instance);
            if (c.network.Playing && exit != null && exit.Available && c.network.Raid && c.RaidLever != null && exit.Level == null && !c.smoke)
                c.RaidLever(__instance, exit.Id);
            else if (c.network.Playing && exit != null && exit.Available)
                c.network.PullExit(c.time, exit.Level == null, exit.Id);
            // Never let an unbound facility handle start a solo transition.
            return false;
        }

        private void BindExit()
        {
            exits.Clear();
            var type = typeof(FacilityLevelExit);
            var grinderField = AccessTools.Field(type, "grinder");
            var destination = AccessTools.Field(type, "destination");
            var otherLevel = AccessTools.Field(type, "otherLevel");
            var door = AccessTools.Field(type, "door");
            foreach (var exit in UnityEngine.Object.FindObjectsByType<FacilityLevelExit>(FindObjectsSortMode.None))
            {
                var grinder = (SosigGrinder)grinderField.GetValue(exit);
                if (!grinder) continue;
                bool hub = (FacilityLevelExit.Destination)destination.GetValue(exit) == FacilityLevelExit.Destination.Hub;
                var level = hub ? null : (FacilityRun.Level)otherLevel.GetValue(exit);
                if (!hub && level == null) continue;
                exits.Add(new Exit { Grinder = grinder, Door = (Door)door.GetValue(exit), Level = level });
            }
            // Unity discovery order differs between peers. Include the numbered table in layout agreement.
            Vector3Int Position(Exit e) => Vector3Int.RoundToInt(e.Grinder.GetPosition() * 100f);
            exits.Sort((a,b) => {
                var p = Position(a);
                var q = Position(b);
                int d = p.x.CompareTo(q.x);
                if (d == 0) d = p.y.CompareTo(q.y);
                if (d == 0) d = p.z.CompareTo(q.z);
                return d;
            });
            Add(exits.Count);
            for (int i = 0; i < exits.Count; i++)
            {
                var e = exits[i];
                var p = Position(e);
                if (i > 0 && Position(exits[i-1]) == p)
                    throw new InvalidOperationException("Ambiguous facility exit position " + p);
                e.Id = (uint)i+1;
                Add(p.x); Add(p.y); Add(p.z);
                Add(e.Level?.pointer.biome ?? -1);
                Add(e.Level?.pointer.stage ?? -1);
                Add(e.Door ? 1 : 0);
                if (AlternateTrial && currentStage == 0 && e.Level != null && e.Level != Facility.Run.GetNextLevel() &&
                    e.Door && e.Door.IsLocked && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_CARD") == "1")
                {
                    var group = (SecLockGroup)AccessTools.Field(typeof(Door), "secLocks").GetValue(e.Door);
                    if (group && group.locks.Any(r => r && r.isActiveAndEnabled))
                    {
                        Doors.TrialExitReaders = group;
                        cardExitId = e.Id;
                    }
                }
                if (smoke) Debug.Log($"[Campaign] Exit {e.Id} to {e.Level?.level.RefId ?? "Hub"} available={e.Available} default={e.Level == Facility.Run.GetNextLevel()}");
            }
            if (AlternateTrial && currentStage == 0 && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_CARD") == "1" && !Doors.TrialExitReaders)
                throw new InvalidOperationException("No security reader on an alternate exit.");
            network.ExitStillAvailable = (id,toHub) => FindExit(id) is Exit e && e.Available && (e.Level == null) == toHub;
            network.CanExtract = (player, pose, id) => FindExit(id) is Exit e && e.Level == null && e.Near(pose);
            network.CanAdvance = (player, pose, id) => FindExit(id) is Exit e && e.Level != null && e.Near(pose);
            Debug.Log($"[Campaign] Facility exits={exits.Count} available={exits.Count(e => e.Available)}");
        }

        internal ThirdTrial Third;
        public bool TrialStashDone, TrialExit, TrialHub;

        private float restartTravelAt;
        internal SosigGrinder TrialHome => TrialTarget(true)?.Grinder;
        internal SosigGrinder TrialNext => TrialTarget(false)?.Grinder;
        internal void AdvanceRestartTrial()
        {
            // The native starter kit waits in the spawn volume on the game clock.
            // Give both peers time to finish before unloading its scene.
            if (restartTravelAt == 0) restartTravelAt = Time.time + 12f;
            if (Time.time < restartTravelAt) return;
            var exit = TrialTarget(false) ?? throw new InvalidOperationException("No next-level handle.");
            exit.Grinder.GrindPlayer();
        }

        public void TestHub()
        {
            TrialHub = true;
            if (!client) return;
            var grinder = TrialTarget(true)?.Grinder;
            if (!grinder) throw new InvalidOperationException("No available Hub exit.");
            if (exitTrialAt == 0) exitTrialAt = time + 700;
            if (time < exitTrialAt) return;
            grinder.GrindPlayer();
            exitTrialAt = time + 1500;
            Debug.Log("[Campaign] Guest pulled Hub handle.");
        }
        public PoseFrame ExitPose(PoseFrame pose)
        {
            var target = TrialTarget(TrialHub)?.Grinder;
            if ((!TrialExit && !TrialHub) || !target) return pose;
            var p = target.GetPosition();
            var head = new TrackedPose(p.x, p.y + .7f, p.z, 0, 0, 0, 1);
            return new PoseFrame(pose.Sequence, pose.TimeMilliseconds, head, head, head);
        }

        internal const Side TrialChest = Side.FirstPocket + 8;
        private long exitTrialAt, arrivedAt;
        private bool supplied;
        public void TestNext(SharedItems shared)
        {
            TrialExit = true;
            var nextGrinder = TrialTarget(false)?.Grinder;
            if (!nextGrinder) throw new InvalidOperationException("No next-level handle.");
            if (!client)
            {
                if (supplied) return;
                foreach (var peer in network.Tracks)
                {
                    var pose = peer.Value.Latest;
                    if (ItemLease.DistanceSquared(pose.Head, ExitPose(pose).Head) > .01f) continue;
                    if (pose.Slot(TrialChest).Capacity == 0) continue;
                    var exit = TrialTarget(false);
                    if (!exit.Door || !network.CanAdvance(peer.Key, pose, exit.Id) ||
                        network.CanExtract(peer.Key, pose, exit.Id) || network.CanAdvance(peer.Key, pose, uint.MaxValue))
                        throw new InvalidOperationException("Invalid trial exit binding.");
                    try
                    {
                        exit.Door.Lock();
                        exit.Grinder.GrindPlayer();
                        if (!exit.Door.IsLocked || !network.Playing || network.CanAdvance(peer.Key, pose, exit.Id))
                            throw new InvalidOperationException("Locked exit accepted a pull.");
                    }
                    finally { exit.Door.Unlock(); }
                    if (!network.CanAdvance(peer.Key, pose, exit.Id))
                        throw new InvalidOperationException("Unlocked exit unavailable.");
                    Debug.Log("[Campaign] PASS locked exit rejected for host and guest.");
                    if (network.CanInteract(network.LocalId) || !network.CanInteract(peer.Key))
                        throw new InvalidOperationException("Wrong player eligible to operate exit.");
                    exit.Grinder.GrindPlayer();
                    if (!network.Playing) throw new InvalidOperationException("Downed host advanced the party.");
                    Debug.Log("[Campaign] PASS downed host cannot use unlocked exit.");
                    shared.TrialGear(peer.Key, pose, time);
                    supplied = true;
                    Debug.Log("[Carry] Trial exit gear assigned.");
                    break;
                }
                return;
            }
            if (!shared.States().Any(s => s.Owner == network.LocalId && s.Hand == TrialChest) ||
                !shared.States().Any(s => s.Owner == network.LocalId && s.Hand == Side.LeftHip) ||
                !shared.States().Any(s => s.Owner == network.LocalId && s.Hand == Side.Right)) return;
            if (!network.HealthStates.Any(p => p.Key != network.LocalId && p.Value.Phase == Life.Down)) return;
            if (exitTrialAt == 0) exitTrialAt = time + 600;
            if (time >= exitTrialAt)
            {
                nextGrinder.GrindPlayer();
                exitTrialAt = time + 1500;
                Debug.Log("[Campaign] Guest pulled next-level handle.");
            }
        }

        private TrackedPose standingHead;
        public PoseFrame CarryPose(SharedItems shared, PoseFrame pose)
        {
            var frame = TrialExit ? ExitPose(pose) : pose;
            if (currentStage > 0)
            {
                // The desktop headset settles into the platform during spawn.
                // Set a stable standing pose before any restored item enters the scene.
                if (standingHead.Empty)
                {
                    var point = new Vector3(pose.Head.X, pose.Head.Y, pose.Head.Z);
                    if (ChainTrial && LastTrialLevel)
                    {
                        var hub = TrialTarget(true) ?? throw new InvalidOperationException("Missing final Hub exit.");
                        point = hub.Grinder.GetPosition();
                    }
                    if (Physics.Raycast(point + Vector3.up, Vector3.down, out var floor, 5f,
                        Singleton<AIManager>.I.environmentLayerMask & ~(1 << 11), QueryTriggerInteraction.Ignore))
                        point.y = floor.point.y;
                    standingHead = new TrackedPose(point.x, point.y + 1.65f, point.z, 0, 0, 0, 1);
                }
                var h = standingHead;
                var right = new TrackedPose(h.X + .32f, h.Y - .4f, h.Z + .22f, 0, 0, 0, 1);
                frame = new PoseFrame(pose.Sequence, pose.TimeMilliseconds, h, ItemLease.Hip(h, Side.LeftHip), right);
            }
            var hip = ItemLease.Hip(frame.Head, Side.LeftHip);
            var sockets = new Holster[Holster.Count];
            var chest = pose.Slot(TrialChest);
            if (chest.Capacity != 0)
            {
                var p = chest.Anchor;
                sockets[8] = new Holster(chest.Capacity, new TrackedPose(
                    frame.Head.X + (p.X - pose.Head.X), frame.Head.Y + (p.Y - pose.Head.Y),
                    frame.Head.Z + (p.Z - pose.Head.Z), p.Qx,p.Qy,p.Qz,p.Qw));
            }
            return shared.Request(new PoseFrame(frame.Sequence, frame.TimeMilliseconds, frame.Head,
                TrialExit ? frame.LeftHand : hip, frame.RightHand, pockets: sockets),
                currentStage > 1 || (arrivedAt != 0 && time - arrivedAt >= 1200), true);
        }

        private bool checkedStage;
        private string lastHands;
        private void ReportHands(SharedItems shared)
        {
            var state = string.Join(",", shared.States().Where(s => s.Owner != 0).Select(s => $"{s.Id}/{s.Hand}/{s.Epoch}"));
            if (!client) foreach (var peer in network.Tracks)
            {
                var f = peer.Value.Latest;
                state += $" left={f.LeftGrip.Id}/{f.LeftGrip.Epoch} right={f.RightGrip.Id}/{f.RightGrip.Epoch}";
            }
            if (state == lastHands) return;
            lastHands = state;
            Debug.Log($"[Carry] Step {currentStage} held={state}");
        }
        internal void ContinueChain(Player player, Squad.Member local, SharedItems shared, EnemyReplication enemies)
        {
            ReportHands(shared);
            if (!checkedStage)
            {
                if (exitTrialAt == 0) exitTrialAt = time + 25000;
                if (time > exitTrialAt)
                    throw new TimeoutException($"Stage {currentStage} arrival failed health={respawnChecked} actors={enemies.Count} hip={arrivedAt} held=" +
                        string.Join(",", shared.States().Where(s => s.Owner != 0).Select(s => $"{s.Id}/{s.Hand}")));
                if (!CheckRespawn(player, local) || !CheckCarry(shared) || !VerifyActors(client, enemies)) return;
                checkedStage = true;
                Debug.Log($"[Campaign] PASS whole party reached next facility step={currentStage} level={Facility.Run.GetCurrentLevel().level.RefId}");
                exitTrialAt = time + 1500;
                // The stationary desktop players remain in the starter-kit volume.
                // Its native five-second wait uses scaled time, even on slow loads.
                restartTravelAt = Time.time + 7f;
            }
            if (Time.time < restartTravelAt) return;
            if (LastTrialLevel)
            {
                if (time >= exitTrialAt)
                {
                    if (!TrialHub) exitTrialAt = 0;
                    TestHub();
                }
                return;
            }
            // Only the host pulls here. Warping the guest to the handle would
            // move both gripped objects through walls, triggering a forced drop.
            if (client || time < exitTrialAt) return;
            if (time > exitTrialAt + 25000 || local.Phase != Life.Standing)
                throw new TimeoutException($"Stage {currentStage} host cannot pull exit phase={local.Phase}.");
            var exit = TrialTarget(false);
            if (exit == null) throw new InvalidOperationException($"No available default exit after step {currentStage}.");
            foreach (var peer in network.Tracks)
            {
                var frame = peer.Value.Latest;
                if (frame.LeftGrip.Id == 0 || frame.RightGrip.Id == 0)
                {
                    if (time > exitTrialAt + 5000) throw new TimeoutException("Lost guest grip before second departure " + lastHands);
                    continue;
                }
                exit.Grinder.GrindPlayer();
                if (network.Playing) break;
                Debug.Log(currentStage == 1 ? "[Campaign] Host pulled second next-level handle." :
                    $"[Campaign] Host pulled next-level handle after step {currentStage}.");
                break;
            }
        }

        private bool respawnChecked;
        public bool CheckRespawn(Player player, Squad.Member local)
        {
            if (respawnChecked) return true;
            float expected = player.MaxHealth * .3f;
            if (client)
            {
                if (!network.HealthStates.Any(p => p.Key != network.LocalId &&
                    p.Value.Phase == Life.Standing && Mathf.Approximately(p.Value.Health, expected))) return false;
            }
            else if (local.Phase != Life.Standing || !Mathf.Approximately(player.CurrentHealth, expected)) return false;
            Debug.Log("[Campaign] PASS host respawn at 30 percent");
            return respawnChecked = true;
        }

        public bool CheckCarry(SharedItems shared)
        {
            var held = shared.States().Where(s => s.Owner != 0 && (s.Owner == network.LocalId) == client).ToArray();
            if (held.Length != 3 || !held.Any(s => s.Hand == Side.Right)) return false;
            var chest = held.FirstOrDefault(s => s.Hand == TrialChest);
            if (!HandoffTrial.Equipped(chest) || (client &&
                (!shared.HasMagazineView(chest.Id) || !shared.HasAttachmentView(chest.Id)))) return false;
            if (currentStage == 1)
            {
                if (arrivedAt == 0 && held.Any(s => s.Hand == Side.LeftHip)) arrivedAt = time;
                if (arrivedAt == 0 || time - arrivedAt < 1200) return false;
            }
            if (!held.Any(s => s.Hand == Side.Left)) return false;
            var pistol = held.First(s => s.Hand == Side.Right);
            if (!HandoffTrial.Equipped(pistol) || (client && (!shared.HasMagazineView(pistol.Id) || !shared.HasAttachmentView(pistol.Id))))
                throw new InvalidOperationException($"Changed guest pistol mag={pistol.Magazine} rounds={pistol.Rounds} chamber={pistol.Chamber} parts={pistol.PartCount}");
            Debug.Log("[Carry] PASS equipped chest rig pistol");
            Debug.Log("[Carry] PASS loaded pistol with magazine and suppressor");
            Debug.Log(currentStage == 1 ? "[Carry] PASS right hand retained and left hip retrieved" :
                "[Carry] PASS both hands and chest rig retained");
            return true;
        }

        private static FacilityCampaign[] Campaigns() => ContentLoadManager.GetAssetsOfType<FacilityCampaign>()
            .OrderBy(c => c.RefId.ToString(), StringComparer.Ordinal).ToArray();

        private static void Started(FacilityRun.Config __0)
        {
            var c = active;
            if (c == null || !__0.isMultiLevelRun) return;
            if (c.routeStages != null && c.routeCursor != c.routeStages.Length)
                throw new InvalidOperationException("Native campaign skipped a host stage.");
            var order = NativeOrder(Facility.Run) ? null : ShuffleOrder(Facility.Run);
            if (order != null) Debug.Log("[Campaign] Facility Shuffle order=" + string.Join(",",order));
            if (c.client || c.network.CampaignSeed.HasValue) return;
            if (c.Transit.Requested) c.Transit.RestoreRun();
            else c.Transit.AbandonPrevious();
            c.Kept?.Restore(Facility.Run);
            uint options = RouteOptions(Facility.Run);
            c.network.StartCampaign(Facility.Run.seed, c.time, options,c.Transit.Recovery,c.Transit.ResumeStage);
            Debug.Log("[Campaign] Host started through native campaign menu.");
        }

        public void Dispose()
        {
            EndRecovery(true);
            guestKits?.Close();
            CloseOptions();
            Transit?.Detach();
            network.CancelGuestKits();
            network.GuestKitCommitted = null;
            if (reservedLoadout) wallets.Cancel(network.LocalId);
            if (!client) network.CaptureRoomEligibility = null;
            if (active == this) active = null;
            FacilityDrones.Uninstall(network);
            if (!transferRaid) Raid.Dispose();
            patch.UnpatchSelf();
        }
        private Facility generated;
        public FacilityLoot Loot { get; private set; }
        private FacilityLoot.Wait lootWait;
        public FacilityDoors Doors { get; private set; }
        public FacilityWorld World { get; private set; }
        private int removed;
        private bool clear;

        private void RemoveGuestEnemies()
        {
            // Native population builds patrols using the spawned actors. Let it finish
            // before removing the guest copies through the game's cleanup method.
            if (!generated || generated.State != Facility.GameState.Playing) return;
            clear = false;
            var manager = Singleton<AIManager>.I;
            if (!manager) return;
            clear = true;
            // Remove guest copies from target selection immediately. Unity defers
            // destruction and some actors only unregister when they have an AI entity.
            for (int i = manager.sosigs.Count - 1; i >= 0; --i)
            {
                var actor = manager.sosigs[i];
                if (!actor) { manager.sosigs.RemoveAt(i); continue; }
                if (actor.team == AIManager.Team.Friendly) continue;
                clear = false;
                if (!actor.body || !actor.hands) continue;
                RememberPopulation(actor);
                actor.DestroySosig();
                manager.sosigs.RemoveAt(i);
                removed++;
            }
        }

        private bool CrowdTrial => smoke && currentStage == 1 &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_CROWD") == "1";

        internal void SpawnTrialCrowd()
        {
            if (!CrowdTrial || client) return;
            var manager = Singleton<AIManager>.I;
            var actors = manager.sosigs.Where(a => a && a.isActiveAndEnabled && a.profile && a.body &&
                a.team != AIManager.Team.Friendly).ToArray();
            if (actors.Length == 0) throw new InvalidOperationException("Missing native patrols.");
            for (int i = actors.Length; i < 40; i++)
            {
                var source = actors[i % actors.Length];
                var point = source.body.HeadLink.transform.position + Vector3.right;
                if (!UnityEngine.AI.NavMesh.SamplePosition(point, out var hit, 5f, UnityEngine.AI.NavMesh.AllAreas))
                    throw new InvalidOperationException("No patrol floor for crowd trial.");
                if (!manager.SpawnSosig(source.profile, hit.position, Quaternion.identity, source.team, true, 1000+i))
                    throw new InvalidOperationException("Crowd trial failed to spawn an actor.");
            }
            Debug.Log($"[Campaign] Native crowd trial started with {actors.Length} map actors.");
        }

        private long actorStableAt;
        private int actorSample;
        public bool VerifyActors(bool guest, EnemyReplication enemies)
        {
            // An initial UDP batch can end halfway through the roster.
            // Observe the same nonzero total across several publication ticks.
            if (FullTrial && currentStage > 0)
            {
                if (actorSample != enemies.Count)
                {
                    actorSample = enemies.Count;
                    actorStableAt = time + 1000;
                    Debug.Log($"[Campaign] Sampling actors step={currentStage} count={actorSample}");
                }
                if (time < actorStableAt) return false;
            }
            if (CrowdTrial && enemies.Count < 40) return false;
            if (enemies.Count == 0 || (guest && (!clear || removed == 0))) return false;
            Debug.Log($"[Campaign] PASS facility actors replicated={enemies.Count} guestCopiesRemoved={removed}");
            return true;
        }
        private bool ending, exitedScore;
        public bool BackInHub { get; private set; }

        private void ReturnToHub(long now, Action leave)
        {
            if (!ending)
            {
                ending = true;
                network.NextRaid = PoseSession.RaidSquads.Off;
                CarriedLoot.Leave(network.Extracted && !network.Raid);
                scoreboardAt = 0;
                Ends?.Invoke();
                if (network.Extracted)
                {
                    Debug.Log("[Campaign] Party extracting to Hub.");
                    GuestTube.Exit(leave, () => generated.PlayerEnteredGrinderToHub());
                }
                else
                {
                    leave();
                    Debug.Log("[Campaign] Squad wiped. Ending run.");
                    Singleton<Player>.I.Kill(default);
                }
                return;
            }
            if (!exitedScore)
            {
                var score = UnityEngine.Object.FindFirstObjectByType<FacilityScoreboard>();
                if (!score) return;
                if (scoreboardAt == 0) scoreboardAt = now + 2000;
                if (now < (Rest != null ? scoreboardAt - 1000 : scoreboardAt)) return;
                if (Rest != null && !Rest(score, now)) return;
                exitedScore = true;
                if (network.Extracted)
                {
                    score.ButtonContinue();
                    Debug.Log("[Campaign] Leaving extraction scoreboard for Hub.");
                }
                else
                {
                    score.ButtonExitToHub();
                    Debug.Log("[Campaign] Leaving death scoreboard for Hub.");
                }
                return;
            }
            BackInHub = network.CanReopenHub(now) && Singleton<Player>.I &&
                UnityEngine.Object.FindFirstObjectByType<HubManager>();
        }

        private int droppedLoaders;
        private uint fingerprint = 2166136261;

        // A guest leaves once the host has answered for each item it lent.
        internal Func<long,bool> HoldTravel;
        // Keeps the party at the scoreboard until this returns true.
        internal Func<FacilityScoreboard,long,bool> Rest;
        // Right before the game adds up the score of the last level.
        internal Action Ends;

        public bool Wait(PoseSession session, bool guest, long now, Action leave)
        {
            time = now;
            if (PullInterrupted) { RecoverPull(); return false; }
            TickCount();
            if (session.Sandbox && !session.TravelFailed) return WaitSandbox(now, leave);
            if (session.Returning) { ReturnToHub(now, leave); return true; }
            if (session.TravelFailed)
                throw new InvalidOperationException("Campaign timed out or generated layouts differed.");
            if (Rejoining != null && !loading)
            {
                if (!session.RejoinConfirmed) return true;
                currentStage = session.StageNumber;
            }
            if (!loading && session.RecoveryStage > 0)
            {
                currentStage = session.RecoveryStage;
                if (guest)
                {
                    if (smoke && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRANSIT") == "read")
                        Transit.ProbeStagedGuest(session.RecoveryKey,currentStage,session.CampaignSeed.Value,session.RoomEligibility);
                    Transit.Prepare(session.RecoveryKey,currentStage,session.CampaignSeed.Value,session.RoomEligibility);
                }
            }
            if (session.StageNumber != currentStage)
            {
                currentStage = session.StageNumber;
                var next = FindExit(session.TravelExit)?.Level;
                if (!generated || next == null) throw new InvalidOperationException("Missing next stage.");
                if (cardExitId != 0 && session.TravelExit != cardExitId)
                    throw new InvalidOperationException("Guest took a different exit from the unlocked reader.");
                cardExitId = 0;
                if (AlternateTrial && currentStage == 1 && next == Facility.Run.GetNextLevel())
                    throw new InvalidOperationException("Alternate handle selected the default route.");
                // A guest can receive the next Load before it ever ticks Play
                // (lost Play, or both packets in one pump). The host already
                // accepted this layout. Retire its checkpoint before the next
                // scoreboard writes another, while the current scores still match.
                if (guest) Transit.Arrived(nextLoad:true);
                expectedLevel = next;
                TrialExit = checkedStage = respawnChecked = false;
                standingHead = default;
                arrivedAt = exitTrialAt = 0;
                continuing = true;
                scoreboardAt = 0;
                reported = clear = false;
                removed = actorSample = 0;
                actorStableAt = 0;
                fingerprint = 2166136261;
                Debug.Log("[Campaign] Whole party advancing to " + next.level.RefId);
                GuestTube.Exit(leave, () => generated.PlayerEnteredGrinderToLevel(next));
                return true;
            }
            if (continuing)
            {
                var score = UnityEngine.Object.FindFirstObjectByType<FacilityScoreboard>();
                if (!score) return true;
                if (scoreboardAt == 0) scoreboardAt = now + 1000;
                if (now < scoreboardAt) return true;
                if (Rest != null && !session.Raid && !Rest(score, now)) return true;
                Transit.Stage(expectedLevel,currentStage,session.RoomEligibility);
                Transit.DeferArrivalTrial = smoke && guest && ChainTrial && currentStage == 1 &&
                    Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRANSIT") == "write" &&
                    Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_DELAY_ARRIVAL") == "1";
                continuing = false;
                if (smoke && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRANSIT") == "write" &&
                    (!ChainTrial || currentStage == 2))
                {
                    Debug.Log("[Transit] PASS stopped at scoreboard before travel.");
                    Application.Quit(0);
                    return true;
                }
                score.ButtonContinue();
                return true;
            }
            if (session.DroppedLoaders != droppedLoaders)
            {
                droppedLoaders = session.DroppedLoaders;
                Debug.LogWarning("[Campaign] Continuing without a guest who stopped responding.");
            }
            if (guest && reported) RemoveGuestEnemies();
            if (session.Playing)
            {
                if (!session.Raid) SyncBlueprints(now);
                PublishSales(now);
                return false;
            }
            if (!session.CampaignSeed.HasValue)
            {
                SyncBlueprints(now);
                GuestKitPage();
                // Only the desktop fixture acts on the host's behalf.
                if (!smoke || guest || (!RestartTrial && !TrialStashDone) || launched || session.Tracks.Count == 0 || !session.ProfilesReady ||
                    (!RestartTrial && session.StashCount != CampaignStorage.PriorTrialItems) || !session.HasPage) return false;
                if (Third != null && !Third.ReadyToTravel(now)) { joined = 0; return false; }
                if (joined == 0)
                {
                    joined = now;
                    Debug.Log("[Campaign] Hub trial prerequisites met.");
                }
                if (now - joined < 3000 || WaitingForBlueprints || !Transit.PreparedPartyMatches()) return false;
                if (PaidTrial && !TrialPage()) return false;
                Third?.Depart();
                launched = true;
                if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SANDBOX") == "1")
                {
                    LaunchSandboxTrial();
                    return true;
                }
                int seed = BitConverter.ToInt32(Guid.NewGuid().ToByteArray(), 0);
                if (int.TryParse(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SEED"), out int fixedSeed))
                    seed = fixedSeed;
                Load(seed, false, 0);
                return false;
            }
            if (!loading)
            {
                if (HoldTravel?.Invoke(now) == true || ChoosingLoadout(now)) return true;
                loading = true;
                Loading.Start();
                leave();
                if (guest) Load(session.CampaignSeed.Value, true, session.CampaignOptions);
            }
            if (reported)
            {
                // The time until everybody is there is free.
                if (session.Raid) BotGear.Warm(guest);
                Doors?.Ready(guest);
                return true;
            }
            var facility = UnityEngine.Object.FindFirstObjectByType<Facility>();
            if (!facility || facility.State != Facility.GameState.Playing ||
                !facility.levelGen.DoneGenerating)
            {
                if (facility) Loading.Step("scene");
                return true;
            }
            Loading.Step("map");
            if (!(lootWait ??= new FacilityLoot.Wait()).Done(now)) return true;
            lootWait = null;
            Loading.Step("loot");
            var run = Facility.Run;
            if (run.seed != session.CampaignSeed.Value || !run.config.isMultiLevelRun)
                throw new InvalidOperationException("Wrong campaign loaded.");
            if (expectedLevel != null)
            {
                var actual = run.GetCurrentLevel();
                if (actual == null || run.currentStage.biome != expectedLevel.pointer.biome ||
                    run.currentStage.stage != expectedLevel.pointer.stage || actual.seed != expectedLevel.seed ||
                    actual.level.RefId != expectedLevel.level.RefId)
                    throw new InvalidOperationException("Facility loaded a different destination from the selected exit.");
                if (AlternateTrial && currentStage == 1) Debug.Log($"[Campaign] PASS alternate route {run.currentStage.biome}/{run.currentStage.stage} {actual.level.RefId}");
                expectedLevel = null;
            }
            var map = facility.levelGen.level.layout;
            if (map.rooms.Count == 0) throw new InvalidOperationException("Empty generated facility.");
            if (rescuedRole != null) CheckRescueLayout();
            CheckStarterLayout();
            CheckOfficeLayout();
            CheckHoardingLayout();
            if (smoke && FullTrial)
            {
                var point = run.currentStage;
                var total = run.bakedCampaign.Sum(b => b.levels.Length);
                Debug.Log($"[Route] step={currentStage} count={total} biome={point.biome} floor={point.stage} last={LastTrialLevel} level={run.GetCurrentLevel().level.RefId}");
            }
            Add(run.seed);
            foreach (var biome in run.bakedCampaign)
            {
                Add(biome.biome.RefId);
                foreach (var stage in biome.levels)
                {
                    Add(stage.level.RefId);
                    Add(stage.seed);
                    Add(stage.weather.RefId);
                }
            }
            foreach (var room in map.rooms)
            {
                Add(room.profile ? room.profile.RefId.ToString() : room.name);
                Add(room.position.x);
                Add(room.position.y);
                Add(room.verticalPosition);
                Add(room.rotation);
                if (room.entrancesOpen != null)
                    foreach (bool open in room.entrancesOpen) Add(open ? 1 : 0);
            }
            foreach (var layer in map.layers)
            {
                Add(layer.verticalPosition);
                foreach (var coord in layer.grid.AllCoords())
                {
                    var cell = layer.grid.ReadCell(coord);
                    Add(coord.x);
                    Add(coord.y);
                    Add((int)cell.value);
                    Add(cell.edges);
                }
            }
            RaidMode.Hurry(false);
            if (session.Raid && !originalLayout.HasValue) Raid.Prepare();
            Doors = new FacilityDoors(Add);
            Doors.RestorePieces(retainedPieces);
            retainedPieces = null;
            if (rescuedRole is "release" or "mixed") Doors.ArmRelease(trappedForRelease,releaseEntrances,RescueFlag());
            else if (starterTrialRole == "release") Doors.ArmRelease(trappedForRelease,releaseEntrances,TrialStarterFlag());
            else if (officeReleaseBit != 0) Doors.ArmRelease(trappedForRelease,releaseEntrances,officeReleaseFlag);
            else if (hoardingTrialRole == "release") Doors.ArmRelease(trappedForRelease,releaseEntrances,TrialHoardingFlag());
            FacilityWorld.AddTrialHardware();
            World = new FacilityWorld();
            if (!guest && FirstOfKept && Visited != null) FacilityLoot.Empty(Visited);
            Loot = new FacilityLoot(Add);
            BindExit();
            bool mismatch = smoke && guest && Rejoining != null && FieldVendos.TrialProfile("Guest") &&
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_LAYOUT_MISMATCH") == "1";
            if (mismatch)
            {
                if (fingerprint != Rejoining.Layout || session.StageNumber != 1 || originalLayout.HasValue)
                    throw new InvalidOperationException("Expected a matching second floor before injecting a layout difference.");
                // Simulate a different generated layout only in this reader's report.
                fingerprint ^= 1u;
            }
            Debug.Log($"[Campaign] Generated seed={run.seed} level={run.GetCurrentLevel().level.RefId} rooms={map.rooms.Count} layout={fingerprint:X8}");
            if (originalLayout.HasValue)
            {
                // The peers already agreed on this layout at its original launch.
                fingerprint = originalLayout.Value;
                originalLayout = null;
            }
            if (Rejoining != null) session.CheckLoadedFacility(fingerprint,now);
            else session.ConfirmLayout(fingerprint);
            if (mismatch)
            {
                if (!session.TravelFailed || session.Playing || session.RejoinLayoutVerified || session.LocalHealth.HasValue)
                    throw new InvalidOperationException("Mismatched reader activated.");
                RejectedTrialLayout = true;
                Debug.Log($"[Rejoin] PASS refused layout expected={Rejoining.Layout:X8} received={fingerprint:X8} stage={session.StageNumber} owner={session.LocalId}");
            }
            generated = facility;
            reported = true;
            Loading.Step("counting");
            if (guest) RemoveGuestEnemies();
            return true;
        }

        private void Add(int value) => fingerprint = unchecked((fingerprint ^ (uint)value) * 16777619);
        private void Add(string text)
        {
            Add(text?.Length ?? -1);
            if (text != null) foreach (char c in text) Add((int)c);
        }

        private void Load(int seed, bool guest, uint options, FacilityCampaign asked = null, bool? weather = null, FacilityLoadout kit = null)
        {
            const string prefix = "extref://footlong.base/";
            var mode = ContentLoadManager.GetAssetsOfType<FacilityGameMode>()
                .Single(x => x.RefId.ToString() == prefix + "FacilityGameMode/FGM_Campaign");
            var catalog = Campaigns();
            var campaign = guest ? catalog[CampaignRoute.Index(options,catalog.Length)] : asked ? asked : ContentLoadManager.GetAssetsOfType<FacilityCampaign>()
                .Single(x => x.RefId.ToString() == prefix + "FCampaign_Main");
            var scene = ContentLoadManager.GetAssetsOfType<SceneDef>()
                .Single(x => x.RefId.ToString() == prefix + "SceneDef_Facility");
            var config = new FacilityRun.Config
            {
                mode = mode.RefId, campaign = campaign.RefId, isMultiLevelRun = true,
                randomizeSeed = false, seed = seed, disableRepopulation = guest,
                randomizeWeather = guest ? (options & 1) != 0 : weather ?? network.NextRaid == PoseSession.RaidSquads.Off
            };
            foreach (var candidate in mode.GetLoadouts())
            {
                var asset = candidate.GetAsset();
                if (asset && !asset.paid && asset.IsUnlocked() && asset.source == FacilityLoadout.Source.Procedural)
                {
                    config.loadout = asset.RefId;
                    break;
                }
            }
            if (!guest && kit) config.loadout = kit.RefId;
            if (guest && ownLoadout) config.loadout = ownLoadout.RefId;
            if (!guest)
            {
                var panel = UnityEngine.Object.FindFirstObjectByType<FacilityPanel>(FindObjectsInactive.Include);
                if (!panel) throw new InvalidOperationException("No native facility panel.");
                if (!PaidTrial)
                {
                    CloseOptions();
                    scriptedOpen = true;
                    try { panel.GoToCampaignScreen(); }
                    finally { scriptedOpen = false; }
                }
                var screen = (FacilityCampaignScreen)AccessTools.Field(typeof(FacilityPanel), "_currentScreen").GetValue(panel);
                if (!config.GetLoadout())
                {
                    var free = ContentLoadManager.GetAssetsOfType<FacilityLoadout>().First(x => !x.paid);
                    config.loadout = free.RefId;
                }
                AccessTools.Field(typeof(FacilityCampaignScreen), "_loadout").SetValue(screen, config.GetLoadout());
                AccessTools.Field(typeof(FacilityCampaignScreen), "_campaign").SetValue(screen, campaign);
                if (PaidTrial) TrialLoadout(panel, screen, config, mode);
                else
                {
                    Debug.Log("[Campaign] Requesting native launch with " + config.GetLoadout());
                    panel.GoToFacility(config, mode);
                }
                return;
            }
            Debug.Log("[Campaign] Loading host campaign seed=" + seed);
            Facility.StartRun(Transit.ResumeStage > 0 ? Transit.Config : config);
            if (Rejoining != null)
            {
                var run = Facility.Run;
                run.currentStage = new FacilityRun.StagePointer(Rejoining.Biome,Rejoining.Floor);
                expectedLevel = run.GetCurrentLevel();
                if (expectedLevel == null || expectedLevel.seed != Rejoining.LevelSeed ||
                    expectedLevel.level.RefId.ToString() != Rejoining.Level)
                    throw new InvalidOperationException("Guest return destination changed.");
            }
            else if (Transit.ResumeStage > 0) Transit.RestoreRun();
            else if (Kept != null && Kept.Seed == seed) Kept.Restore(Facility.Run);
            // The host's machine keeps what that player holds, wears and carries.
            // A guest is loaded without it, so this has to say the same.
            bool gear = OwnSaves.Active && mode.canBringEquipment && (Rejoining == null || Newcomer) && Transit.ResumeStage == 0;
            FLSceneManager.SceneTransitionAsync(scene, gear, false);
        }
    }
}
