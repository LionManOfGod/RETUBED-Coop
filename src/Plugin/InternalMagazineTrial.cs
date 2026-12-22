using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Disposable Hub pair only. Neither fixture writes to a player account.
    internal static class InternalMagazineTrial
    {
        private const string Model = "extref://footlong.base/Model37";

        internal static void Run(CombatItems items, Player player)
        {
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_INTERNAL_MAG") != "1") return;
            GameObject fixture = null;
            GameObject[] restored = null;
            bool scanned = false;
            try
            {
                var def = items.TrialItem(Model);
                var point = player.Head.position + Vector3.up*2f;
                fixture = Items.SpawnItem(def,point,Quaternion.identity);
                if (!fixture) throw new InvalidOperationException("No native Model37 fixture.");
                var gun = fixture.GetComponent<FirearmBase>();
                var serial = fixture.GetComponent<SerializableObjectRoot>();
                var components = serial ? string.Join(",",serial.Components.Select(e =>
                    e?.Target ? e.Target.GetType().Name : "missing")) : "no serializer";
                Debug.Log($"[Tube] Model37 class={gun?.GetType().Name} components={components} " +
                    $"barrels={gun?.GetBarrels().Length} wells={gun?.GetMagazineWells().Length} " +
                    $"internal={gun?.GetInternalMagazines().Length} spring={gun?.GetCyclicBolt(0)?.HasMainSpring} " +
                    $"lifters={fixture.GetComponentsInChildren<MagazineCarrierLifter>(true).Length}");
                var grip = fixture.GetComponent<Interactable>();
                bool shared = SharedShape(gun) && serial && grip && grip.throwable &&
                    grip.virtualRigidbody && grip.Rigidbody && !grip.IsCompoundBody;
                Debug.Log($"[Tube] Host handoff shape={shared} grip={grip} body={grip?.Rigidbody} virtual={grip?.virtualRigidbody}");
                if (!shared)
                {
                    scanned = true;
                    Alternatives();
                }
                var tube = Inspect(gun,serial);
                // Both diagnostic roots are destroyed this frame. Native release
                // drops incomplete requests, so finish the shared profile loads
                // through the native getter before releasing the last barrel.
                var profile = gun.GetBarrel(0).MuzzleVFX;
                if (profile)
                {
                    foreach (var effect in profile.SmokeVFX) _ = effect.VfxPrefab;
                    foreach (var effect in profile.FlashVFX) _ = effect.VfxPrefab;
                }
                var seed = serial.InstanceSeed;
                var buck = items.TrialItem("extref://footlong.base/Round_12GA_2_75_00Buck");
                var slug = items.TrialItem("extref://footlong.base/Round_12GA_2_75_LeadRoundSlug");
                Load(gun,tube,buck,slug);
                Verify(fixture,seed,buck,slug,"loaded");

                var state = ObjectSerialization.SaveObjectState(fixture);
                if (state == null || state.Objects.Count != 1 || state.Affixments.Count != 0)
                    throw new InvalidOperationException("Expected a single Model37 travel root.");
                var json = JsonConvert.SerializeObject(state,SaveManager.GetJsonSettings());
                var reopened = JsonConvert.DeserializeObject<CompoundObjectState>(json,SaveManager.GetJsonSettings());
                if (reopened == null || reopened.Objects.Count != 1 || reopened.Objects[0].InstanceSeed != seed)
                    throw new InvalidOperationException("Model37 travel JSON lost the root.");
                fixture.SetActive(false);
                restored = ObjectSerialization.RestoreObjects(reopened,point+Vector3.right,Quaternion.identity);
                if (restored == null || restored.Length != 1 || !restored[0] || restored[0] == fixture)
                    throw new InvalidOperationException("Model37 travel did not restore a distinct firearm.");
                Verify(restored[0],seed,buck,slug,"restored");
                Debug.Log("[Tube] PASS Model37 travel JSON preserved seed, spent chamber and ordered live buck / spent slug.");
            }
            catch
            {
                if (!scanned) Alternatives();
                throw;
            }
            finally
            {
                if (fixture) Object.Destroy(fixture);
                if (restored != null)
                    foreach (var obj in restored)
                        if (obj && obj != fixture) { obj.SetActive(false); Object.Destroy(obj); }
            }
        }

        // The generic HandoffTrial path performs native pickup, guest lift
        // and host recovery without a trigger pull. Keep the real tube on
        // the host and check only the replicated chamber on the guest.
        internal sealed class Handoff
        {
            private readonly ItemDef model, buck, slug;
            private readonly uint modelId, buckId;
            private Interactable original;
            private int seed;
            private bool lifted;

            internal Handoff()
            {
                var items = new CombatItems();
                model = items.TrialItem(Model);
                buck = items.TrialItem("extref://footlong.base/Round_12GA_2_75_00Buck");
                slug = items.TrialItem("extref://footlong.base/Round_12GA_2_75_LeadRoundSlug");
                if (!items.TryGetId(model,out modelId) || !items.TryGetId(buck,out buckId))
                    throw new InvalidOperationException("Missing Model37 handoff catalog entries.");
            }

            internal Interactable Spawn(Vector3 point)
            {
                var obj = Items.SpawnItem(model,point,Quaternion.identity);
                if (!obj) throw new InvalidOperationException("No Model37 handoff root.");
                try
                {
                    var gun = obj.GetComponent<FirearmBase>();
                    original = obj.GetComponent<Interactable>();
                    var serial = obj.GetComponent<SerializableObjectRoot>();
                    if (!SharedShape(gun) || !original || !original.throwable || !original.virtualRigidbody ||
                        !original.Rigidbody || original.IsCompoundBody)
                        throw new InvalidOperationException("Model37 cannot enter the native shared weapon path.");
                    var tube = Inspect(gun,serial);
                    seed = serial.InstanceSeed;
                    Load(gun,tube,buck,slug);
                    Verify(obj,seed,buck,slug,"offered");
                    return original;
                }
                catch
                {
                    Object.Destroy(obj);
                    throw;
                }
            }

            internal void Check(SharedItems shared,ItemState state,bool guest,bool recovered)
            {
                if (lifted && !recovered) return;
                if (recovered && !lifted) throw new InvalidOperationException("Missing guest Model37 lift.");
                if (state.Content != modelId || state.Chamber != ChamberState.Spent || state.Shots != 0 ||
                    state.Magazine != 0 || state.InsertedId != 0 || state.DisplayCount != 1 ||
                    !state.Displays[0].Chambered || !state.Displays[0].Fired || state.Displays[0].Item != buckId)
                    throw new InvalidOperationException($"Model37 state changed at handoff. Chamber={state.Chamber} shots={state.Shots} displays={state.DisplayCount}");
                if (!guest)
                {
                    if (!original || shared.FindBody(state.Id) != original)
                        throw new InvalidOperationException("Model37 native root replaced during handoff.");
                    Verify(original.gameObject,seed,buck,slug,recovered ? "recovered" : "guest lift");
                }
                lifted = true;
                if (recovered)
                    Debug.Log(guest ? "[Tube] PASS guest observed spent Model37 chamber through lift and return." :
                        "[Tube] PASS host recovered the same Model37 with ordered shells and unchanged primers.");
            }
        }

        private static void Load(FirearmBase gun,Magazine tube,ItemDef buck,ItemDef slug)
        {
            var chamber = gun.GetBarrel(0).chamber;
            var shell = new RoundData(buck);
            if (!chamber.CanLoadRound(shell) || tube.RoundCount() != 0)
                throw new InvalidOperationException("Model37 requires an empty chamber and tube.");
            chamber.LoadRound(shell,true);
            // Simulate a spent primer without firing a projectile into the Hub.
            shell.fired = true;
            var rounds = new[] { new RoundData(buck), new RoundData(slug) { fired = true } };
            if (!tube.TryGetCompatibleRoundContainer(rounds[0].roundDef.ParentType,out int a) ||
                !tube.TryGetCompatibleRoundContainer(rounds[1].roundDef.ParentType,out int b) || a != b)
                throw new InvalidOperationException("Incompatible Model37 tube ammunition.");
            var spec = tube.RoundContainers[a];
            if (spec.UseLengthBasedCapacity ? rounds.Sum(r => r.GetLength()) > spec.CapacityLength :
                rounds.Length > spec.Capacity) throw new InvalidOperationException("Model37 fixture exceeds capacity.");
            tube.RoundHolder.SetRounds(rounds);
        }

        private static bool SharedShape(FirearmBase gun) =>
            gun is SelfLoadingFirearm self && self.GetBarrels().Length == 1 &&
            self.GetBarrel(0).MuzzleTransform && self.GetBarrel(0).chamber != null && self.FireControlGroup != null;

        private static Magazine Inspect(FirearmBase gun,SerializableObjectRoot root)
        {
            if (!gun || !root || root.ItemDef.GetAsset().RefId.ToString() != Model ||
                gun.GetBarrels().Length != 1 || gun.GetBarrel(0).chamber == null ||
                gun.GetMagazineWells().Length != 0 || gun.GetInternalMagazines().Length != 1)
                throw new InvalidOperationException("Model37 requires one barrel and one internal magazine.");
            var module = gun.GetInternalMagazine(0);
            var tube = module?.Magazine;
            if (!tube || tube.currentInternalMagazine != module || tube.RoundHolder == null)
                throw new InvalidOperationException("Model37 internal magazine is not initialized.");
            Debug.Log($"[Tube] Embedded magazine={tube.name} direct={module.ConnectDirectlyToChamber} " +
                $"gunSaved={root.Components.Any(e => e?.Target == gun)} tubeSaved={root.Components.Any(e => e?.Target == tube)}");
            return tube;
        }

        private static void Verify(GameObject obj,int seed,ItemDef buck,ItemDef slug,string phase)
        {
            var gun = obj.GetComponent<FirearmBase>();
            var serial = obj.GetComponent<SerializableObjectRoot>();
            var tube = Inspect(gun,serial);
            var chamber = gun.GetBarrel(0).chamber.LoadedRound();
            var rounds = tube.GetLoadedRounds();
            if (gun is SelfLoadingFirearm self)
            {
                var breech = self.GetBreechFromBarrelIndex(0);
                Debug.Log($"[Tube] {phase} open={self.IsActionOpen()} breech={breech?.HasRound} carrier={breech?.ConnectedRoundCarrier?.HasRound()}");
                if (breech?.HasRound == true || breech?.ConnectedRoundCarrier?.HasRound() == true)
                    throw new InvalidOperationException("Model37 fixture has an extra round in transit.");
            }
            string Describe(RoundData round) => round?.def ? $"{round.def.RefId}/{round.fired}" : "empty";
            Debug.Log($"[Tube] {phase} seed={serial.InstanceSeed} chamber={Describe(chamber)} tube={string.Join(",",rounds.Select(Describe))}");
            if (serial.InstanceSeed != seed || chamber?.def != buck || !chamber.fired || rounds.Length != 2 ||
                rounds[0]?.def != buck || rounds[0].fired || rounds[1]?.def != slug || !rounds[1].fired)
                throw new InvalidOperationException($"Model37 {phase} shell order or primer mismatch.");
        }

        // Inspect prefab references only. Never spawn every firearm as a fallback.
        private static void Alternatives()
        {
            int count = 0;
            foreach (var def in ContentLoadManager.GetAssetsOfType<ItemDef>())
            {
                if (!def || !def.HasProperty<ItemFirearmDef>() || def.RefId.ToString() == Model) continue;
                ObjectHandle<GameObject> handle = null;
                try
                {
                    handle = def.Prefab.GetHandle();
                    var gun = handle.Object.GetComponent<FirearmBase>();
                    if (!gun || gun.GetInternalMagazines().Length != 1 || !gun.GetInternalMagazine(0)?.Magazine ||
                        gun.GetMagazineWells().Length != 0 || gun.GetBarrels().Length != 1) continue;
                    Debug.Log($"[Tube] Candidate {def.RefId} class={gun.GetType().Name} sharedShape={SharedShape(gun)}");
                    count++;
                }
                catch (Exception error) { Debug.LogWarning($"[Tube] Probe skipped {def.RefId} {error.Message}"); }
                finally { handle?.Release(); }
            }
            Debug.Log($"[Tube] Other single-tube prefab candidates={count}");
        }
    }
}
