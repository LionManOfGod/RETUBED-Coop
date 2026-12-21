using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed class CampaignTravel
    {
        private bool loading, reported;
        private long joined;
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
        private uint fingerprint = 2166136261;

        public bool Wait(PoseSession session, bool guest, long now, Action leave)
        {
            if (session.TravelFailed)
                throw new InvalidOperationException("Campaign timed out or generated layouts differed.");
            if (guest && reported) RemoveGuestEnemies();
            if (session.Playing) return false;
            if (!session.CampaignSeed.HasValue)
            {
                if (guest || session.Tracks.Count == 0 || !session.ProfilesReady) { joined = 0; return false; }
                if (joined == 0) joined = now;
                if (now - joined < 3000) return false;
                int seed = BitConverter.ToInt32(Guid.NewGuid().ToByteArray(), 0);
                if (Environment.GetEnvironmentVariable("RETUBED_COOP_SMOKE") == "1" &&
                    int.TryParse(Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SEED"), out int fixedSeed))
                    seed = fixedSeed;
                session.StartCampaign(seed, now);
            }
            if (!loading)
            {
                loading = true;
                leave();
                Load(session.CampaignSeed.Value, guest);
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

        private static void Load(int seed, bool guest)
        {
            const string prefix = "extref://footlong.base/";
            var mode = ContentLoadManager.GetAssetsOfType<FacilityGameMode>()
                .Single(x => x.RefId.ToString() == prefix + "FacilityGameMode/FGM_Campaign");
            var campaign = ContentLoadManager.GetAssetsOfType<FacilityCampaign>()
                .Single(x => x.RefId.ToString() == prefix + "FCampaign_Main");
            var scene = ContentLoadManager.GetAssetsOfType<SceneDef>()
                .Single(x => x.RefId.ToString() == prefix + "SceneDef_Facility");
            var config = new FacilityRun.Config
            {
                mode = mode.RefId, campaign = campaign.RefId, isMultiLevelRun = true,
                randomizeSeed = false, seed = seed, disableRepopulation = guest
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
            Debug.Log("[Campaign] Loading main campaign seed=" + seed);
            Facility.StartRun(config);
            FLSceneManager.SceneTransitionAsync(scene, false, false);
        }
    }
}
