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
                prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(AllowPlace)));
            foreach (var method in new[] { AccessTools.Method(typeof(WristMenuScenePage), "Btn_ReturnToHub"),
                AccessTools.Method(typeof(PauseMenuSceneOptions), "LoadScene") })
                patch.Patch(method, prefix: new HarmonyMethod(typeof(CampaignTravel), nameof(SandboxExit)));
        }

        internal bool LaunchRaid(PoseSession.RaidSquads squads, int? seed = null, bool atOnce = false)
        {
            if (client || PanelGrinding || network.CampaignSeed.HasValue || !network.PartyReady) return false;
            if (!atOnce && !CountFirst(() => LaunchRaid(squads, seed), "The raid", seed == null && squads is PoseSession.RaidSquads.Together or PoseSession.RaidSquads.Pairs or PoseSession.RaidSquads.Alone
                ? new PoseSession.LeverPull(PoseSession.Lever.Raid, (uint)squads | (RaidMode.WithBots ? WithBots : 0)) : default)) return true;
            network.NextRaid = squads;
            goNow |= atOnce;
            try { Load(seed ?? BitConverter.ToInt32(Guid.NewGuid().ToByteArray(), 0), false, 0, kit: RaidScreen.Pick); }
            catch { network.NextRaid = PoseSession.RaidSquads.Off; throw; }
            finally { if (atOnce) goNow = false; }
            // The grinder takes over from here. Without it nothing was launched.
            if (!PanelGrinding) network.NextRaid = PoseSession.RaidSquads.Off;
            return PanelGrinding;
        }

        private static bool AllowPlace(SandboxPanel __instance, SceneDef ____currentSceneDef) => !Asked(____currentSceneDef) && AllowSandbox() && (active == null || !SandboxMaps().Contains(____currentSceneDef) ||
            active.CountFirst(() => { if (__instance) __instance.GoToDestination(); }, "The level", active.PullOf(____currentSceneDef)));

        private static bool Asked(SceneDef place)
        {
            if (active?.Asks != true) return false;
            active.AskRange(place);
            return true;
        }

        private static bool AllowSandbox() => active == null || (!active.client && !active.Held && !active.PanelGrinding &&
            !active.reservedLoadout && !active.network.CampaignSeed.HasValue &&
            active.network.PartyReady);

        private static bool SandboxExit()
        {
            var c = active;
            if (c == null || !c.network.Sandbox) return true;
            c.network.PullExit(c.time, true);
            return false;
        }

        // The Hub has one machine for sandboxes and one for challenges, and old ones that are switched off.
        private static SandboxPanel[] Panels() =>
            UnityEngine.Object.FindObjectsByType<SandboxPanel>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        private static GameModeDef Mode(SandboxPanel panel) => ((ExternalReference<GameModeDef>)AccessTools.Field(typeof(SandboxPanel),
            "_sandboxGameMode").GetValue(panel)).GetAsset();

        private static SosigGrinder Machine(SandboxPanel panel) =>
            (SosigGrinder)AccessTools.Field(typeof(SandboxPanel), "_grinder").GetValue(panel);

        // Why a lever did nothing. The multiplayer screen shows it.
        internal static string Notice;

        // DoomTubed: every game would have its own monsters and doors.
        private static bool OnlyAlone(string id) => id != null && id.IndexOf("doomtubed", StringComparison.OrdinalIgnoreCase) >= 0;

        private static SceneDef[] SandboxMaps()
        {
            var modes = Panels().Select(Mode).Where(m => m).Distinct().ToArray();
            return ContentLoadManager.GetAssetsOfType<SceneDef>().Where(s => modes.Contains(s.GameMode) && s.ShowInMainMenu && !OnlyAlone(s.RefId.ToString()))
                .OrderBy(s => s.RefId.ToString(), StringComparer.Ordinal).ToArray();
        }

        private static int MapKey(SceneDef scene)
        {
            uint hash = 2166136261;
            foreach (char ch in scene.RefId.ToString()) hash = unchecked((hash ^ ch) * 16777619);
            return unchecked((int)hash);
        }

        private const string OnePlayer = "That place is for one player. Disconnect to go there.";

        private bool StartDestination(SosigGrinder grinder)
        {
            if (grinder.sceneToLoad.IsEmpty || ReferenceEquals(grinder, panelGrinder) && pull != null) return true;
            var maps = SandboxMaps();
            var selected = maps.FirstOrDefault(s => s.RefId.ToString() == grinder.sceneToLoad.RefId);
            if (!selected)
            {
                // Nothing here brings the others along.
                if (network.Tracks.Count == 0) return true;
                Notice = OnePlayer;
                return false;
            }
            Notice = null;
            int key = MapKey(selected);
            if (maps.Count(s => MapKey(s) == key) != 1) return false;
            if (!CountFirst(() => { if (grinder) grinder.GrindPlayer(); }, "The level", PullOf(selected))) return false;
            // The party leaves when the machine is done with the host. Until then this is still the Hub.
            var next = CapturePull(grinder);
            if (next == null) return false;
            next.Map = selected;
            pull = next;
            panelGrinder = grinder;
            return true;
        }

        public bool LaunchRange(bool small)
        {
            if (!AllowSandbox()) return false;
            string id = small ? "extref://footlong.base/SceneDef_ChallengesRange" : "extref://footlong.base/Scene/ChallengesRangeLarge";
            var selected = SandboxMaps().FirstOrDefault(s => s.RefId.ToString() == id);
            if (!selected) return false;
            var panel = Panels().FirstOrDefault(p => Mode(p) == selected.GameMode && Machine(p) && Machine(p).isActiveAndEnabled);
            if (panel)
            {
                AccessTools.Field(typeof(SandboxPanel), "_currentSceneDef").SetValue(panel, selected);
                panel.GoToDestination();
            }
            else
            {
                // The desktop Hub can ship with the Challenges grinder inactive.
                sandboxMap = selected;
                network.StartSandbox(MapKey(selected), time);
            }
            return network.Sandbox || PanelGrinding || Counting;
        }

        // As a player does it: choose a place on the machine's screen, then its lever.
        internal string LeverTrial(string choice)
        {
            string machine = choice.Split('#')[0];
            int place0 = choice.Contains('#') ? int.Parse(choice.Split('#')[1]) : 0;
            foreach (var p in Panels().Where(p => Machine(p) && Machine(p).isActiveAndEnabled))
                Debug.Log($"[Sandbox] {p.transform.parent.name}: " + string.Join(", ", SandboxMaps().Where(s => s.GameMode == Mode(p)).Select(s => s.RefId.ToString())));
            var panel = Panels().Single(p => p.transform.parent.name == machine && Machine(p).isActiveAndEnabled);
            var place = SandboxMaps().Where(s => s.GameMode == Mode(panel)).ElementAt(place0);
            panel.LoadSceneDefPage(place);
            panel.GoToDestination();
            if (!PanelGrinding && !Counting) throw new InvalidOperationException("The lever did not take the party along.");
            return place.RefId.ToString();
        }

        private void LaunchSandboxTrial()
        {
            if (!LaunchRange(Environment.GetEnvironmentVariable("RETUBED_COOP_RANGE") == "small"))
                throw new InvalidOperationException("Sandbox start rejected.");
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
                if (client) sandboxMap = SandboxMaps().FirstOrDefault(s => MapKey(s) == network.CampaignSeed);
                if (!sandboxMap) throw new InvalidOperationException("The host went to a map that you do not have. Install the same mods.");
                MapMods.Arrive(network, client);
                Debug.Log("[Sandbox] Loading " + sandboxMap.RefId);
                leave();
                FLSceneManager.SceneTransitionAsync(sandboxMap, sandboxMap.GameMode.KeepPlayerStateFromHub, false);
            }
            if (reported || FLSceneManager.IsLoadingNewScene || !Singleton<Player>.I) return true;
            // Three sandboxes carry the name of another place in their settings, so ask the loader.
            if (!ReferenceEquals(AccessTools.Field(typeof(FLSceneManager), "_currentScene").GetValue(null), sandboxMap)) return true;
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
