using Footlong;
using Footlong.Ballistics;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed class RemoteHitbox : MonoBehaviour, IGetHit
    {
        private RemoteTarget owner;
        private float multiplier;
        private Collider hitVolume;
        private PlayerHitbox.SubHitbox[] regions;
        private float headRadius;
        internal static bool ArmorTrial => System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_ARMOR") == "1";

        public static void Attach(RemoteTarget target, Transform head, PlayerHitbox template, bool torso)
        {
            var part = new GameObject(torso ? "Co-op torso hitbox" : "Co-op head hitbox");
            part.layer = template.Collider.gameObject.layer;
            part.transform.SetParent(head, false);
            var receiver = part.AddComponent<RemoteHitbox>();
            receiver.owner = target;
            receiver.multiplier = template.DamageMultiplier;
            receiver.regions = (PlayerHitbox.SubHitbox[])AccessTools.Field(typeof(PlayerHitbox), "_subHitboxes").GetValue(template);
            Collider volume;
            if (torso)
            {
                var capsule = part.AddComponent<CapsuleCollider>();
                capsule.radius = ((CapsuleCollider)template.Collider).radius;
                var nativeHead = (PlayerHitbox)AccessTools.Field(typeof(Player), "_hitboxHead").GetValue(Singleton<Player>.I);
                receiver.headRadius = ((SphereCollider)nativeHead.Collider).radius;
                volume = capsule;
            }
            else
            {
                var sphere = part.AddComponent<SphereCollider>();
                sphere.radius = ((SphereCollider)template.Collider).radius;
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
            if (hitVolume is CapsuleCollider capsule)
            {
                var head = transform.parent;
                float height = owner.Armor.Height;
                transform.SetPositionAndRotation(head.position - Vector3.up * height, Quaternion.Euler(0, head.eulerAngles.y, 0));
                capsule.height = Mathf.Max(2*capsule.radius, height - headRadius);
                capsule.center = Vector3.up * (.5f * capsule.height);
            }
        }

        public void OnHit(in HitSummary hit)
        {
            if (!owner.Active || hit.Hits.Length == 0) return;
            var source = hit.Source.Source.entity;
            if (source == owner.Id) return;
            var local = transform.InverseTransformPoint(hit.AveragePoint);
            var armor = owner.Armor.At(regions, local);
            float scale = multiplier;
            if (hitVolume is CapsuleCollider torso)
            {
                // Player.ProjectileHit scales lower torso hits by height above the feet.
                float r = torso.radius;
                float fraction = Mathf.InverseLerp(r, Mathf.Max(2*r, torso.height - r), local.y);
                scale *= .25f + .75f * fraction * fraction;
            }
            float damage = DamageCalculator.CalculateBallisticPlayerDamage(hit, armor, out var stopped) * scale;
            if (ArmorTrial)
            {
                float bare = DamageCalculator.CalculateBallisticPlayerDamage(hit, null, out _) * scale;
                owner.Armor.Reduced |= armor && damage < bare;
                Debug.Log($"[Armor] Hit {name} local={local} armor={armor} bare={bare} applied={damage} stopped={stopped}");
            }
            owner.RecordHit(source, damage);
        }

        public void OnExit(in HitSummary hit) { }
    }
}
