using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.Damage;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Host: what a guest's blow does to the real enemy, through the game's own damage code.
    internal static class StrikeHost
    {
        private delegate void BladeDamage(SosigLink link, float loss, float bleed, Vector3 direction, Vector3 normal,
            Vector3 position, DamageSource source, out DamageSummary summary);
        private static readonly BladeDamage blade = (BladeDamage)System.Delegate.CreateDelegate(typeof(BladeDamage),
            AccessTools.Method(typeof(SosigLink), "RecordBladeDamage"));
        private static readonly AccessTools.FieldRef<SosigBody, FMODUnity.EventReference> cutSound =
            AccessTools.FieldRefAccess<SosigBody, FMODUnity.EventReference>("cutStartSound");
        private static readonly System.Reflection.MethodInfo spray = AccessTools.Method(typeof(SosigLink), "StabVFX");

        internal static int Slits;
        internal static float LastPush, LastMet, LastLean;
        internal static bool Reaches(Sosig enemy, Strike strike, TrackedPose head)
        {
            var link = enemy.body.links[strike.Link];
            if (!link || link.IsExploded) return false;
            var at = new Vector3(strike.X, strike.Y, strike.Z);
            return (at - new Vector3(head.X, head.Y, head.Z)).sqrMagnitude <= 3.5f * 3.5f &&
                (at - link.transform.position).sqrMagnitude <= 2.5f * 2.5f;
        }

        internal static void Apply(Sosig enemy, Strike strike, RemoteTarget guest, CombatItems items)
        {
            if (Guide.Take(enemy, strike.Kind)) return;
            var body = enemy.body;
            var link = body.links[strike.Link];
            var at = new Vector3(strike.X, strike.Y, strike.Z);
            var normal = new Vector3(strike.Nx, strike.Ny, strike.Nz);
            var velocity = new Vector3(strike.Vx, strike.Vy, strike.Vz);
            var source = Singleton<Player>.I.GetDamageSource();
            source.entity = guest.Id;
            source.weaponName = strike.Weapon != 0 && items.TryGetValue(strike.Weapon, out var weapon) ?
                DamageSourceUtility.GetWeaponName(weapon) : "Hands";
            DamageSummary summary;
            // The blade itself is in the guest's game, so its marks are made here.
            if (strike.Kind == StrikeKind.CutStart && body.damageRenderer) body.damageRenderer.AddDamage(at, .06f, .2f, .1f, 0);
            switch (strike.Kind)
            {
                case StrikeKind.Blunt:
                    var hand = guest.RightBox ? guest.RightBox : guest.HeadBox;
                    if (!hand) return;
                    link.BluntHit(new BluntHitSummary
                    {
                        source = source, rigidbody = hand.GetComponent<Rigidbody>(), collider = hand.GetComponent<Collider>(),
                        hitCollider = link.collider, position = at, normal = normal, relativeVelocity = velocity,
                        strength = strike.Amount, soundClass = (MeleeWeapon.BluntSoundClass)Mathf.Min(strike.Style, 3)
                    });
                    break;
                case StrikeKind.Shove:
                    var limb = link.rigidbody;
                    if (link.IsExploded || !limb || limb.isKinematic || strike.Push <= 0) return;
                    float impulse = strike.Amount / (1 / strike.Push + Impact.Give(limb, at, normal));
                    limb.AddForceAtPosition(normal * impulse, at, ForceMode.Impulse);
                    LastPush = impulse;
                    LastMet = strike.Amount;
                    if (Handovers.Scripted) Debug.Log($"[Knock] Shove limb={strike.Link} met={strike.Amount:F2} mass={strike.Push:F2} against {limb.mass:F1} impulse={impulse:F2}.");
                    if (strike.Style != 0 && guest.Muscle > 0)
                        limb.AddForceAtPosition(normal * Impact.Extra(impulse, guest.Muscle, limb.mass, strike.Push), at, ForceMode.VelocityChange);
                    break;
                case StrikeKind.Lean:
                    if (link.IsExploded || !link.rigidbody || link.rigidbody.isKinematic || strike.Push <= 0 || normal.sqrMagnitude < .5f) return;
                    EnemyLean.Press(link.rigidbody, at, normal.normalized, strike.Amount, strike.Push);
                    LastLean = strike.Amount * strike.Push;
                    break;
                case StrikeKind.CutStart:
                    blade(link, .1f, .1f, velocity, normal, at, source, out summary);
                    spray.Invoke(link, new object[] { at, velocity.sqrMagnitude > .01f ? -velocity : Vector3.up, strike.Amount });
                    Sound(link, cutSound(body), strike.Amount);
                    if (strike.Style == (byte)MeleeBlade.Cut.Type.Stab) body.Stabbed(); else body.Sliced();
                    break;
                case StrikeKind.Cut:
                    blade(link, strike.Amount, 0, velocity, normal, at, source, out summary);
                    body.DepleteMustard(strike.Amount, summary);
                    break;
                case StrikeKind.Slit:
                    // The whole length of the blade, as the game paints it for the host's own.
                    if (!body.damageRenderer || velocity.sqrMagnitude > 2 * 2) return;
                    var from = link.transform.position + link.transform.rotation * velocity;
                    float wide = Mathf.Clamp(strike.Push, .05f, .3f);
                    for (int i = 0; i < Mathf.Clamp((int)strike.Amount, 1, 4); i++)
                        body.damageRenderer.AddDamageLine(from, wide, from + link.transform.rotation * normal, wide, .2f, .1f, 0);
                    Slits++;
                    break;
                case StrikeKind.Sever:
                    if (!link.IsJointSevered) link.PartiallySever(strike.Amount, source);
                    break;
                case StrikeKind.CutEnd:
                    body.AddBleeding(strike.Amount, at, velocity, link.transform);
                    blade(link, 0, strike.Amount, velocity, normal, at, source, out summary);
                    break;
            }
        }

        private static void Sound(SosigLink link, FMODUnity.EventReference sound, float strength)
        {
            if (Singleton<global::Audio>.I)
                Singleton<global::Audio>.I.PlaySound(sound, new SoundParams { Transform = link.transform, ExtraParameters = new[] { ("Intensity", strength) } });
        }
    }
}
