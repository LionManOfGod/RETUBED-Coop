using System;
using Footlong;
using Footlong.Serialization;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        private bool StandaloneRound(Round wrapper,Cartridge top,SharedItems shared)
        {
            if (!wrapper || !wrapper.isActiveAndEnabled || wrapper.hasBeenLoaded ||
                !top.MatchesLive(wrapper.roundData) || wrapper.transform.parent ||
                wrapper.gameObject.scene != SceneManager.GetActiveScene()) return false;
            var body = wrapper.interactable;
            if (!body || !body.isActiveAndEnabled || body.isBeingDestroyed || body.gameObject != wrapper.gameObject ||
                body.IsCompoundBody || body.Root != body || body.IsBeingHeldOrJointedBodyIsHeld ||
                (body.virtualRigidbody && (body.virtualRigidbody.parent || body.virtualRigidbody.jointedBodies.Count != 0)) ||
                (body.throwable && (body.throwable.parentMultiGrab || body.throwable.IsMultiGrabChild)) ||
                weaponTokens.ContainsKey(body) || shared.RegisteredItem(body) || LevelRecycler.IsActivePreview(body)) return false;
            var stored = body.GetComponent<Storable>();
            if (stored && (stored.IsInStorage || stored.IsHarnessed)) return false;
            var rb = body.Rigidbody;
            if (!rb || rb.gameObject != wrapper.gameObject || rb.isKinematic ||
                !body.TryGetComponent<SerializableObjectRoot>(out var serial) || !serial.isActiveAndEnabled ||
                serial.ItemDef.GetAsset() != top.Data.def ||
                body.GetComponentsInChildren<SerializableObjectRoot>(true).Length != 1 ||
                body.GetComponentsInChildren<Interactable>(true).Length != 1 ||
                body.GetComponentsInChildren<Rigidbody>(true).Length != 1 ||
                body.GetComponentsInChildren<Round>(true).Length != 1 ||
                body.GetComponentInChildren<Joint>(true)) return false;
            foreach (var joint in Object.FindObjectsByType<Joint>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                if (joint && joint.connectedBody == rb) return false;
            return true;
        }

        // Only called once the original is known to lack its live top. Keeping
        // an uncertain cartridge is safer than deleting unrelated ammunition.
        private static bool RefuseLoose(string reason)
        {
            Debug.Log("[Gear] Kept loose cartridge: " + reason);
            return false;
        }

        // Once per actual receipt with a missing top, never during normal
        // publication or preflight. Loaded wrappers can live until end-of-frame.
        private bool FindLooseTop(uint token,uint seq,SelfLoadingFirearm gun,Magazine original,Magazine replacement,
            SharedItems shared,out CartridgeWitness saved,out Interactable wrapper)
        {
            saved = null;
            wrapper = null;
            if (!gun || FLSceneManager.IsLoadingNewScene || !cartridges.TryGetValue(token,out var history) ||
                !weaponOriginals.TryGetValue(token,out var item) || !item || item.isBeingDestroyed ||
                item.GetComponent<SelfLoadingFirearm>() != gun || shared.RegisteredItem(item) ||
                LevelRecycler.IsActivePreview(item) || !PrivateMagazine(original,shared,true) ||
                (replacement && !LooseReplacement(replacement,shared,out _))) return false;
            var scene = SceneManager.GetActiveScene();
            var well = gun.GetMagazineWell(0);
            if (!scene.isLoaded || item.gameObject.scene != scene || original.gameObject.scene != scene ||
                !well || well.CurrentMagazine) return false;
            foreach (var candidate in history)
                if (candidate.Covers(seq) && candidate.MissingTop(original))
                {
                    if (saved != null) return RefuseLoose("ambiguous history");
                    saved = candidate;
                }
            if (saved == null) return false;
            var top = saved.Saved[0];
            if (!top.MatchesLive(top.Data)) return RefuseLoose("spent or changed top");
            foreach (var round in gun.GetLoadedRounds())
                if (ReferenceEquals(round,top.Data)) return RefuseLoose("top still in this gun");
            Round found = null;
            foreach (var round in Object.FindObjectsByType<Round>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                if (round && ReferenceEquals(round.roundData,top.Data))
                {
                    if (found) return RefuseLoose("several wrappers");
                    found = round;
                }
            if (!found) return RefuseLoose("no wrapper");
            if (!StandaloneRound(found,top,shared)) return RefuseLoose("wrapper not standalone");
            var alias = HasLoadedAlias(top.Data);
            if (alias != false) return RefuseLoose(alias.HasValue ? "loaded elsewhere" : "unreadable holder");
            wrapper = found.interactable;
            return true;
        }

        // TryLoad can throw after a native holder accepts the reference but
        // before RoundLoadTrigger sets hasBeenLoaded. Inspect even disabled
        // holders. An unreadable holder cannot establish exclusive ownership.
        private static bool? HasLoadedAlias(RoundData data)
        {
            bool uncertain = false;
            bool Contains<T>() where T : MonoBehaviour
            {
                foreach (var component in Object.FindObjectsByType<T>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                {
                    if (!component || !(component is ILoadable holder)) continue;
                    // These holders are created in Awake. A never-awakened
                    // inactive template has no chamber, breech or carrier yet.
                    if (!component.didAwake && (component is FirearmBase || component is MagazineCarrierLifter))
                        continue;
                    try
                    {
                        var rounds = holder.GetLoadedRounds();
                        if (rounds == null) { uncertain = true; continue; }
                        foreach (var round in rounds)
                            if (ReferenceEquals(round,data)) return true;
                    }
                    catch (Exception error) when (error is NullReferenceException || error is MissingReferenceException ||
                        error is InvalidOperationException || error is ArgumentException || error is IndexOutOfRangeException)
                    {
                        Debug.Log($"[Gear] Unreadable cartridge holder {component.GetType().Name} {component.name} active={component.gameObject.activeInHierarchy} awake={component.didAwake} {error.GetType().Name}");
                        uncertain = true;
                    }
                }
                return false;
            }

            // Magazines expose their holders directly, including in storage.
            // Avoid allocating a copy of every magazine's contents.
            foreach (var mag in Object.FindObjectsByType<Magazine>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            {
                if (!mag || mag.RoundHolder == null) continue;
                for (int i=0; i<mag.RoundHolder.RoundCount(); i++)
                    if (ReferenceEquals(mag.RoundHolder.GetRound(i),data)) return true;
            }
            if (Contains<FirearmBase>() || Contains<MagazineCarrierLifter>() ||
                Contains<RevolverSpeedloader>() || Contains<StripperClip>()) return true;
            if (uncertain) return null;
            return false;
        }

        private static void ConsumeLooseTop(CartridgeWitness saved,uint seq,Interactable body,SharedItems shared)
        {
            saved.Used = true;
            try { shared.Consume(body); }
            finally
            {
                saved.Removed = !body || !body.gameObject.activeSelf;
                if (saved.Removed) saved.AppliedAt = seq;
            }
            if (!saved.Removed) throw new NativeGearPendingException("Cannot retire the loose original cartridge.");
        }
    }
}
