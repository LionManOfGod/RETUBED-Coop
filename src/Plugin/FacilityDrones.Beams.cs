using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // A security drone holds doors shut with a beam, others help enemies with one. The host's game draws them while the
    // drone works. Guests only have the drone's body, so the host tells where each beam ends and it is drawn here.
    internal sealed partial class FacilityDrones
    {
        private const int BeamChannel = 9;
        private const byte ToDoor = 1, ToEnemy = 2;
        private static readonly AccessTools.FieldRef<WeenieModuleSec,List<Door>> heldDoors = AccessTools.FieldRefAccess<WeenieModuleSec,List<Door>>("_lockedDoors");
        private static readonly AccessTools.FieldRef<WeenieModuleSec,GameObject> doorBeam = AccessTools.FieldRefAccess<WeenieModuleSec,GameObject>("_doorBeamPrefab");
        private static readonly AccessTools.FieldRef<WeenieModuleBuffing,List<Sosig>> helped = AccessTools.FieldRefAccess<WeenieModuleBuffing,List<Sosig>>("buffedSosigs");
        internal Func<Sosig,ulong> IdOf;
        internal static int BeamsShown;
        private readonly List<byte> beamData = new();
        private bool toldBeams;

        private sealed class Beam
        {
            internal byte Kind;
            internal Vector3 From, To;    // From is in the drone's own space.
            internal ulong Enemy;
            internal float Thick;
            internal GameObject Root;
            internal LineRenderer Line;
            internal bool Named;
        }
        private readonly Dictionary<(uint Drone,int Slot),Beam> beams = new();
        private readonly List<(uint Drone,int Slot)> lostBeams = new();
        private byte[] beamWord;

        private void TellBeams()
        {
            beamData.Clear();
            foreach (var pair in sources)
            {
                var unit = pair.Key;
                if (!unit || unit.IsDestroyed || !unit.isActiveAndEnabled) continue;
                foreach (var module in unit.GetComponentsInChildren<WeenieModuleSec>())
                    foreach (var door in heldDoors(module))
                        if (door) Add(pair.Value.Id,ToDoor,door.transform.position,0);
                foreach (var module in unit.GetComponentsInChildren<WeenieModuleBuffing>())
                    foreach (var sosig in helped(module))
                        if (sosig && IdOf?.Invoke(sosig) is { } id && id != 0) Add(pair.Value.Id,ToEnemy,default,id);
            }
            if (beamData.Count != 0 || toldBeams) session.SetWord(BeamChannel,beamData.ToArray());
            toldBeams |= beamData.Count != 0;
        }

        private void Add(uint drone, byte kind, Vector3 to, ulong enemy)
        {
            if (beamData.Count + 17 > PoseSession.WordMost) return;
            beamData.AddRange(BitConverter.GetBytes(drone));
            beamData.Add(kind);
            if (kind == ToEnemy) { beamData.AddRange(BitConverter.GetBytes(enemy)); beamData.AddRange(new byte[4]); return; }
            for (int i = 0; i < 3; i++) beamData.AddRange(BitConverter.GetBytes(to[i]));
        }

        private void HearBeams()
        {
            var word = session.WordOf(session.HostId,BeamChannel);
            if (word == null || ReferenceEquals(word,beamWord)) return;
            beamWord = word;
            foreach (var beam in beams.Values) beam.Named = false;
            var slots = new Dictionary<uint,int>();
            for (int i = 0; i + 17 <= word.Length; i += 17)
            {
                uint drone = BitConverter.ToUInt32(word,i);
                slots.TryGetValue(drone,out int slot);
                slots[drone] = slot + 1;
                byte kind = word[i+4];
                var to = kind == ToDoor ? new Vector3(BitConverter.ToSingle(word,i+5),BitConverter.ToSingle(word,i+9),BitConverter.ToSingle(word,i+13)) : default;
                if (float.IsNaN(to.sqrMagnitude) || float.IsInfinity(to.sqrMagnitude)) continue;
                if (!beams.TryGetValue((drone,slot),out var beam) || beam.Kind != kind)
                {
                    if (beam != null && beam.Root) Object.Destroy(beam.Root);
                    beams[(drone,slot)] = beam = new Beam { Kind = kind };
                }
                beam.Named = true;
                beam.To = to;
                beam.Enemy = kind == ToEnemy ? BitConverter.ToUInt64(word,i+5) : 0;
            }
            lostBeams.Clear();
            foreach (var pair in beams) if (!pair.Value.Named) lostBeams.Add(pair.Key);
            foreach (var key in lostBeams) { if (beams[key].Root) Object.Destroy(beams[key].Root); beams.Remove(key); }
        }

        private void ShowBeams()
        {
            HearBeams();
            foreach (var pair in beams)
            {
                var beam = pair.Value;
                EnemyTrack enemy = null;
                bool there = views.TryGetValue(pair.Key.Drone,out var view) && view.Root && (beam.Kind != ToEnemy || session.Enemies.TryGetValue(beam.Enemy,out enemy));
                if (!there) { if (beam.Root) beam.Root.SetActive(false); continue; }
                if (!beam.Root && !Make(beam,view)) continue;
                if (!beam.Root.activeSelf) beam.Root.SetActive(true);
                var from = view.Root.transform.TransformPoint(beam.From);
                if (beam.Kind == ToEnemy)
                {
                    var chest = enemy.Latest.Links[1];
                    var at = new Vector3(chest.X,chest.Y,chest.Z);
                    beam.To = beam.To == default ? at : Vector3.Lerp(beam.To,at,1-Mathf.Exp(-Time.unscaledDeltaTime*25));
                    var way = beam.To - from;
                    if (way.sqrMagnitude < .0001f) continue;
                    beam.Root.transform.SetPositionAndRotation(from,Quaternion.LookRotation(way));
                    beam.Root.transform.localScale = new Vector3(beam.Thick,beam.Thick,way.magnitude);
                    continue;
                }
                // The same bow as the game's own beam.
                var end = beam.To + Vector3.up*1.2f;
                var middle = Vector3.Lerp(from,end,.25f);
                middle.y = Mathf.Max(from.y + .1f,middle.y + .5f);
                int count = beam.Line.positionCount;
                for (int i = 0; i < count; i++)
                {
                    float t = count < 2 ? 0 : i/(count-1f), u = 1-t;
                    beam.Line.SetPosition(i,from*(u*u) + middle*(2*t*u) + end*(t*t));
                }
            }
        }

        private static bool Make(Beam beam, View view)
        {
            var drone = view.Handle.Object;
            GameObject template;
            Component module;
            if (beam.Kind == ToDoor)
            {
                var sec = drone.GetComponentInChildren<WeenieModuleSec>(true);
                module = sec;
                template = sec ? doorBeam(sec) : null;
            }
            else
            {
                var buff = drone.GetComponentInChildren<WeenieModuleBuffing>(true);
                module = buff;
                template = buff ? buff.BeamPrefab : null;
                if (buff) beam.Thick = buff.BeamThickness;
            }
            if (!template) return false;
            beam.From = Quaternion.Inverse(drone.transform.rotation)*(module.transform.position - drone.transform.position);
            // Only what is seen. Nothing of it may act in a guest's game.
            var closed = new GameObject("Co-op drone beam");
            closed.SetActive(false);
            var made = Object.Instantiate(template,closed.transform);
            foreach (var part in made.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(part);
            foreach (var part in made.GetComponentsInChildren<MonoBehaviour>(true)) if (part) part.enabled = false;
            beam.Line = made.GetComponent<LineRenderer>();
            if (beam.Kind == ToDoor && !beam.Line) { Object.Destroy(closed); return false; }
            if (beam.Line) beam.Line.useWorldSpace = beam.Kind == ToDoor || beam.Line.useWorldSpace;
            made.transform.SetParent(null,false);
            made.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
            Object.Destroy(closed);
            beam.Root = made;
            BeamsShown++;
            return true;
        }

        private void StopBeams()
        {
            foreach (var beam in beams.Values) if (beam.Root) Object.Destroy(beam.Root);
            beams.Clear();
        }

        // Host: a security drone that holds a door of this player's surroundings shut.
        internal Weenie TrialBeam(Vector3 near)
        {
            var def = Footlong.Content.ContentLoadManager.GetAssetsOfType<Footlong.Content.ItemDef>()
                .Where(d => d && d.HasProperty<Footlong.Content.ItemWeenieDef>()).OrderBy(d => d.RefId.ToString(),StringComparer.Ordinal)
                .FirstOrDefault(d => { var h = d.Prefab.GetHandle(); try { return h.Object && h.Object.GetComponentInChildren<WeenieModuleSec>(true); } finally { h.Release(); } });
            if (!def) return null;
            var door = Object.FindObjectsByType<Door>(FindObjectsSortMode.None).Where(d => d.CanLock && !d.IsLocked)
                .OrderBy(d => (d.transform.position-near).sqrMagnitude).FirstOrDefault();
            if (!door) return null;
            var unit = Items.SpawnItem(def,near + Vector3.up*2,Quaternion.identity).GetComponent<Weenie>();
            unit.team = AIManager.Team.Hostile;
            trialDoor = door;
            return unit;
        }
        private Door trialDoor;
        internal void TrialHold(Weenie unit)
        {
            var module = unit.GetComponentInChildren<WeenieModuleSec>();
            module.enabled = false;    // Else it lets go at once, since it sees nobody.
            heldDoors(module).Add(trialDoor);
        }
        internal bool TrialBeamSeen => beams.Values.Any(b => b.Root && b.Root.activeInHierarchy && b.Root.GetComponentsInChildren<Renderer>().Any(r => r.enabled));
    }
}
