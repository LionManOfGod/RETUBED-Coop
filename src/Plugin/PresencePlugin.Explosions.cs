using Footlong;
using Footlong.AI;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Only the host subscribes. The native explosion still handles its local Player.
        private void OnExplosion(Vector3 origin, UnityEngine.Object source)
        {
            if (source) DoorPieces.Active?.Blast(origin, source);
            if (!source || targets.Count == 0) return;
            var kind = source switch
            {
                FragExplosion => BlastKind.Frag,
                StunExplosion => BlastKind.Stun,
                CryoExplosion => BlastKind.Cryo,
                VoltExplosion => BlastKind.Volt,
                ChaffExplosion => BlastKind.Chaff,
                CleanseExplosion => BlastKind.Cleanse,
                GravSinkExplosion => BlastKind.Gravity,
                _ => BlastKind.Force
            };
            session.PublishBlast(kind,source is Component part ? BlastDisplay.Name(part.transform.root.gameObject) : 0,origin.x,origin.y,origin.z);
            if (source is not ForceExplosion blast) return;
            var fields = Traverse.Create(blast);
            if (!fields.Field<bool>("DoesOverpressureDamage").Value) return;
            var radius = fields.Field<Vector2>("forceRadiusMinMax").Value;
            var damage = fields.Field<Vector2>("damageMinMax").Value;
            bool checkCover = fields.Field<bool>("raycastLineOfSight").Value;
            var attacker = fields.Field<DamageSource>("damageSource").Value.entity;
            float scale = fields.Field<float>("playerDamageScale").Value * RemoteTarget.NativeScale;
            foreach (var pair in targets)
            {
                var target = pair.Value;
                if (!target.Active) continue;
                // Player.Update_TorsoTransform puts the native torso at head height.
                // Its two half-strength overpressure samples therefore coincide.
                var head = target.HeadPosition;
                float distance = Vector3.Distance(origin, head);
                if (distance >= radius.y || (checkCover && Singleton<AIManager>.I.EnvironmentLineCast(origin, head))) continue;
                if (distance > .01f) Shove(pair.Key, head, (head - origin) / distance * (ShovePerLife * (1 - distance / radius.y)));
                float falloff = 1 - Mathf.InverseLerp(radius.x, radius.y, distance);
                target.RecordHit(attacker, scale * Mathf.Lerp(damage.x, damage.y, falloff * falloff), "overpressure");
            }
        }
    }
}
