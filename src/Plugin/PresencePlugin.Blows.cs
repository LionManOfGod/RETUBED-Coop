using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.Damage;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Fists and melee weapons knock players back, whether another player or an enemy
    // swings them. The game itself only does that to its enemies.
    public sealed partial class PresencePlugin
    {
        private static ConfigEntry<bool> knockback, comfort, friendlyMelee;
        internal static int Dealt, Taken;
        internal static float TrialGained, TrialVignette;
        internal static void TrialOptions(PoseSession session, bool strike)
        {
            walker.Config.SaveOnConfigSet = false;
            comfort.Value = friendlyMelee.Value = true;
            if (strike) session.PublishKnock(Describe(walker.targets.Keys.First(), KnockKind.Player, Vector3.down * .3f, Vector3.forward * 5, 3, 5, 3));
        }
        internal static string TrialReach;

        private static ConfigEntry<MicMode> microphone;

        internal static void TrialMicrophone() => walker.Config.SaveOnConfigSet = false;

        private void BindOptions()
        {
            microphone = Config.Bind("Voice", "Microphone", MicMode.HoldLeftStick, "When the other players hear you. AlwaysOn sends only while you speak. The Voice page of the wrist menu changes this too.");
            knockback = Config.Bind("Knockback", "Knockback", true, "Punches and melee weapons knock you back, from the other player and from enemies.");
            comfort = Config.Bind("Knockback", "Comfort vignette", false, "Darkens the edges of your view while you are knocked back or pushed. For motion sickness.");
            friendlyMelee = Config.Bind("Knockback", "Melee damage between players", false, "The other player's punches and melee weapons hurt you.");
        }

        // What each part of an enemy weighs. A player takes off as fast as that part would.
        internal const float LimbMass = 10;
        // The hand behind a held weapon keeps pushing. The game gives a fist this weight.
        private const float HandMass = 5;
        private Vector3 thrown;
        private float shoved;

        private Vector3 TakeKnock()
        {
            var push = thrown;
            thrown = Vector3.zero;
            if (push != Vector3.zero) { TrialGained = push.magnitude; Moved(TrialGained); }
            return push;
        }

        // How fast something other than the player's own stick moves the view.
        private void Moved(float speed) => shoved = Mathf.Max(shoved, speed);

        private static void AfterVignette(Player __instance, TunnelingVignette ____vignette, float ____vignetteStrength)
        {
            if (!walker || walker.session == null || walker.shoved <= 0) return;
            if (comfort.Value && ____vignette && !Singleton<Settings>.I.settings["vignette"].boolValue)
                TrialVignette = Mathf.Max(TrialVignette, ____vignette.strength = Mathf.Min(walker.shoved, __instance.CharacterController.Velocity.magnitude) * ____vignetteStrength);
            // The game brakes a standing player this fast. In the air nothing does.
            if (__instance.CharacterController.Motor.GroundingStatus.IsStableOnGround) walker.shoved = Mathf.Max(0, walker.shoved - 5 * Time.deltaTime);
        }

        private void PatchBlows()
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(PresencePlugin), name);
            bumping.Patch(AccessTools.Method(typeof(Player), "Update_Vignette"), postfix: Hook(nameof(AfterVignette)));
            bumping.Patch(AccessTools.Method(typeof(PlayerHitbox), nameof(PlayerHitbox.MeleeHit)), postfix: Hook(nameof(AfterMelee)));
            bumping.Patch(AccessTools.Method(typeof(SosigHoldable), nameof(SosigHoldable.PlayPlayerHitSFX)), postfix: Hook(nameof(AfterEnemySwing)));
        }

        // The game tells the hit first and the weapon that made it right after.
        private static (PlayerHitbox Box, DamageSummary Hit, int Frame) struck;
        private static void AfterMelee(PlayerHitbox __instance, DamageSummary __0)
        {
            struck = default;
            if (!walker || walker.session == null) return;
            // A Meathack has no such weapon to ask.
            if (__0.source.name == "Meathack") walker.EnemyBlow(__instance, __0, LimbMass);
            else struck = (__instance, __0, Time.frameCount);
        }

        private static void AfterEnemySwing(SosigHoldable __instance)
        {
            var (box, hit, frame) = struck;
            struck = default;
            if (!box || frame != Time.frameCount || !walker || walker.session == null || !__instance.Rigidbody || hit.direction.sqrMagnitude < .01f) return;
            walker.EnemyBlow(box, hit, HandMass + 1 / Impact.Give(__instance.Rigidbody, hit.position, hit.direction.normalized));
        }

        private void EnemyBlow(PlayerHitbox box, DamageSummary hit, float mass)
        {
            var push = hit.direction / (1 / mass + 1 / LimbMass);
            ulong victim = box is RemoteHitbox remote ? targets.FirstOrDefault(t => t.Value == remote.Owner).Key : session.LocalId;
            if (victim == 0) return;
            var head = victim == session.LocalId ? player.Head.position : targets[victim].HeadPosition;
            var knock = Describe(victim, KnockKind.Enemy, hit.position - head, push, 0, 0, 0);
            if (victim == session.LocalId) Apply(knock, true); else session.PublishKnock(knock);
        }

        private static Knock Describe(ulong victim, KnockKind kind, Vector3 at, Vector3 push, float strength, float damage, byte sound)
        {
            at = Vector3.ClampMagnitude(at, 3.9f);
            push = Vector3.ClampMagnitude(push, 490);
            return new Knock { Victim = victim, Kind = kind, X = at.x, Y = at.y, Z = at.z, Ix = push.x, Iy = push.y, Iz = push.z,
                Strength = Mathf.Clamp(strength, 0, 1900), Damage = Mathf.Clamp(damage, 0, 900), Sound = sound };
        }

        private void OnKnock(ulong attacker, Knock knock)
        {
            if (knock.Kind == KnockKind.Hurt)
            {
                // Host: this guest wants to be hurt by the other player's blows.
                if (guest || !targets.TryGetValue(attacker, out var target)) return;
                var by = knock.Victim != session.LocalId && targets.TryGetValue(knock.Victim, out var other) ? other.Id : player.AIEntity;
                target.RecordHit(by, knock.Damage, "melee", target.HeadPosition + new Vector3(knock.X, knock.Y, knock.Z));
                return;
            }
            if (appliedPhase != Life.Standing || !player || !player.Head) return;
            Apply(knock, knock.Kind == KnockKind.Enemy);
            if (knock.Kind == KnockKind.Enemy) return;
            var at = player.Head.position + new Vector3(knock.X, knock.Y, knock.Z);
            Thud(at, knock.Strength, knock.Sound);
            if (!friendlyMelee.Value || knock.Damage <= 0) return;
            if (guest) { session.PublishKnock(Describe(attacker, KnockKind.Hurt, at - player.Head.position, Vector3.zero, 0, knock.Damage, 0)); return; }
            var box = (PlayerHitbox)AccessTools.Field(typeof(Player), "_hitboxTorso").GetValue(player);
            var source = player.GetDamageSource();
            if (targets.TryGetValue(attacker, out var striker)) source.entity = striker.Id;
            box.MeleeHit(new DamageSummary { amount = knock.Damage, collider = box.Collider, position = at, source = source });
        }

        private void Apply(Knock knock, bool enemy)
        {
            if (!knockback.Value) return;
            var push = new Vector3(knock.Ix, knock.Iy, knock.Iz) / LimbMass;
            thrown += push;
            Taken++;
            Debug.Log($"[Knock] {(enemy ? "An enemy" : "Another player")} knocked this player back at {push.magnitude:F2} m/s.");
        }

        private static readonly Dictionary<byte, FMODUnity.EventReference> thuds = new Dictionary<byte, FMODUnity.EventReference>();
        private static void Thud(Vector3 at, float strength, byte kind)
        {
            if (thuds.Count == 0)
            {
                var body = Resources.FindObjectsOfTypeAll<SosigBody>().FirstOrDefault();
                if (!body) return;
                foreach (var (i, name) in new[] { "bluntHitSoundSmall", "bluntHitSoundMed", "bluntHitSoundLarge", "bluntHitSoundPunch" }.Select((n, i) => ((byte)i, n)))
                    thuds[i] = (FMODUnity.EventReference)AccessTools.Field(typeof(SosigBody), name).GetValue(body);
            }
            if (Singleton<global::Audio>.I && thuds.TryGetValue(kind, out var sound))
                Singleton<global::Audio>.I.PlaySound(sound, new SoundParams { WorldPos = at, ExtraParameters = new[] { ("Intensity", strength / 20) } });
        }

        private sealed class Swing
        {
            internal Interactable Held;
            internal Rigidbody Body;
            internal Collider[] Shapes;
            internal readonly Dictionary<ulong, float> Touching = new Dictionary<ulong, float>();
        }
        private readonly Swing leftSwing = new Swing(), rightSwing = new Swing();

        private void FixedUpdate()
        {
            if (session == null || !player || !player.Head || appliedPhase != Life.Standing || Pause.IsPaused) return;
            foreach (var pair in avatars)
            {
                if (session.Parked(pair.Key) || BodyFor(pair.Key) != null || !pair.Value[0]) continue;
                Reach(player.LeftInteractionHand, leftSwing, pair.Key, pair.Value[0].position);
                Reach(player.RightInteractionHand, rightSwing, pair.Key, pair.Value[0].position);
            }
        }

        private static readonly AccessTools.FieldRef<HandCollider, Collider[]> handShapes = AccessTools.FieldRefAccess<HandCollider, Collider[]>("colliders");

        private void Reach(InteractionHand hand, Swing swing, ulong victim, Vector3 head)
        {
            if (!hand || (hand.HoverPosition - head).sqrMagnitude > 2.5f * 2.5f) { swing.Touching.Remove(victim); return; }
            var held = hand.HoldingInteractable ? hand.HoldingInteractable.Root : null;
            if (!swing.Body || swing.Held != held)
            {
                swing.Held = held;
                swing.Body = held ? held.Rigidbody : hand.collider ? hand.collider.GetComponent<Rigidbody>() : null;
                swing.Shapes = held ? held.GetComponentsInChildren<Collider>() : hand.collider ? handShapes(hand.collider) : null;
                swing.Touching.Clear();
            }
            if (!swing.Body || swing.Shapes == null) return;
            float height = session.Looks.TryGetValue(victim, out var look) && look.Height > .3f ? look.Height : 1.65f;
            float near = float.MaxValue;
            Vector3 at = default, middle = default;
            Collider part = null;
            foreach (var shape in swing.Shapes)
            {
                if (!shape || !shape.enabled || shape.isTrigger || !shape.gameObject.activeInHierarchy || shape is MeshCollider mesh && !mesh.convex) continue;
                if ((shape.bounds.ClosestPoint(head) - head).sqrMagnitude > height * height + 1) continue;
                var inside = Spine(head, height, shape.bounds.center);
                var surface = shape.ClosestPoint(inside);
                inside = Spine(head, height, surface);
                surface = shape.ClosestPoint(inside);
                // The head is a ball at the top of the body.
                float gap = (surface - inside).magnitude - (inside.y > head.y - .1f ? .13f : .18f);
                if (gap >= near) continue;
                near = gap;
                at = surface;
                middle = inside;
                part = shape;
            }
            if (Handovers.Scripted && held) TrialReach = $"near={near:F2} at={at} head={head} speed={swing.Body.GetPointVelocity(at)} body={swing.Body.position} shapes={swing.Shapes.Length} touching={swing.Touching.ContainsKey(victim)}";
            if (near > .04f) { swing.Touching.Remove(victim); return; }
            if (near > 0 || swing.Touching.ContainsKey(victim)) return;
            swing.Touching[victim] = Time.fixedTime;
            var speed = swing.Body.GetPointVelocity(at);
            var along = middle - at;
            if (along.sqrMagnitude < .0004f) along = speed;
            along.Normalize();
            // Nobody swings faster. A hand that teleports or snap-turns seems to.
            float met = Mathf.Min(20, Vector3.Dot(speed, along));
            // The game takes anything slower than this for a touch.
            if (met < .5f || !Handovers.Scripted && hand.velocityEstimator && hand.velocityEstimator.GetVelocityEstimate().magnitude < .6f) return;
            Hit(hand, swing, victim, head, at, along, met, part);
        }

        private static Vector3 Spine(Vector3 head, float height, Vector3 near) => new Vector3(head.x, Mathf.Clamp(near.y, head.y - height + .18f, head.y), head.z);

        private delegate void Multiplier(MeleeWeapon weapon, Collider shape, out float damage, out float extra);
        private static readonly Multiplier multiplier = (Multiplier)System.Delegate.CreateDelegate(typeof(Multiplier), AccessTools.Method(typeof(MeleeWeapon), "GetBluntDamageMultiplier"));

        private void Hit(InteractionHand hand, Swing swing, ulong victim, Vector3 head, Vector3 at, Vector3 along, float met, Collider part)
        {
            float mass = 1 / Impact.Give(swing.Body, at, along) + (swing.Held ? HandMass : 0);
            float impulse = met / (1 / mass + 1 / LimbMass);
            var weapon = swing.Held ? part.GetComponentInParent<MeleeWeapon>() : null;
            float scale = 1, damage = 0;
            if (weapon) multiplier(weapon, part, out scale, out _);
            float strength = (Mathf.Sqrt(met + .5f) - 1) * 1.5f * scale;
            float muscle = Impact.OwnStrength();
            if (muscle > 0 && (!swing.Held || weapon)) impulse += LimbMass * Impact.Extra(impulse, muscle, LimbMass, swing.Body.mass);
            if (met > 1.5f)
            {
                damage = 5 * Mathf.Max(1, muscle);
                // What the same weapon does to a player in an enemy's hands.
                if (weapon && weapon.itemDef && weapon.itemDef.TryGetProperty<ItemSosigHoldableDef>(out var def) && def.playerMeleeDamage > 0) damage = def.playerMeleeDamage * Mathf.Max(1, muscle);
            }
            byte sound = (byte)(swing.Held ? weapon ? Mathf.Min((int)weapon.bluntSoundClass, 2) : 1 : 3);
            swing.Body.AddForceAtPosition(-along * impulse, at, ForceMode.Impulse);
            if (!session.PublishKnock(Describe(victim, KnockKind.Player, at - head, along * impulse, Mathf.Max(0, strength), damage, sound))) return;
            Dealt++;
            Thud(at, strength, sound);
            hand.PlayHapticBuzz(Mathf.Clamp01(met / 6), .08f);
            Debug.Log($"[Knock] Hit player={victim} with {(swing.Held ? swing.Held.name : "a fist")} at {met:F1} m/s, mass={mass:F2} impulse={impulse:F1}.");
        }
    }
}
