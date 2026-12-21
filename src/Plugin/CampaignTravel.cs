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
        private static CampaignTravel active;
        private readonly Harmony patch = new Harmony("org.retubed.coop.campaign");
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

        public CampaignTravel(PoseSession session, bool guest, bool trial, Wallets wallets,CampaignStock stock)
        {
            network = session;
            client = guest;
            smoke = trial;
            active = this;
            this.wallets = wallets;
            this.stock = stock;
            patch.Patch(AccessTools.Method(typeof(StoreManager),"CompletedFacilityLevel"),
                prefix:new HarmonyMethod(typeof(CampaignTravel),nameof(RestockAfterLevel)));
            PatchLoadout();
            PatchSandbox();
            patch.Patch(AccessTools.Method(typeof(FacilityPanel), "GoToFacility",
                new[] { typeof(FacilityRun.Config), typeof(FacilityGameMode) }),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(AllowPanel)));
            patch.Patch(AccessTools.Method(typeof(SosigGrinder), "GrindPlayer"),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(AllowGrinder)));
            patch.Patch(AccessTools.Method(typeof(InventoryManager), "DumpInInventory",
                new[] { typeof(IEnumerable<CompoundObjectState>) }),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(AllowInventory)));
            patch.Patch(AccessTools.Method(typeof(Facility), "StartRun"),
                postfix: new HarmonyMethod(typeof(CampaignTravel), nameof(Started)));
        }

        private static bool AllowPanel(FacilityRun.Config __0, FacilityGameMode __1, SosigGrinder ___Grinder, bool ___Grinding)
        {
            var c = active;
            if (c == null) return true;
            if (c.network.CampaignSeed.HasValue || ___Grinding || !___Grinder || ___Grinder.Grinding) return false;
            return !c.client && c.network.Tracks.Count > 0 && c.network.ProfilesReady &&
                __0 != null && __0.isMultiLevelRun &&
                __0.mode.ToString() == "extref://footlong.base/FacilityGameMode/FGM_Campaign" &&
                c.ReserveLoadout(__0, __1);
        }

        private static bool AllowInventory(IEnumerable<CompoundObjectState> __0)
        {
            // Completed extractions are already credited to each campaign account.
            return active == null || !active.network.CampaignSeed.HasValue ||
                !ReferenceEquals(__0, Facility.Run?.GetCurrentLevel()?.results?.extractedLoot);
        }

        private SosigGrinder nextGrinder;
        private readonly Dictionary<SosigGrinder, Door> hubExits = new Dictionary<SosigGrinder, Door>();
        private bool Available(SosigGrinder grinder) =>
            grinder && grinder.isActiveAndEnabled && !grinder.Locked &&
            hubExits.TryGetValue(grinder, out var door) && (!door || !door.IsLocked);
        private int currentStage;
        private bool continuing;
        private long scoreboardAt;
        private static bool AllowGrinder(SosigGrinder __instance)
        {
            var c = active;
            if (c == null) return true;
            if (!c.network.CampaignSeed.HasValue)
                return !c.client && c.network.ProfilesReady && c.network.Tracks.Count > 0 && c.StartDestination(__instance);
            if (c.network.Sandbox)
            {
                if (c.network.Playing && !__instance.Locked && __instance.sceneToLoad.RefId == CommonSceneDefs.Hub.RefId.ToString())
                    c.network.PullExit(c.time, true);
                return false;
            }
            if (c.hubExits.ContainsKey(__instance))
            {
                if (c.network.Playing && c.Available(__instance)) c.network.PullExit(c.time, true);
                return false;
            }
            if (!c.nextGrinder || __instance != c.nextGrinder) return true;
            if (c.network.Playing && !__instance.Locked) c.network.PullExit(c.time);
            return false;
        }

        private void BindExit()
        {
            var next = Facility.Run.GetNextLevel();
            nextGrinder = null;
            hubExits.Clear();
            foreach (var exit in UnityEngine.Object.FindObjectsByType<FacilityLevelExit>(FindObjectsSortMode.None))
            {
                var type = typeof(FacilityLevelExit);
                var grinder = (SosigGrinder)AccessTools.Field(type, "grinder").GetValue(exit);
                if (!grinder) continue;
                if ((FacilityLevelExit.Destination)AccessTools.Field(type, "destination").GetValue(exit) ==
                    FacilityLevelExit.Destination.Hub)
                    hubExits[grinder] = (Door)AccessTools.Field(type, "door").GetValue(exit);
                else if (next != null && AccessTools.Field(type, "otherLevel").GetValue(exit) == next)
                    nextGrinder = grinder;
            }
            network.CanExtract = (player, pose) => hubExits.Keys.Any(g => Available(g) &&
                Vector3.Distance(g.GetPosition(), new Vector3(pose.Head.X, pose.Head.Y, pose.Head.Z)) <= 4f);
            Debug.Log($"[Campaign] Hub exits={hubExits.Count} available={hubExits.Keys.Count(Available)}");
            network.CanAdvance = (player, pose) => nextGrinder && nextGrinder.isActiveAndEnabled &&
                !nextGrinder.Locked && Vector3.Distance(nextGrinder.GetPosition(),
                    new Vector3(pose.Head.X, pose.Head.Y, pose.Head.Z)) <= 4f;
            Debug.Log("[Campaign] Next-level handle=" + (bool)nextGrinder);
        }

        public bool TrialStashDone, TrialExit, TrialHub;

        public void TestHub()
        {
            TrialHub = true;
            if (!client) return;
            var grinder = hubExits.Keys.FirstOrDefault(Available);
            if (!grinder) throw new InvalidOperationException("No available Hub exit.");
            if (exitTrialAt == 0) exitTrialAt = time + 700;
            if (time < exitTrialAt) return;
            grinder.GrindPlayer();
            exitTrialAt = time + 1500;
            Debug.Log("[Campaign] Guest pulled Hub handle.");
        }
        public PoseFrame ExitPose(PoseFrame pose)
        {
            var target = TrialHub ? hubExits.Keys.FirstOrDefault(Available) : nextGrinder;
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
            if (!nextGrinder) throw new InvalidOperationException("No next-level handle.");
            if (!client)
            {
                if (supplied) return;
                foreach (var peer in network.Tracks)
                {
                    var pose = peer.Value.Latest;
                    if (ItemLease.DistanceSquared(pose.Head, ExitPose(pose).Head) > .01f) continue;
                    if (pose.Slot(TrialChest).Capacity == 0) continue;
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

        public PoseFrame CarryPose(SharedItems shared, PoseFrame pose)
        {
            var frame = TrialExit ? ExitPose(pose) : pose;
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
                arrivedAt != 0 && time - arrivedAt >= 1200, true);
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
            if (arrivedAt == 0 && held.Any(s => s.Hand == Side.LeftHip)) arrivedAt = time;
            if (arrivedAt == 0 || time - arrivedAt < 1200 || !held.Any(s => s.Hand == Side.Left)) return false;
            var pistol = held.First(s => s.Hand == Side.Right);
            if (!HandoffTrial.Equipped(pistol) || (client && (!shared.HasMagazineView(pistol.Id) || !shared.HasAttachmentView(pistol.Id))))
                throw new InvalidOperationException($"Changed guest pistol mag={pistol.Magazine} rounds={pistol.Rounds} chamber={pistol.Chamber} parts={pistol.PartCount}");
            Debug.Log("[Carry] PASS equipped chest rig pistol");
            Debug.Log("[Carry] PASS loaded pistol with magazine and suppressor");
            Debug.Log("[Carry] PASS right hand retained and left hip retrieved");
            return true;
        }

        private static FacilityCampaign[] Campaigns() => ContentLoadManager.GetAssetsOfType<FacilityCampaign>()
            .OrderBy(c => c.RefId.ToString(), StringComparer.Ordinal).ToArray();

        private static void Started(FacilityRun.Config __0)
        {
            var c = active;
            if (c == null || c.client || c.network.CampaignSeed.HasValue || !__0.isMultiLevelRun) return;
            int index = Array.IndexOf(Campaigns(), __0.GetCampaign());
            if (index < 0) throw new InvalidOperationException("Unknown campaign.");
            uint options = ((uint)index << 1) | (__0.randomizeWeather ? 1u : 0u);
            c.network.StartCampaign(Facility.Run.seed, c.time, options);
            Debug.Log("[Campaign] Host started through native campaign menu.");
        }

        public void Dispose()
        {
            if (reservedLoadout) wallets.Cancel(network.LocalId);
            if (active == this) active = null;
            patch.UnpatchSelf();
        }
        private Facility generated;
        public FacilityLoot Loot { get; private set; }
        public FacilityDoors Doors { get; private set; }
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
            foreach (var actor in manager.sosigs)
            {
                if (!actor || actor.team == AIManager.Team.Friendly) continue;
                clear = false;
                if (!actor.body || !actor.hands) continue;
                actor.DestroySosig();
                removed++;
            }
        }

        public bool VerifyActors(bool guest, EnemyReplication enemies)
        {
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
                scoreboardAt = 0;
                leave();
                if (network.Extracted)
                {
                    Debug.Log("[Campaign] Party extracting to Hub.");
                    generated.PlayerEnteredGrinderToHub();
                }
                else
                {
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
                if (now < scoreboardAt) return;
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

        private uint fingerprint = 2166136261;

        public bool Wait(PoseSession session, bool guest, long now, Action leave)
        {
            time = now;
            if (session.Sandbox && !session.TravelFailed) return WaitSandbox(now, leave);
            if (session.Returning) { ReturnToHub(now, leave); return true; }
            if (session.TravelFailed)
                throw new InvalidOperationException("Campaign timed out or generated layouts differed.");
            if (session.StageNumber != currentStage)
            {
                currentStage = session.StageNumber;
                var next = Facility.Run.GetNextLevel();
                if (!generated || next == null) throw new InvalidOperationException("Missing next stage.");
                TrialExit = false;
                continuing = true;
                scoreboardAt = 0;
                reported = clear = false;
                removed = 0;
                fingerprint = 2166136261;
                leave();
                Debug.Log("[Campaign] Whole party advancing to " + next.level.RefId);
                generated.PlayerEnteredGrinderToLevel(next);
                return true;
            }
            if (continuing)
            {
                var score = UnityEngine.Object.FindFirstObjectByType<FacilityScoreboard>();
                if (!score) return true;
                if (scoreboardAt == 0) scoreboardAt = now + 1000;
                if (now < scoreboardAt) return true;
                score.ButtonContinue();
                continuing = false;
                return true;
            }
            if (guest && reported) RemoveGuestEnemies();
            if (session.Playing) return false;
            if (!session.CampaignSeed.HasValue)
            {
                // Only the desktop fixture acts on the host's behalf.
                if (!smoke || guest || !TrialStashDone || launched || session.Tracks.Count == 0 || !session.ProfilesReady ||
                    session.StashCount != 0 || !session.HasPage) return false;
                if (joined == 0) joined = now;
                if (now - joined < 3000) return false;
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
                loading = true;
                leave();
                if (guest) Load(session.CampaignSeed.Value, true, session.CampaignOptions);
            }
            if (reported) return true;
            var facility = UnityEngine.Object.FindFirstObjectByType<Facility>();
            if (!facility || facility.State != Facility.GameState.Playing ||
                !facility.levelGen.DoneGenerating) return true;
            var run = Facility.Run;
            if (run.seed != session.CampaignSeed.Value || !run.config.isMultiLevelRun)
                throw new InvalidOperationException("Wrong campaign loaded.");
            var map = facility.levelGen.level.layout;
            if (map.rooms.Count == 0) throw new InvalidOperationException("Empty generated facility.");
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
            Doors = new FacilityDoors(Add);
            Loot = new FacilityLoot(Add);
            Debug.Log($"[Campaign] Generated seed={run.seed} level={run.GetCurrentLevel().level.RefId} rooms={map.rooms.Count} layout={fingerprint:X8}");
            session.ConfirmLayout(fingerprint);
            generated = facility;
            BindExit();
            reported = true;
            if (guest) RemoveGuestEnemies();
            return true;
        }

        private void Add(int value) => fingerprint = unchecked((fingerprint ^ (uint)value) * 16777619);
        private void Add(string text)
        {
            Add(text?.Length ?? -1);
            if (text != null) foreach (char c in text) Add((int)c);
        }

        private void Load(int seed, bool guest, uint options)
        {
            const string prefix = "extref://footlong.base/";
            var mode = ContentLoadManager.GetAssetsOfType<FacilityGameMode>()
                .Single(x => x.RefId.ToString() == prefix + "FacilityGameMode/FGM_Campaign");
            var campaign = guest ? Campaigns()[options >> 1] : ContentLoadManager.GetAssetsOfType<FacilityCampaign>()
                .Single(x => x.RefId.ToString() == prefix + "FCampaign_Main");
            var scene = ContentLoadManager.GetAssetsOfType<SceneDef>()
                .Single(x => x.RefId.ToString() == prefix + "SceneDef_Facility");
            var config = new FacilityRun.Config
            {
                mode = mode.RefId, campaign = campaign.RefId, isMultiLevelRun = true,
                randomizeSeed = false, seed = seed, disableRepopulation = guest,
                randomizeWeather = !guest || (options & 1) != 0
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
            if (!guest)
            {
                var panel = UnityEngine.Object.FindFirstObjectByType<FacilityPanel>(FindObjectsInactive.Include);
                if (!panel) throw new InvalidOperationException("No native facility panel.");
                panel.GoToCampaignScreen();
                var screen = (FacilityCampaignScreen)AccessTools.Field(typeof(FacilityPanel), "_currentScreen").GetValue(panel);
                if (!config.GetLoadout())
                {
                    var free = ContentLoadManager.GetAssetsOfType<FacilityLoadout>().First(x => !x.paid);
                    config.loadout = free.RefId;
                }
                AccessTools.Field(typeof(FacilityCampaignScreen), "_loadout").SetValue(screen, config.GetLoadout());
                AccessTools.Field(typeof(FacilityCampaignScreen), "_campaign").SetValue(screen, campaign);
                if (PaidTrial) TrialLoadout(panel, screen, config, mode);
                else panel.GoToFacility(config, mode);
                return;
            }
            Debug.Log("[Campaign] Loading host campaign seed=" + seed);
            Facility.StartRun(config);
            FLSceneManager.SceneTransitionAsync(scene, false, false);
        }
    }
}
