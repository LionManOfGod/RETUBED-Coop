using System.Collections.Generic;
using System.Linq;
using FMODUnity;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private SoundRelay sounds;
        private HubActors hubActors;
        internal static int ArrivalsShown;
        private readonly Dictionary<ulong, List<(Vector3 At, float Amount)>> wounds = new Dictionary<ulong, List<(Vector3, float)>>();
        // Players whose arrival has not been shown yet, and until when it makes sense.
        private readonly Dictionary<ulong, long> arriving = new Dictionary<ulong, long>();

        private void OpenEvents()
        {
            session.Wounded += OnWound;
            session.Knocked += OnKnock;
            HostUpgrades.Open(session, guest);
            if (handovers != null)
            {
                handovers.Enemies = enemies;
                handovers.Views = viewsByPlayer;
                handovers.Down = id => BodyFor(id) != null;
                handovers.TakeOff = (index, content) => appearance?.TakeOff(index, content);
                handovers.TrialHurt = id => targets[id].RecordHit(targets[id].Id, .5f);
            }
            if (gunTrial != null) gunTrial.Enemies = enemies;
            if (UnityEngine.Object.FindFirstObjectByType<HubManager>()) hubActors = new HubActors(session, enemies, guest);
            sounds = new SoundRelay(session, player, shared, enemies, guest,
                (id, part) => avatars.TryGetValue(id, out var markers) && part <= markers.Length ? markers[part - 1] : null,
                (id, side) => guns.TryGetValue(id, out var pair) && session.Tracks.TryGetValue(id, out var track) &&
                    pair[side].Fire(),
                (id, side, cue) => { if (guns.TryGetValue(id, out var pair)) pair[side].Flash(cue); });
        }

        private void CloseEvents()
        {
            sounds?.Dispose();
            sounds = null;
            hubActors?.Dispose();
            hubActors = null;
            if (session != null) { session.Wounded -= OnWound; session.Knocked -= OnKnock; }
            wounds.Clear();
            arriving.Clear();
        }

        private void OnHurt(ulong id, Transform head, Vector3 at, float amount)
        {
            if (session == null || !head) return;
            var local = Vector3.ClampMagnitude(head.InverseTransformPoint(at), 3.5f);
            session.PublishWound(id, local.x, local.y, local.z, amount);
        }

        private void OnWound(ulong id, float x, float y, float z, float amount)
        {
            var at = new Vector3(x, y, z);
            if (!wounds.TryGetValue(id, out var list)) wounds.Add(id, list = new List<(Vector3, float)>());
            if (list.Count == 40) list.RemoveAt(0);
            list.Add((at, amount));
            // A mark on a body must never end a session.
            try { ShowWound(id, at, amount); }
            catch (System.Exception error) { Logger.LogWarning("Could not show a wound. " + error); }
        }

        private void ShowWound(ulong id, Vector3 at, float amount)
        {
            if (id != session.LocalId) { if (viewsByPlayer.TryGetValue(id, out var view)) view.Wound(at, amount); }
            else
            {
                ownBody?.Wound(at, amount);
                // The host's own game has painted its figure itself.
                if (guest && player && player.Head) PlayerView.WoundOwn(player.Head.TransformPoint(at), amount);
            }
        }

        private void Repaint(ulong id, PlayerView view)
        {
            if (wounds.TryGetValue(id, out var list)) foreach (var (at, amount) in list) view.Wound(at, amount, false);
        }

        // The respawner machine squeezes out a player who comes out of it in another game,
        // with its burst and sound. The machine here has only served this player.
        private void ShowArrivals(long now)
        {
            if (arriving.Count == 0) return;
            foreach (var id in arriving.Keys.ToArray())
            {
                if (now > arriving[id] || !avatars.TryGetValue(id, out var markers)) { arriving.Remove(id); continue; }
                if (!viewsByPlayer.TryGetValue(id, out var view) || !view.HasBody) continue;
                SosigExtruder machine = null;
                float best = 8 * 8;
                foreach (var candidate in SosigExtruder.All)
                {
                    if (!candidate) continue;
                    float away = (candidate.transform.position - markers[0].position).sqrMagnitude;
                    if (away >= best) continue;
                    best = away;
                    machine = candidate;
                }
                // Its burst for this player is still running, or it is not here yet.
                if (!machine || machine.ExtrudingPlayer || !Singleton<global::Audio>.I) continue;
                arriving.Remove(id);
                ArrivalsShown++;
                var burst = (ParticleSystem)AccessTools.Field(typeof(SosigExtruder), "playerExtrudeVFX").GetValue(machine);
                if (burst) burst.Play(true);
                var sound = (EventReference)AccessTools.Field(typeof(SosigExtruder), "playerExtrudeSound").GetValue(machine);
                var place = (Transform)AccessTools.Field(typeof(SosigExtruder), "extruderPosition").GetValue(machine);
                if (!sound.IsNull) Singleton<global::Audio>.I.PlaySound(sound, (place ? place : machine.transform).position);
                // As long as the game takes for its own characters.
                float seconds = Mathf.Clamp((float)AccessTools.Field(typeof(SosigExtruder), "sosigExtrudeDuration").GetValue(machine), 1.2f, 3);
                view.Emerge(place ? place : machine.transform, seconds);
                Logger.LogInfo($"Player arrived at {machine.name}. burst={(bool)burst} sound={!sound.IsNull} seconds={seconds}");
            }
        }
    }
}
