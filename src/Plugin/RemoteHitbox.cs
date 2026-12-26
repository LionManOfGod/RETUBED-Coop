using Footlong;
using Footlong.Ballistics;
using Footlong.Damage;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed class RemoteHitbox : PlayerHitbox, IGetHit
    {
        private RemoteTarget owner;
        internal RemoteTarget Owner => owner;
        private float multiplier;
        private Collider hitVolume;
        private PlayerHitbox.SubHitbox[] regions;
        private float headRadius;
        internal static bool ArmorTrial => System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_ARMOR") == "1";

        public static RemoteHitbox Attach(RemoteTarget target, Transform anchor, PlayerHitbox template, bool torso, string hand = null)
        {
            var part = new GameObject("Co-op " + (hand ?? (torso ? "torso" : "head")) + " hitbox");
            part.layer = template.Collider.gameObject.layer;
            part.transform.SetParent(anchor, false);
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
            else if (template.Collider is SphereCollider original)
            {
                var sphere = part.AddComponent<SphereCollider>();
                sphere.radius = original.radius;
                sphere.center = original.center;
                volume = sphere;
            }
            else if (template.Collider is BoxCollider box)
            {
                var copy = part.AddComponent<BoxCollider>();
                copy.size = box.size;
                copy.center = box.center;
                volume = copy;
            }
            else
            {
                var capsule = (CapsuleCollider)template.Collider;
                var copy = part.AddComponent<CapsuleCollider>();
                copy.radius = capsule.radius;
                copy.height = capsule.height;
                copy.direction = capsule.direction;
                copy.center = capsule.center;
                volume = copy;
            }
            AccessTools.Field(typeof(PlayerHitbox), "_collider").SetValue(receiver,volume);
            receiver.DamageMultiplier = receiver.multiplier;
            receiver.hitVolume = volume;
            volume.isTrigger = template.Collider.isTrigger;
            volume.sharedMaterial = template.Collider.sharedMaterial;
            var body = part.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            Debug.Log($"[CoopTrial] {part.name} layer={part.layer} trigger={volume.isTrigger} multiplier={receiver.multiplier}");
            return receiver;
        }

        private void LateUpdate()
        {
            if (hitVolume.enabled != owner.Active) hitVolume.enabled = owner.Active;
            if (!owner.Active) return;
            if (headRadius > 0 && hitVolume is CapsuleCollider capsule)
            {
                if (owner.Lies)
                {
                    var along = owner.Neck - owner.Feet;
                    transform.SetPositionAndRotation(owner.Feet, Quaternion.LookRotation(Vector3.ProjectOnPlane(owner.Front, along), along));
                    capsule.height = Mathf.Max(2*capsule.radius, along.magnitude);
                    capsule.center = Vector3.up * (.5f * capsule.height);
                    return;
                }
                var head = transform.parent;
                float height = owner.Armor.Height;
                transform.SetPositionAndRotation(head.position - Vector3.up * height, Quaternion.Euler(0, head.eulerAngles.y, 0));
                capsule.height = Mathf.Max(2*capsule.radius, height - headRadius);
                capsule.center = Vector3.up * (.5f * capsule.height);
            }
        }

        // Native enemies call the nonvirtual PlayerHitbox.MeleeHit. The
        // session hook redirects only these remote volumes to their member.
        internal void ReceiveMelee(DamageSummary hit)
        {
            if (!owner.Active || hit.source.entity == owner.Id || hit.collider != hitVolume) return;
            var local = transform.InverseTransformPoint(hit.position);
            var armor = owner.Armor.At(regions, local);
            float damage = DamageCalculator.CalculateMeleePlayerDamage(hit,armor,out _);
            owner.RecordHit(hit.source.entity,damage * RemoteTarget.NativeScale,"melee",hit.position);
        }

        void IGetHit.OnHit(in HitSummary hit)
        {
            if (HitGuess.Told) Debug.Log($"[Shot] hit {name} hits={hit.Hits.Length} active={owner.Active} from={hit.Source.Source.entity} t={Time.fixedTime:F3}");
            if (!owner.Active || hit.Hits.Length == 0) return;
            var source = hit.Source.Source.entity;
            if (source == owner.Id) return;
            var local = transform.InverseTransformPoint(hit.AveragePoint);
            var armor = owner.Armor.At(regions, local);
            float scale = multiplier;
            if (headRadius > 0 && hitVolume is CapsuleCollider torso)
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
            if (owner.HeadBox == this && RaidMode.IsPlayer?.Invoke(source) == true) damage *= RaidMode.HeadScale;
            owner.RecordHit(source, damage * RemoteTarget.NativeScale, at: hit.AveragePoint);
        }

        public void OnExit(in HitSummary hit) { }
    }
}
