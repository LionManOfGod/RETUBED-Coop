using System;
using System.Collections;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Every reflex sight of the game, through the glass: the real one, and the copy that other players see.
        private static readonly bool ReticleTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RETICLES") == "1";
        private bool reticlesBegun, reticlesDone;

        private IEnumerator LookThroughSights()
        {
            var defs = ContentLoadManager.GetAssetsOfType<ItemDef>().Where(d => d && d.name.StartsWith("Reflex", StringComparison.Ordinal)).OrderBy(d => d.name).ToArray();
            Debug.Log($"[Reticle] {defs.Length}: " + string.Join(", ", defs.Select(d => d.name)));
            var at = player.Head.position + player.Head.forward * .8f;
            foreach (var def in defs.Take(2))
            {
                GameObject made = null;
                try { made = Items.SpawnItem(def, at, Quaternion.LookRotation(player.Head.forward)).gameObject; } catch (Exception error) { Debug.Log($"[Reticle] {def.name}: {error.Message}"); }
                if (!made) continue;
                foreach (var body in made.GetComponentsInChildren<Rigidbody>()) body.isKinematic = true;
                yield return new WaitForSeconds(.4f);
                var sight = made.GetComponentInChildren<ReflexSight>();
                if (!sight) { Destroy(made); continue; }
                var lens = (MeshRenderer)AccessTools.Field(typeof(ReflexSight), "_lensRenderer").GetValue(sight);
                Describe(def.name, lens, sight);
                LookThrough(lens, made.transform, def.name + "-real");
                var copy = new GameObject("Copy").transform;
                copy.SetPositionAndRotation(made.transform.position, made.transform.rotation);
                var copies = new System.Collections.Generic.Dictionary<Renderer, Renderer>();
                EnemyView.AddRigidMeshes(def.Prefab.GetHandle().Object.transform, copy, copies: copies);
                made.SetActive(false);
                var copied = copy.GetComponentsInChildren<MeshRenderer>().First(r => r.sharedMaterial && r.sharedMaterial.shader == lens.sharedMaterial.shader);
                Describe(def.name + " copy", copied, null);
                LookThrough(copied, copy, def.name + "-copy");
                Destroy(copy.gameObject);
                Destroy(made);
                yield return null;
            }
            foreach (string name in new[] { "SCARL_CQC" })
            {
                var gunDef = ContentLoadManager.GetAssetsOfType<ItemDef>().FirstOrDefault(d => d && d.name == name);
                var sightDef = defs.First(d => d.name == "Reflex_EXP3");
                if (!gunDef) { Debug.Log("[Reticle] no " + name); continue; }
                var gun = Items.SpawnItem(gunDef, at, Quaternion.LookRotation(player.Head.forward)).GetComponent<Interactable>();
                foreach (var body in gun.GetComponentsInChildren<Rigidbody>()) body.isKinematic = true;
                yield return new WaitForSeconds(.4f);
                var sight = Items.SpawnItem(sightDef, at + Vector3.up * .3f, gun.transform.rotation).GetComponent<Attachment>();
                yield return new WaitForSeconds(.2f);
                bool on = false;
                foreach (var mount in gun.GetComponentsInChildren<AttachmentMount>())
                    for (int m = 0; m < mount.Mounts.Length && !on; m++)
                        for (int p = 0; p < sight.AttachPoints.Length && !on; p++)
                            if (sight.AttachPoints[p].Shape == mount.Mounts[m].Shape && (mount.transform.rotation * mount.Mounts[m].Point.localRotation * Vector3.up - gun.transform.up).sqrMagnitude < .1f && mount.CanFit(sight, m, p, 0, false, out float rail))
                                on = sight.DirectAttach(mount, m, p, rail, false, 0);
                yield return new WaitForSeconds(1.5f);
                Mounted(name, gun.transform, "mounted", on);
                for (int turn = 1; turn <= 2 && on; turn++)
                {
                    byte[] data = Handovers.TrialWrite(gun);
                    foreach (var part in Handovers.TrialParts(gun)) Destroy(part);
                    yield return null;
                    gun = data == null ? null : Handovers.TrialRead(data);
                    if (!gun) { Debug.Log($"[Reticle] {name} did not come back"); break; }
                    foreach (var body in gun.GetComponentsInChildren<Rigidbody>()) body.isKinematic = true;
                    yield return new WaitForSeconds(1.5f);
                    Mounted(name, gun.transform, "given-" + turn, true);
                }
                foreach (string harm in new[] { "picture", "dark", "far off", "glass off" })
                {
                    var broken = FindObjectsByType<ReflexSight>(FindObjectsSortMode.None).OrderBy(s => (s.transform.position - gun.transform.position).sqrMagnitude).First();
                    var lens = (MeshRenderer)AccessTools.Field(typeof(ReflexSight), "_lensRenderer").GetValue(broken);
                    if (harm == "picture") lens.sharedMaterial.SetTexture("_MainTex", null);
                    if (harm == "dark") lens.sharedMaterial.SetFloat("_ReticleIntensity", 0);
                    if (harm == "glass off") lens.enabled = false;
                    if (harm == "far off") { AccessTools.Field(typeof(ReflexSight), "_baseZeroWindageElevationDegrees").SetValue(broken, new Vector2(9, 0)); AccessTools.Method(typeof(ReflexSight), "UpdateProjectionParams").Invoke(broken, null); }
                    yield return null;
                    string found = SightCheck.Look(broken);
                    yield return new WaitForSeconds(.3f);
                    string after = SightCheck.Look(broken);
                    Mounted(name, gun.transform, "mended-" + harm.Replace(" ", ""), true);
                    if (!found.Contains(harm) || after != "") throw new InvalidOperationException($"The sight was not mended: {harm}, found '{found}', left '{after}'.");
                }
                // Taken off the gun and handed over in the same moment, as when a guest pulls it off.
                var loose = gun.GetComponentsInChildren<AttachmentMount>().SelectMany(m => m.MountedAttachments).First(a => a.GetComponentInChildren<ReflexSight>());
                loose.Detach(false);
                for (int wait = 0; wait < 2; wait++)
                {
                    var record = Handovers.TrialWrite(loose.GetComponent<Interactable>());
                    var back = record == null ? null : Handovers.TrialRead(record);
                    Debug.Log($"[Reticle] taken off, frames later {wait * 3}: {(back ? "arrives" : "REFUSED")}, record {record?.Length} bytes, {Handovers.TrialCount(record)} objects");
                    if (back) foreach (var part in Handovers.TrialParts(back)) Destroy(part);
                    for (int f = 0; f < 3; f++) yield return null;
                }
                Destroy(loose.gameObject);
                if (gun) foreach (var part in Handovers.TrialParts(gun)) Destroy(part);
                yield return null;
            }
            Debug.Log("[OwnTrial] PASS looked through the sights.");
            reticlesDone = true;
        }

        private void Mounted(string name, Transform gun, string how, bool on)
        {
            var sight = FindObjectsByType<ReflexSight>(FindObjectsSortMode.None).OrderBy(s => (s.transform.position - gun.position).sqrMagnitude).FirstOrDefault();
            if (!sight) { Debug.Log($"[Reticle] {name} {how}: no sight"); return; }
            var lens = (MeshRenderer)AccessTools.Field(typeof(ReflexSight), "_lensRenderer").GetValue(sight);
            var zero = (IMenuLinkableObject.BaseZeroData)AccessTools.Field(typeof(ReflexSight), "_linkableMenu_baseZero").GetValue(sight);
            Describe($"{name} {how} on={on} zero={zero?.CalculatedZero.ToString("F2")} range={zero?.Range} guns={zero?.Firearms.Length} round={(zero?.Round ? zero.Round.name : "none")}", lens, sight);
            LookThrough(lens, sight.transform, name + "-" + how);
        }

        private static void Describe(string name, MeshRenderer lens, ReflexSight sight)
        {
            var m = lens.sharedMaterial;
            var t = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
            string Get(string p) => m.HasProperty(p) ? p == "_ReticleColor" ? m.GetColor(p).ToString() : p == "_ReticleIntensity" ? m.GetFloat(p).ToString("F2") : m.GetVector(p).ToString("F3") : "-";
            Debug.Log($"[Reticle] {name}: {m.shader.name} ok={m.shader.isSupported} queue={m.renderQueue} picture={(t ? t.name : "none")} color={Get("_ReticleColor")} bright={Get("_ReticleIntensity")} place={Get("_ReticlePosSize")} sdf={Get("_SDFData")} words=[{string.Join(" ", m.shaderKeywords)}]"
                + (sight ? $" index {sight.ReticleIndex}/{sight.ColorIndex}/{sight.IntensityIndex}" : ""));
        }

        private void LookThrough(MeshRenderer lens, Transform body, string name)
        {
            var center = lens.bounds.center;
            var target = new GameObject("Target").transform;
            target.position = center;
            StashPanel.Capture(center - body.forward * .12f, target, "sight-" + name + ".png", 0, 1, 30);
            Destroy(target.gameObject);
        }
    }
}
