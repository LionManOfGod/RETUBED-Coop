using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Folds real guns and sights, sends their shape through the same bytes as in play and compares the copies.
        internal static readonly bool FoldTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RETICLES") == "fold";

        private static MonoBehaviour[] Folding(GameObject thing) => thing.GetComponentsInChildren<MonoBehaviour>(true).Where(m => m is FoldingStock || m is AdjustableStock || m is FoldingSight).ToArray();

        private static void SetFold(MonoBehaviour part)
        {
            // The game's own way back from a save.
            var type = ((Footlong.Serialization.ISavableState)part).SavableStateType;
            var state = ((Footlong.Serialization.ISavableState)part).SaveState(default);
            var field = AccessTools.Field(type, part is FoldingStock ? "PosNrm" : part is AdjustableStock ? "collapsingPosition" : "FoldedPos");
            field.SetValue(state, (float)field.GetValue(state) > .5f ? 0f : 1f);
            ((Footlong.Serialization.ISavableState)part).RestoreState(default, state);
        }

        private readonly HashSet<MonoBehaviour> foldedHere = new HashSet<MonoBehaviour>();
        private float foldAt, pocketAt;
        // With two players: everything that folds is folded on both sides.
        private void FoldAll()
        {
            if (!FoldTrial || ownTrial == "solo" || Time.time < foldAt) return;
            foldAt = Time.time + 3;
            if (pocketAt == 0) pocketAt = Time.time + 9;
            if (pocketAt > 0 && Time.time > pocketAt)
            {
                pocketAt = -1;
                foreach (string name in new[] { "Vz61Skorpion", "Magazine_USGI_30rd", "IronSight_KFrontSight" })
                {
                    var def = ContentLoadManager.GetAssetsOfType<ItemDef>().FirstOrDefault(d => d && d.name.Contains(name));
                    if (!def) { Debug.Log("[Fold] no " + name); continue; }
                    var stored = Items.SpawnItem(def, player.Head.position + Vector3.up, Quaternion.identity).GetComponent<Storable>();
                    if (stored.TryGetComponent<Magazine>(out var magazine)) magazine.RoundHolder.SetRounds(Enumerable.Range(0, 20).Select(i => new RoundData(items.TrialItem("extref://footlong.base/Round_556x45mm_FMJ_M193"))).ToArray());
                    var pocket = player.pockets.AllPockets().FirstOrDefault(p => p && p.isActiveAndEnabled && !p.Occupied && p.CanStore(stored, true));
                    Debug.Log($"[Fold] {def.name} goes into {(pocket ? pocket.name : "NO POCKET")}, rounds={(magazine ? magazine.RoundCount() : 0)}");
                    if (pocket) pocket.Store(stored, false, true);
                }
            }
            int before = foldedHere.Count;
            foreach (var gun in FindObjectsByType<Interactable>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                foreach (var part in Folding(gun.gameObject)) if (foldedHere.Add(part)) SetFold(part);
            if (foldedHere.Count > before) Debug.Log($"[Fold] Folded {foldedHere.Count - before} more.");
        }

        private static float Astray(GameObject real, Transform copy, Pose frame, out int count)
        {
            float worst = 0;
            count = 0;
            var originals = real.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.TryGetComponent<MeshFilter>(out _)).ToArray();
            for (int i = 0; i < copy.childCount; i++)
            {
                var piece = copy.GetChild(i);
                if (!piece.TryGetComponent<MeshFilter>(out var mesh) || !mesh.sharedMesh || mesh.sharedMesh.bounds.size.magnitude < GunShape.Small) continue;
                float best = 9;
                foreach (var r in originals)
                {
                    if (r.GetComponent<MeshFilter>().sharedMesh != mesh.sharedMesh) continue;
                    var at = Quaternion.Inverse(frame.rotation) * (r.transform.position - frame.position);
                    best = Mathf.Min(best, (at - piece.localPosition).magnitude + Quaternion.Angle(Quaternion.Inverse(frame.rotation) * r.transform.rotation, piece.localRotation) / 1000);
                }
                if (best < 9) { count++; worst = Mathf.Max(worst, best); }
            }
            return worst;
        }

        private IEnumerator FoldGuns()
        {
            var found = new List<ItemDef>();
            int guns = 0, sights = 0;
            foreach (var def in ContentLoadManager.GetAssetsOfType<ItemDef>().Where(d => d).OrderBy(d => d.name))
            {
                bool gun = def.HasProperty<ItemFirearmDef>();
                if (gun ? guns >= 14 : sights >= 6 || !def.name.Contains("Sight") && !def.name.StartsWith("Iron", StringComparison.Ordinal)) continue;
                var handle = def.Prefab.GetHandle();
                bool folds = handle.Object && (gun || handle.Object.GetComponent<Attachment>()) && Folding(handle.Object).Length > 0;
                handle.Release();
                if (!folds) continue;
                if (gun) guns++; else sights++;
                found.Add(def);
            }
            Debug.Log($"[Fold] {guns} guns, {sights} sights: " + string.Join(", ", found.Select(d => d.name)));
            int good = 0, bad = 0, still = 0;
            foreach (var def in found)
            {
                Interactable thing = null;
                try { thing = Items.SpawnItem(def, player.Head.position + player.Head.forward + Vector3.up, Quaternion.Euler(20, 40, 10)).GetComponent<Interactable>(); }
                catch (Exception error) { Debug.Log($"[Fold] {def.name}: {error.Message}"); }
                if (!thing) continue;
                foreach (var body in thing.GetComponentsInChildren<Rigidbody>()) body.isKinematic = true;
                yield return new WaitForSeconds(.3f);
                foreach (var part in Folding(thing.gameObject)) SetFold(part);
                yield return new WaitForSeconds(.5f);
                for (int turn = 0; turn < 2 && thing; turn++)
                {
                    items.TryGetId(def, out uint id);
                    var entry = Stowed.TrialEntry(thing, id, items);
                    var asset = def.Prefab.GetHandle();
                    var made = asset.Object;
                    var origin = thing.GetComponent<Storable>().PocketOrigin;
                    var pocket = new Pose(origin.WorldPosition(thing.transform), origin.WorldRotation(thing.transform));
                    var holster = ProxyRendererCreator.Create(made, null, false, true);
                    var ground = new GameObject("Ground").transform;
                    EnemyView.AddRigidMeshes(made.transform, ground, shownOnly: true);
                    var place = made.transform;
                    new Stowed.View().Show(entry, items, holster.transform, made, new Pose(Quaternion.Inverse(place.rotation) * (origin.WorldPosition(place) - place.position), Quaternion.Inverse(place.rotation) * origin.WorldRotation(place)));
                    new Stowed.View().Show(entry, items, ground, made, Pose.identity);
                    float a = Astray(thing.gameObject, holster.transform, pocket, out int n), b = Astray(thing.gameObject, ground, new Pose(thing.transform.position, thing.transform.rotation), out int m);
                    int moved = entry?.Moved.Count ?? 0;
                    bool ok = a < .02f && b < .02f;
                    if (moved == 0) still++; else if (ok) good++; else bad++;
                    Debug.Log($"[Fold] {def.name} {(turn == 0 ? "folded" : "handed over")}: moved {moved}, holster off {a:F3} of {n}, ground off {b:F3} of {m} {(moved == 0 ? "NOTHING MOVED" : ok ? "ok" : "WRONG")}");
                    Destroy(holster);
                    Destroy(ground.gameObject);
                    asset.Release();
                    if (turn == 1) break;
                    var data = Handovers.TrialWrite(thing);
                    foreach (var part in Handovers.TrialParts(thing)) Destroy(part);
                    yield return null;
                    thing = data == null ? null : Handovers.TrialRead(data);
                    if (thing) foreach (var body in thing.GetComponentsInChildren<Rigidbody>()) body.isKinematic = true;
                    yield return new WaitForSeconds(.4f);
                }
                if (thing) foreach (var part in Handovers.TrialParts(thing)) Destroy(part);
                yield return null;
            }
            Debug.Log($"[Fold] good {good}, wrong {bad}, nothing moved {still}");
            if (bad > 0 || good == 0) throw new InvalidOperationException("A folded gun looks wrong to the others.");
            Debug.Log("[OwnTrial] PASS folded guns look the same to the others.");
            reticlesDone = true;
        }
    }
}
