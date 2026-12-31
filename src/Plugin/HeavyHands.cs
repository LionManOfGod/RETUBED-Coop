using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Off, the game's enemies take a fist as the game wants it: a hard one is a quarter of what makes them stagger.
    // On, whoever is hit by a hand or a melee weapon goes back with it, and a hard blow knocks them off their feet.
    // The game that runs the enemy decides, so in a room that is the host's setting.
    internal static class HeavyHands
    {
        internal static ConfigEntry<bool> On;
        internal static int Pushed, Felled;
        // The user, 2026-12-28: a good blow did and moved about twice what the game's own does, and one and a half times is enough.
        internal const float Share = 1.5f / 2;
        // Meters a second. A weapon is easily swung faster than a fist.
        private const float Least = 1.2f, HandFells = 4, WeaponFells = 6.5f, Fastest = 9;
        // What an ordinary enemy weighs. Bigger ones give way less.
        private const float Usual = 40, Again = 4;
        private static readonly Dictionary<SosigBody, (float Hit, float Fell)> last = new Dictionary<SosigBody, (float, float)>();

        internal static void Start(Harmony harmony)
        {
            // The game calls it through the interface, which has a body of its own.
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(SosigLink)).Where(m => m.Name == nameof(SosigLink.BluntHit) || m.Name.EndsWith(".BluntHit", System.StringComparison.Ordinal)))
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(HeavyHands), nameof(Before)), postfix: new HarmonyMethod(typeof(HeavyHands), nameof(After)));
        }

        private static (SosigLink Link, int Frame, Vector3 At) harder;
        // The game's own force grows with the root of the speed, so a wild swing did little more than a tap.
        // It still limits how much blunt blows take in a second.
        private static void Before(SosigLink __instance, ref BluntHitSummary __0)
        {
            if (On == null || !On.Value || !__instance || !Swung(__0, out _)) return;
            // One of the two ways in may call the other.
            var now = (__instance, Time.frameCount, __0.position);
            if (harder.Equals(now)) return;
            harder = now;
            float speed = Mathf.Min(Fastest, Mathf.Abs(Vector3.Dot(__0.normal, __0.relativeVelocity)));
            // Never less than the game's own.
            __0.strength *= Mathf.Max(1, Share * (1 + Mathf.Max(0, speed - 1.5f) * .6f));
        }

        // Only what a player swings, not what falls on them or what another enemy holds.
        private static bool Swung(in BluntHitSummary hit, out bool hand)
        {
            hand = hit.soundClass == MeleeWeapon.BluntSoundClass.Punch;
            if (!hit.collider) return false;
            if (hand) return true;
            if (hit.rigidbody && hit.rigidbody.TryGetComponent<SosigHoldable>(out var theirs) && theirs.IsBeingHeld) return false;
            var item = hit.collider.GetComponentInParent<Interactable>();
            return hit.collider.GetComponentInParent<RemoteHitbox>() || item && item.Root.IsBeingHeld && hit.collider.GetComponentInParent<MeleeWeapon>();
        }

        // Not when something else here has answered the blow, as the guide does.
        private static void After(SosigLink __instance, BluntHitSummary __0, bool __runOriginal)
        {
            if (!__runOriginal || On == null || !On.Value || !__instance) return;
            try { Push(__instance, __0); }
            catch (System.Exception error) { On = null; Debug.LogWarning("[Heavy] Turned off. " + error); }
        }

        private static void Push(SosigLink link, BluntHitSummary hit)
        {
            var body = link.body;
            if (!body || body.BodyState == SosigBody.EBodyState.Dead || !link.rigidbody || link.rigidbody.isKinematic || !Swung(hit, out bool hand)) return;
            var way = Vector3.Dot(hit.normal, link.transform.position - hit.position) < 0 ? -hit.normal : hit.normal;
            float speed = Mathf.Min(Fastest, Mathf.Abs(Vector3.Dot(way, hit.relativeVelocity)));
            if (speed < Least) return;
            way.y = Mathf.Clamp(way.y, -.1f, .3f);
            way.Normalize();
            float now = Time.time;
            // One blow can meet several parts.
            if (last.TryGetValue(body, out var before) && now - before.Hit < .2f && now >= before.Hit) return;
            if (last.Count > 100) last.Clear();
            var parts = body.links.Where(l => l && !l.IsExploded && !l.IsJointSevered && l.rigidbody && !l.rigidbody.isKinematic).Select(l => l.rigidbody).ToArray();
            float weight = parts.Sum(p => p.mass), give = Mathf.Clamp01(Usual / Mathf.Max(1, weight));
            float gain = speed * .5f * give * Share;
            foreach (var part in parts) part.AddForce(way * gain, ForceMode.VelocityChange);
            link.rigidbody.AddForceAtPosition(way * gain, hit.position, ForceMode.VelocityChange);
            Pushed++;
            float fell = before.Fell;
            if (speed * give * Share >= (hand ? HandFells : WeaponFells) && (fell == 0 || now - fell > Again || now < fell))
            {
                body.GoBallistic(.9f);
                BodyWalls.Watch(body.gameObject, parts, link.rigidbody, 4);
                fell = now;
                Felled++;
            }
            last[body] = (now, fell);
            Debug.Log($"[Heavy] {(hand ? "A hand" : "A weapon")} at {speed:F1} m/s moves {weight:F0} kg by {gain:F1} m/s{(fell == now ? " and knocks it down" : "")}.");
        }
    }
}
