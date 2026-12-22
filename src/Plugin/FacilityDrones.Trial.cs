using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class FacilityDrones
    {
        private readonly bool trial;
        private Weenie trialUnit;
        private long trialStart, disabledAt, reenabledAt;
        private bool trialRetired, moved, expiredView, returnedView, verified;
        private Vector3 origin;
        private GameObject trialView;
        internal bool Verified => !trial || verified;

        private void UpdateTrial(long now)
        {
            if (trialStart == 0)
            {
                if (session.Tracks.Count == 0) return;
                var def = ContentLoadManager.GetAssetsOfType<ItemDef>()
                    .Where(item => item && item.TryGetProperty<ItemWeenieDef>(out var drone) &&
                        drone.Class == ItemWeenieDef.WeenieClass.Buffing)
                    .OrderBy(item => item.RefId.ToString(),StringComparer.Ordinal).First();
                var head = Singleton<Player>.I.Head;
                origin = head.position + head.forward*3f + Vector3.up;
                var obj = Items.SpawnItem(def,origin,Quaternion.identity);
                trialUnit = obj.GetComponent<Weenie>();
                if (!trialUnit) throw new InvalidOperationException("Missing buffing drone prefab.");
                trialUnit.team = AIManager.Team.Hostile;
                foreach (var module in obj.GetComponentsInChildren<WeenieModuleBuffing>(true)) module.BuffRange = 0;
                if (obj.TryGetComponent<Rigidbody>(out var body)) body.constraints = RigidbodyConstraints.FreezeAll;
                trialStart = now;
                Debug.Log($"[Drone] Spawned late native trial {def.RefId} guest={guest}");
                return;
            }
            long elapsed = now-trialStart;
            if (elapsed > (fireTrial ? 30000 : 10000))
                throw new TimeoutException($"Drone trial guest={guest} native={trialUnit} moved={moved} retired={trialRetired}");
            if (guest)
            {
                if (elapsed > 500 && trialUnit && trialUnit.gameObject.activeSelf)
                    throw new InvalidOperationException("Guest retained a native hostile drone.");
                if (views.TryGetValue(1,out var view))
                {
                    if (!trialView)
                    {
                        if (expiredView) returnedView = true;
                        trialView = view.Root;
                        origin = trialView.transform.position;
                        if (!trialView.activeInHierarchy || !trialView.GetComponentInChildren<MeshRenderer>() ||
                            trialView.GetComponentInChildren<Collider>(true) || trialView.GetComponentInChildren<Rigidbody>(true) ||
                            trialView.GetComponentInChildren<MonoBehaviour>(true))
                            throw new InvalidOperationException("Expected a visible mesh-only drone.");
                    }
                    if (Vector3.Distance(origin,view.Root.transform.position) > .35f) moved = true;
                }
                else if (moved && !trialRetired && !trialView) expiredView = true;
                if (!trialRetired || trialView || trialUnit) return;
                if (fireTrial && !GuestReceipt(now)) return;
                if (!moved || !returnedView)
                    throw new InvalidOperationException("Guest missed movement, expiry or reactivation of drone 1.");
                verified = true;
                Debug.Log("[Drone] PASS guest expired and restored the same drone ID before retirement.");
                Debug.Log("[Drone] PASS guest removed native hostile and followed and retired passive drone.");
                return;
            }
            if (!trialRetired)
            {
                if (elapsed < 1000) return;
                if (!trialUnit || trialUnit.AIEntity == Unity.Entities.Entity.Null ||
                    !sources.TryGetValue(trialUnit,out var source) || source.Id != 1)
                    throw new InvalidOperationException("Host did not register the late native drone.");
                if (!moved)
                {
                    trialUnit.transform.position = origin + Vector3.right;
                    Physics.SyncTransforms();
                    moved = true;
                }
                if (elapsed < 2000) return;
                if (disabledAt == 0)
                {
                    trialUnit.enabled = false;
                    disabledAt = now;
                    return;
                }
                if (now-disabledAt < 1800) return;
                if (reenabledAt == 0)
                {
                    trialUnit.enabled = true;
                    reenabledAt = now;
                    Debug.Log("[Drone] PASS host re-enabled the original native drone with ID 1.");
                    return;
                }
                if (now-reenabledAt < 1200) return;
                if (fireTrial && !damageVerified) return;
                RetireNative(trialUnit);
                trialRetired = true;
                return;
            }
            if (trialUnit || sources.ContainsKey(trialUnit)) return;
            verified = true;
            Debug.Log("[Drone] PASS host moved and retired native hostile drone.");
        }
    }
}
