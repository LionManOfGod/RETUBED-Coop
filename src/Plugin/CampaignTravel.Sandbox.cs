using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignTravel
    {
        private SceneDef sandboxMap;

        private void PatchSandbox()
        {
            patch.Patch(AccessTools.Method(typeof(SandboxPanel), "GoToDestination"),
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(AllowSandbox)));
            foreach (var method in new[] { AccessTools.Method(typeof(WristMenuScenePage), "Btn_ReturnToHub"),
                AccessTools.Method(typeof(PauseMenuSceneOptions), "LoadScene") })
                patch.Patch(method, prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(SandboxExit)));
        }

        internal bool LaunchRaid(PoseSession.RaidSquads squads, int? seed = null)
        {
            if (client || PanelGrinding || network.CampaignSeed.HasValue || !network.PartyReady) return false;
            network.NextRaid = squads;
            try { Load(seed ?? BitConverter.ToInt32(Guid.NewGuid().ToByteArray(), 0), false, 0); }
            catch { network.NextRaid = PoseSession.RaidSquads.Off; throw; }
            // The grinder takes over from here. Without it nothing was launched.
            if (!PanelGrinding) network.NextRaid = PoseSession.RaidSquads.Off;
            return PanelGrinding;
        }

        private static bool AllowSandbox() => active == null || (!active.client && !active.PanelGrinding &&
            !active.reservedLoadout && !active.network.CampaignSeed.HasValue &&
            active.network.PartyReady);

        private static bool SandboxExit()
        {
            var c = active;
            if (c == null || !c.network.Sandbox) return true;
            c.network.PullExit(c.time, true);
            return false;
        }

        private static SandboxPanel Panel() =>
            UnityEngine.Object.FindFirstObjectByType<SandboxPanel>(FindObjectsInactive.Include);

        private static SceneDef[] SandboxMaps()
        {
            var panel = Panel();
            if (!panel) return Array.Empty<SceneDef>();
            var mode = ((ExternalReference<GameModeDef>)AccessTools.Field(typeof(SandboxPanel),
                "_sandboxGameMode").GetValue(panel)).GetAsset();
            if (!mode) return Array.Empty<SceneDef>();
            return ContentLoadManager.GetAssetsOfType<SceneDef>().Where(s => s.GameMode == mode && s.ShowInMainMenu)
                .OrderBy(s => s.RefId.ToString(), StringComparer.Ordinal).ToArray();
        }

        private static int MapKey(SceneDef scene)
        {
            uint hash = 2166136261;
            foreach (char ch in scene.RefId.ToString()) hash = unchecked((hash ^ ch) * 16777619);
            return unchecked((int)hash);
        }

        private bool StartDestination(SosigGrinder grinder)
        {
            if (grinder.sceneToLoad.IsEmpty) return true;
            var maps = SandboxMaps();
            var selected = maps.FirstOrDefault(s => s.RefId.ToString() == grinder.sceneToLoad.RefId);
            if (!selected) return true;
            int key = MapKey(selected);
            if (maps.Count(s => MapKey(s) == key) != 1) return false;
            sandboxMap = selected;
            network.StartSandbox(key, time);
            return true;
        }

        public bool LaunchRange(bool small)
        {
            if (!AllowSandbox()) return false;
            string id = small ? "extref://footlong.base/SceneDef_ChallengesRange" : "extref://footlong.base/Scene/ChallengesRangeLarge";
            var selected = SandboxMaps().FirstOrDefault(s => s.RefId.ToString() == id);
            if (!selected) return false;
            var panel = Panel();
            var grinder = (SosigGrinder)AccessTools.Field(typeof(SandboxPanel), "_grinder").GetValue(panel);
            if (grinder && grinder.isActiveAndEnabled)
            {
                AccessTools.Field(typeof(SandboxPanel), "_currentSceneDef").SetValue(panel, selected);
                panel.GoToDestination();
            }
            else
            {
                // The desktop Hub can ship with the Challenges grinder inactive.
                sandboxMap = selected;
                network.StartSandbox(MapKey(selected), time);
                FLSceneManager.SceneTransitionAsync(selected, selected.GameMode.KeepPlayerStateFromHub, false);
            }
            return network.Sandbox;
        }

        private void LaunchSandboxTrial()
        {
            var hub = UnityEngine.Object.FindFirstObjectByType<HubManager>();
            var player = Singleton<Player>.I;
            using (var station = new HubStation(hub.mainExtruder, player, false))
            {
                bool small = Environment.GetEnvironmentVariable("RETUBED_COOP_RANGE") == "small";
                int button = small ? HubStation.Range : HubStation.LargeRange;
                int result = station.Input(player, true, "Room 123456     /     2 of 4 players", button, true);
                var panel = station.Panel;
                StashPanel.Capture(panel.position - panel.forward * 1.15f, panel, "ranges.png");
                if (result != button || !LaunchRange(result == HubStation.Range))
                    throw new InvalidOperationException("Sandbox start rejected.");
                Debug.Log("[Sandbox] PASS host station button " + result);
            }
        }

        private bool WaitSandbox(long now, Action leave)
        {
            if (network.Returning)
            {
                if (!ending)
                {
                    ending = true;
                    leave();
                    FLSceneManager.SceneTransitionAsync(CommonSceneDefs.Hub, false, false);
                }
                BackInHub = !FLSceneManager.IsLoadingNewScene && network.CanReopenHub(now) &&
                    Singleton<Player>.I && UnityEngine.Object.FindFirstObjectByType<HubManager>();
                return true;
            }
            if (network.Playing) return false;
            if (!loading)
            {
                if (HoldTravel?.Invoke(now) == true) return true;
                loading = true;
                if (client) sandboxMap = SandboxMaps().Single(s => MapKey(s) == network.CampaignSeed);
                Debug.Log("[Sandbox] Loading " + sandboxMap.RefId);
                leave();
                if (client) FLSceneManager.SceneTransitionAsync(sandboxMap, sandboxMap.GameMode.KeepPlayerStateFromHub, false);
            }
            if (reported || FLSceneManager.IsLoadingNewScene || !Singleton<Player>.I) return true;
            var settings = UnityEngine.Object.FindFirstObjectByType<SceneSettings>();
            if (!settings || settings.SceneDef != sandboxMap) return true;
            Add(sandboxMap.RefId.ToString());
            Add(sandboxMap.Guid.ToString());
            foreach (var id in ContentLoadManager.GetAssetsOfType<ItemDef>().Select(i => i.RefId.ToString())
                .OrderBy(id => id, StringComparer.Ordinal)) Add(id);
            network.CanExtract = (id, pose, handle) => handle == 0;
            network.ConfirmLayout(fingerprint);
            reported = true;
            Debug.Log("[Sandbox] Loaded " + sandboxMap.RefId + " catalog=" + fingerprint);
            return true;
        }
    }
}
