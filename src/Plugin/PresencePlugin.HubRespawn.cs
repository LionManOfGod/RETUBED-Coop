using System.Collections.Generic;
using System.Linq;
using Footlong;
using TMPro;
using UnityEngine;

namespace RetubedCoop
{
    // Down in the Hub: hold either trigger for three seconds and come out of a random spawner there. On a range the same
    // brings the player back to where they arrived, and in a match it goes by itself.
    public sealed partial class PresencePlugin
    {
        internal const int RespawnMs = 3000;
        private bool AtHome => session != null && !session.CampaignSeed.HasValue && !session.Playing && !session.Sandbox;
        private bool OnRange => session != null && session.Sandbox && session.Playing && !session.Returning;
        private bool MayRespawn => AtHome || OnRange;
        private long heldSince, matchBack;
        private bool matchDown;
        // Whoever was shooting when they fell still pulls a trigger. It has to be let go first.
        private bool triggerFree, respawning;
        private TextMeshProUGUI respawnNote;
        internal static bool TrialHold;
        internal static string LastSpawner;
        internal static int Respawns, SpawnersSeen;
        private readonly Dictionary<ulong, Life> phases = new Dictionary<ulong, Life>();

        private void TickRespawn(HealthSnapshot state, long now)
        {
            string text = "";
            if (OnRange) NoteDeath(state, now); else { matchDown = false; matchBack = 0; }
            if (respawning && state.Phase == Life.Standing)
            {
                respawning = false;
                if (OnRange) { player.ResetPlayer(true, true); Respawns++; } else ComeOut();
            }
            if (!MayRespawn || state.Phase != Life.Down || !player) { heldSince = 0; triggerFree = respawning = false; }
            else
            {
                bool Pulls(InteractionHand hand) => hand && Pressure(hand) > 150;
                bool match = SharedMatch.Running;
                triggerFree |= match;
                bool pulls = match || TrialHold || Pulls(player.LeftInteractionHand) || Pulls(player.RightInteractionHand);
                if (!pulls) { triggerFree = true; heldSince = 0; }
                else if (triggerFree && heldSince == 0) heldSince = now;
                long left = heldSince == 0 ? RespawnMs : RespawnMs - (now - heldSince);
                if (left <= 0) respawning = true;
                text = respawning ? "Respawning..." : heldSince == 0 ? "You are down.\nHold a trigger for 3 seconds to respawn." : $"Respawning in {(left + 999) / 1000}";
                if (respawning)
                {
                    if (guest) session.AskRespawn(now);
                    else squad.Respawn(session.LocalId);
                }
            }
            ShowNote(ref respawnNote, text, .1f, "Co-op respawn note");
        }

        // The match counts it, and hands out the gun once the player is back on their feet.
        private void NoteDeath(HealthSnapshot state, long now)
        {
            SharedMatch.LocalPhase = state.Phase;
            bool down = state.Phase == Life.Down;
            if (down && !matchDown) { matchBack = 0; SharedMatch.Died(); }
            else if (!down && matchDown) matchBack = now + 1500;
            matchDown = down;
            if (matchBack == 0 || now < matchBack) return;
            matchBack = 0;
            SharedMatch.CameBack();
        }

        private static List<SosigExtruder> Spawners() => SosigExtruder.All.Where(m => m && m.isActiveAndEnabled && !m.ExtrudingPlayer && !m.ExtrudingSosig && !Shut(m)).ToList();

        // The rooms of the tutorial stay shut until this save has finished it. The first one is never needed again.
        // Foremeat's stands in a cell behind solid lasers.
        private static bool Shut(SosigExtruder machine)
        {
            var hub = FindFirstObjectByType<HubManager>();
            if (FindObjectsByType<HitRippleQuad>(FindObjectsSortMode.None).Any(b => b.TryGetComponent<Collider>(out var wall) && wall.enabled &&
                (b.transform.position - machine.transform.position).sqrMagnitude < 64)) return true;
            if (!hub || machine == hub.onBoardingExtruder) return hub;
            if (machine != hub.onBoardingLargeRoomExtruder) return false;
            var door = WayOut(machine, hub);
            return !door || door.IsLocked || Singleton<WorkOrderManager>.I?.SaveData?.CompletedWorkOrdersRefs?.Contains(hub.workOrderIDForSecondDoorOpen.RefId) != true;
        }

        // Of the doors around a spawner the one that leads to the Hub's middle.
        private static Door WayOut(SosigExtruder machine, HubManager hub) => FindObjectsByType<Door>(FindObjectsSortMode.None)
            .Where(d => (d.transform.position - machine.transform.position).sqrMagnitude < 64)
            .OrderBy(d => (d.transform.position - hub.mainExtruder.transform.position).sqrMagnitude).FirstOrDefault();

        private void ComeOut()
        {
            var machines = Spawners();
            SpawnersSeen = machines.Count;
            if (machines.Count == 0) return;
            var machine = machines[Random.Range(0, machines.Count)];
            LastSpawner = machine.name;
            Respawns++;
            machine.ExtrudePlayer();
            Debug.Log($"[Hub] Respawned at {machine.name} {machine.transform.position:F0}, one of {machines.Count}: {string.Join(", ", machines.Select(m => $"{m.transform.position:F0}"))}");
        }

        // The others see them come out. Nobody else stands up with full health.
        private void NoteRespawn(ulong id, HealthSnapshot state, long now)
        {
            if (AtHome && state.Phase == Life.Standing && phases.TryGetValue(id, out var before) && before == Life.Down && state.Health > 1.5f) arriving[id] = now + 5000;
            phases[id] = state.Phase;
        }
    }
}
