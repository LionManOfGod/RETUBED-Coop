using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class FacilityWorld
    {
        private bool trial, trialDone;
        private long trialStart, turnSeen;
        private int trialStep, trialFuse = -1, trialProp = -1, trialCube = -1, trialGrid = -1;
        private bool lidAsked;
        private bool trialEmp, trialStorm, trialSettling;
        internal bool Verified => !trial || trialDone;

        private void StartTrial(bool smoke)
        {
            trial = smoke && session.StageNumber == 0 && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_WORLD") == "1";
            if (!trial) return;
            trialFuse = Array.FindIndex(fuses,f => f && power(f));
            trialProp = Array.FindIndex(props,p => p && !p.Broken && p.isActiveAndEnabled);
            trialCube = Array.FindIndex(cubes,c => c && !c.IsShattered && c.isActiveAndEnabled);
            trialGrid = Array.FindIndex(grids,g => g && g.isActiveAndEnabled);
            Debug.Log($"[World] Trial fuse={trialFuse} prop={trialProp} growth={trialCube} laser={trialGrid} turrets={turrets.Length}");
            AddTrialStorms();
        }

        // Turrets and nanite growth appear in few layouts. Place the game's own
        // ones on both computers before the hardware is counted.
        internal static void AddTrialHardware()
        {
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_SMOKE") != "1" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_WORLD") != "1") return;
            var hidden = new GameObject("Coop trial hardware");
            hidden.SetActive(false);
            void Add<T>(string name, Vector3 place) where T : Component
            {
                var prefab = TrialRoom<T>(name);
                var copy = prefab ? UnityEngine.Object.Instantiate(prefab,hidden.transform,false) : null;
                var part = copy ? copy.GetComponentInChildren<T>(true) : null;
                if (!part) { Debug.LogWarning($"[World] No {typeof(T).Name} in {name} ({(bool)prefab})."); return; }
                part.transform.SetParent(null,false);
                part.transform.position = place;
                part.gameObject.SetActive(true);
            }
            var above = new Vector3(0,250,0);
            Add<TurretFloorCeiling>("Turret",above);
            Add<NaniteCube>("Infected",above+Vector3.right*20);
            UnityEngine.Object.Destroy(hidden);
        }

        // The first room whose name fits and which really has the part.
        private static GameObject TrialRoom<T>(string word) where T : Component
        {
            var prefab = HarmonyLib.AccessTools.FieldRefAccess<Footlong.PCG.RoomProfile,Footlong.Content.InternalReference<GameObject>>("prefab");
            foreach (var room in Footlong.Content.ContentLoadManager.GetAssetsOfType<Footlong.PCG.RoomProfile>()
                .Where(r => r && r.name.IndexOf(word,StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(r => r.name,StringComparer.Ordinal))
            {
                var found = prefab(room)?.GetHandle()?.Object;
                if (found && found.GetComponentInChildren<T>(true)) return found;
            }
            return null;
        }

        // Real storms are rare. Give both sides a component with its own looks and no dust.
        private void AddTrialStorms()
        {
            var root = new GameObject("Coop trial storms");
            root.SetActive(false);
            GravityStormWeather Make()
            {
                var storm = root.AddComponent<GravityStormWeather>();
                heavyLook(storm) = Look(root,"heavy");
                lightLook(storm) = Look(root,"light");
                heavyDust(storm) = Dust(root);
                lightDust(storm) = Dust(root);
                return storm;
            }
            if (!UnityEngine.Object.FindFirstObjectByType<GravityStormWeather>()) gravity = Make();
            if (!UnityEngine.Object.FindFirstObjectByType<TimeStormWeather>())
            {
                clock = root.AddComponent<TimeStormWeather>();
                slowLook(clock) = Look(root,"slow");
                fastLook(clock) = Look(root,"fast");
            }
            root.SetActive(true);
        }

        private static ParticleSystem Dust(GameObject root)
        {
            var child = new GameObject("dust");
            child.transform.SetParent(root.transform,false);
            var dust = child.AddComponent<ParticleSystem>();
            dust.GetComponent<ParticleSystemRenderer>().enabled = false;
            return dust;
        }

        private static UnityEngine.Rendering.Volume Look(GameObject root, string name)
        {
            var child = new GameObject(name);
            child.transform.SetParent(root.transform,false);
            var look = child.AddComponent<UnityEngine.Rendering.Volume>();
            look.weight = 0;
            return look;
        }

        private void UpdateTrial()
        {
            if (!trial || trialDone || session.Tracks.Count == 0 || mismatched && !guest) return;
            if (trialStart == 0) trialStart = now;
            if (mismatched) throw new InvalidOperationException("Facility hardware differs between computers.");
            long elapsed = now-trialStart;
            if (elapsed > 40000)
                throw new TimeoutException($"World trial stalled guest={guest} lids={string.Join(",",lids.Select((_,i) => Angle(i).ToString("F0")))} gravity={pull(gravity):F2} step={trialStep} alarm={SecuritySystem.AlertActive} emp={trialEmp} storm={trialStorm}");
            foreach (int i in nudging.Keys.ToArray()) if (nudging[i].Step()) nudging.Remove(i);
            if (guest) GuestTrial(elapsed);
            else HostTrial(elapsed);
        }

        // Moves the lid as a hand would, without telling the sync code.
        private void SetLidLocal(int i, bool open)
        {
            if (open) Unlatch(lids[i]);
            nudging[i] = new Swing(lids[i],open,Angle(i));
        }
        private readonly Dictionary<int,Swing> nudging = new Dictionary<int,Swing>();

        private void Passed(string what)
        {
            Debug.Log($"[World] PASS {(guest ? "guest" : "host")} {what} at={System.DateTime.Now:mm:ss.f}");
            trialStep++;
        }

        private void GuestTrial(long elapsed)
        {
            if (!received || elapsed < 800) return;
            switch (trialStep)
            {
                case 0:
                    if (trialFuse < 0) { Passed("no fuse in this layout"); break; }
                    if (!power(fuses[trialFuse])) { Passed("fuse pulled"); break; }
                    var fuse = Fuse(fuses[trialFuse]);
                    if (!fuse) break;
                    if (wanted.ContainsKey(trialFuse)) break;
                    Pull(fuses[trialFuse]);
                    if (!power(fuses[trialFuse])) throw new InvalidOperationException("Guest pulled a fuse without the host.");
                    break;
                case 1:
                    if (trialProp < 0 || Broken(PropStart+trialProp)) { Passed("breakable " + (trialProp >= 0)); break; }
                    props[trialProp].Break();
                    if (props[trialProp].Broken) throw new InvalidOperationException("Guest broke a prop without the host.");
                    break;
                case 2:
                    if (trialCube < 0 || Broken(CubeStart+trialCube)) { Passed("nanite growth " + (trialCube >= 0)); break; }
                    cubes[trialCube].Shatter();
                    if (cubes[trialCube].IsShattered) throw new InvalidOperationException("Guest shattered growth without the host.");
                    break;
                case 3:
                    if (!Singleton<SecuritySystem>.I) { Passed("no security system"); break; }
                    if (SecuritySystem.AlertActive)
                    {
                        if (Singleton<SecuritySystem>.I.AlertTimer < 1) throw new InvalidOperationException("Guest alarm lost its timer.");
                        Passed($"alarm timer={Singleton<SecuritySystem>.I.AlertTimer:F1}");
                        break;
                    }
                    Singleton<SecuritySystem>.I.Alert(Singleton<Player>.I.Head.position);
                    break;
                case 4:
                    if (trialGrid >= 0 && gridShock(grids[trialGrid]) > 0) trialEmp = true;
                    if (turrets.Length > 0 && turrets[0].Unit && turrets[0].Unit.IsDisrupted) turnSeen = now;
                    if (machines.Length > 0 && machines[0] || lids.Length > 0 && !lidOpen[0] && trialStep == 4) break;
                    if ((trialGrid < 0 || trialEmp) && (turrets.Length == 0 || turnSeen != 0)) Passed("laser and turret disruption");
                    break;
                case 5:
                    // The host holds the first turret at a fixed heading and counts one shot.
                    if (turrets.Length > 0 && (Mathf.Abs(Mathf.DeltaAngle(heading(turrets[0].Unit),123)) > 2 || turretFlashes == 0)) break;
                    Passed($"turret heading and shot turrets={turrets.Length}");
                    break;
                case 6:
                    if (gravity && pull(gravity) > 2.4f && heavyLook(gravity).weight > .7f &&
                        clock && SharedItems.HostTimescale(ClockKey) > 1.2f && fastLook(clock).weight > .5f)
                    {
                        trialStorm = true;
                        Passed($"storms gravity={pull(gravity):F2} clock={SharedItems.HostTimescale(ClockKey):F2}");
                    }
                    break;
                case 7:
                    // Close the first lid again from this side, then open the last one.
                    if (lids.Length > 1 && !lidAsked && !swinging.ContainsKey(0))
                    {
                        if (!Shown(0)) throw new InvalidOperationException("Host lid did not open here.");
                        lidAsked = true;
                        SetLidLocal(0,false);
                        SetLidLocal(lids.Length-1,true);
                    }
                    if (lids.Length > 1 && (nudging.Count > 0 || wanted.Count > 0 || Shown(0) || !Shown(lids.Length-1))) break;
                    if (SecuritySystem.AlertActive || pull(gravity) > 1.05f || SharedItems.HostTimescale(ClockKey) > 1.02f) break;
                    // Give the host time to start its own later checks first.
                    if (!trialSettling) { trialSettling = true; turnSeen = now; break; }
                    if (now-turnSeen < 1500) break;
                    Passed($"alarm and storms ended, lids={lids.Length} machines={machines.Length}");
                    trialDone = true;
                    break;
            }
        }

        private void HostTrial(long elapsed)
        {
            switch (trialStep)
            {
                case 0:
                    if (trialFuse >= 0 && power(fuses[trialFuse])) break;
                    if (trialFuse >= 0 && pulled.Count == 0) break;
                    if (trialFuse >= 0 && !shared.RegisteredItem(Fuse(fuses[trialFuse]))) throw new InvalidOperationException("Loose fuse was not shared.");
                    Passed("fuse");
                    break;
                case 1:
                    if (trialProp >= 0 && !Broken(PropStart+trialProp) || trialCube >= 0 && !Broken(CubeStart+trialCube)) break;
                    Passed("breakables");
                    break;
                case 2:
                    if (Singleton<SecuritySystem>.I && !SecuritySystem.AlertActive) break;
                    if (trialGrid >= 0) grids[trialGrid].EMPHit(6);
                    if (turrets.Length > 0) ((IDamagableMachine)turrets[0].Unit).EMPHit(1.5f);
                    Passed("alarm");
                    if (machines.Length > 0 && machines[0]) machines[0].Destruct(Vector3.up,1);
                    if (lids.Length > 0) SetLid(0,true);
                    trialStart = now;
                    break;
                case 3:
                    if (elapsed < 1800) break;
                    if (turrets.Length > 0) turrets[0].Shots++;
                    Passed("disruption");
                    break;
                case 4:
                    if (turrets.Length > 0) heading(turrets[0].Unit) = 123;
                    if (elapsed < 4000) break;
                    if (gravity) gravity.StopAllCoroutines();
                    if (clock) clock.StopAllCoroutines();
                    pull(gravity) = 2.5f;
                    // A real storm may have been fading the opposite way.
                    if (lightLook(gravity)) lightLook(gravity).weight = 0;
                    if (slowLook(clock)) slowLook(clock).weight = 0;
                    heavyLook(gravity).weight = .8f;
                    SharedItems.Mirror(1.4f,"timestorm",true);
                    fastLook(clock).weight = .6f;
                    if (elapsed < 6500) break;
                    Passed("storm");
                    break;
                case 5:
                    SharedItems.Mirror(1,"timestorm",true);
                    pull(gravity) = 1;
                    heavyLook(gravity).weight = fastLook(clock).weight = 0;
                    if (Singleton<SecuritySystem>.I) Singleton<SecuritySystem>.I.CancelAlert();
                    Passed("ended");
                    break;
                case 6:
                    if (lids.Length > 1 && (Shown(0) || !Shown(lids.Length-1))) break;
                    Passed("complete");
                    trialDone = true;
                    break;
            }
        }
    }
}
