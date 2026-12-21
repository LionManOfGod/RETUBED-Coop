using Footlong;
using Footlong.Ballistics;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed class RemoteHitbox : MonoBehaviour, IGetHit
    {
        private RemoteTarget owner;
        private float multiplier;
        private Collider hitVolume;

        public static void Attach(RemoteTarget target, Transform head, PlayerHitbox template, bool torso)
        {
            var part = new GameObject(torso ? "Co-op torso hitbox" : "Co-op head hitbox");
            part.layer = template.Collider.gameObject.layer;
            part.transform.SetParent(head, false);
            var receiver = part.AddComponent<RemoteHitbox>();
            receiver.owner = target;
            receiver.multiplier = template.DamageMultiplier;
            Collider volume;
            if (torso)
            {
                var capsule = part.AddComponent<CapsuleCollider>();
                capsule.height = .76f;
                capsule.radius = .18f;
                part.transform.position = head.position - Vector3.up * .52f;
                part.transform.rotation = Quaternion.identity;
                volume = capsule;
            }
            else
            {
                var sphere = part.AddComponent<SphereCollider>();
                sphere.radius = .13f;
                volume = sphere;
            }
            receiver.hitVolume = volume;
            volume.isTrigger = template.Collider.isTrigger;
            volume.sharedMaterial = template.Collider.sharedMaterial;
            var body = part.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            Debug.Log($"[CoopTrial] {part.name} layer={part.layer} trigger={volume.isTrigger} multiplier={receiver.multiplier}");
        }

        private void LateUpdate()
        {
            if (hitVolume.enabled != owner.Active) hitVolume.enabled = owner.Active;
            if (!owner.Active) return;
            if (transform.localPosition.sqrMagnitude > .01f)
                transform.SetPositionAndRotation(transform.parent.position - Vector3.up * .52f, Quaternion.identity);
        }

        public void OnHit(in HitSummary hit)
        {
            if (!owner.Active || hit.Hits.Length == 0) return;
            var source = hit.Source.Source.entity;
            if (source == owner.Id) return;
            float damage = DamageCalculator.CalculateBallisticPlayerDamage(hit, null, out _) * multiplier;
            owner.RecordHit(source, damage);
        }

        public void OnExit(in HitSummary hit) { }
    }
}
