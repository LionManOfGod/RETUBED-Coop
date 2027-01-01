using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Ballistics;
using Footlong.Content;
using Footlong.Damage;
using UnityEngine;

namespace RetubedCoop
{
    // Guest: what this player's own bullet does to an enemy is shown at once. The host still counts it, and its
    // answer takes the way there and back. Only what is seen is guessed: never health, a lost limb or a death.
    internal sealed class HitGuess
    {
        internal static readonly bool Told = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OWNSAVE") != null;
        internal static int Shown, Confirmed, Lone;
        // From the hit on this screen until the host's wound came.
        internal static float LastWait;
        private const float Patience = 1.2f, Same = .22f;

        private struct Guess
        {
            internal Vector3 At;
            internal byte Link;
            internal float Time;
        }
        private readonly List<Guess> open = new List<Guess>();

        // How the body gives way: a short push that fades.
        private readonly Vector3[] push = new Vector3[EnemySnapshot.LinkCount], offset = new Vector3[EnemySnapshot.LinkCount];
        private float pushedAt = -10;
        private const float Lasts = .35f, Furthest = .07f;
        // A blow with a fist or a weapon moves the whole body, and for longer than a bullet does.
        internal const float FurthestBlow = .25f;
        private const float BlowLasts = .55f;
        private float lasts = Lasts;
        internal static int Blows;
        internal static float LastBlow;

        private static readonly Dictionary<ItemDef, (SosigStatsProfile Stats, SosigLinkStatsProfile Links)> known = new();

        private static bool Stats(ItemDef body, out (SosigStatsProfile Stats, SosigLinkStatsProfile Links) found)
        {
            if (known.TryGetValue(body, out found)) return found.Stats;
            foreach (var profile in ContentLoadManager.GetAssetsOfType<SosigProfile>())
            {
                if (!profile || profile.SosigBody == null || !profile.SosigBody.TryGetAsset(out var own) || own != body) continue;
                if (!profile.Stats.TryGetAsset(out var stats) || !profile.LinkStats.TryGetAsset(out var links) || !stats || !links) continue;
                found = (stats, links);
                break;
            }
            known[body] = found;
            return found.Stats;
        }

        // What the game would do with this hit on its own enemy.
        internal Gash? Hit(ItemDef body, byte link, Transform[] bones, in HitSummary hit)
        {
            var way = hit.AverageVelocity;
            Push(link, way.normalized * Mathf.Clamp(hit.TotalEnergy / 2500, .015f, Furthest));
            if (!Stats(body, out var known)) return null;
            var damage = DamageCalculator.CalculateBallisticSosigDamage(hit, known.Stats, known.Links.LinkStats(link), .05f, .25f, 1);
            if (damage.ignored || !damage.hasVisualDamage || !(damage.visualDamageRadius > 0) || !(damage.visualDamageStrength > 0)) return null;
            var bone = bones[link];
            var at = Quaternion.Inverse(bone.rotation) * (hit.AveragePoint - bone.position);
            var gash = new Gash
            {
                Target = 1, Kind = GashKind.Mark, Link = link, EndLink = link, Spray = damage.visualDamageStrength > .25f, X = at.x, Y = at.y, Z = at.z,
                Radius = damage.visualDamageRadius, Damage = damage.visualDamageStrength, Deform = damage.visualDamageStrength
            };
            if (!gash.Valid) return null;
            Forget();
            open.Add(new Guess { At = at, Link = link, Time = Time.unscaledTime });
            Shown++;
            return gash;
        }

        internal void Push(byte link, Vector3 by, bool blow = false)
        {
            if (Time.unscaledTime - pushedAt > lasts) Array.Clear(push, 0, push.Length);
            pushedAt = Time.unscaledTime;
            lasts = blow ? BlowLasts : Lasts;
            float most = blow ? FurthestBlow : Furthest, spread = blow ? .6f : 2;
            if (blow) { Blows++; LastBlow = by.magnitude; }
            for (int i = 0; i < push.Length; i++)
                push[i] = Vector3.ClampMagnitude(push[i] + by / (1 + spread * System.Math.Abs(i - link)), most);
        }

        private void Forget()
        {
            Lone += open.RemoveAll(g => Time.unscaledTime - g.Time > Patience);
        }

        // The host's own word on a hit that is shown already. The mark is not painted twice, and it does not splash again.
        internal bool Known(ref Gash gash)
        {
            Forget();
            if (gash.Old || gash.Kind != GashKind.Mark) return false;
            for (int i = 0; i < open.Count; i++)
            {
                if (open[i].Link != gash.Link || (open[i].At - new Vector3(gash.X, gash.Y, gash.Z)).sqrMagnitude > Same * Same) continue;
                LastWait = Time.unscaledTime - open[i].Time;
                open.RemoveAt(i);
                Confirmed++;
                gash.Spray = false;
                // The way through the body was not guessed.
                return !gash.Line;
            }
            return false;
        }

        // Before the body is moved, so that the push does not become part of where it stands.
        internal void Before(Transform[] bones)
        {
            for (int i = 0; i < bones.Length; i++)
            {
                if (offset[i] == Vector3.zero) continue;
                bones[i].position -= offset[i];
                offset[i] = Vector3.zero;
            }
        }

        internal void After(Transform[] bones)
        {
            float age = (Time.unscaledTime - pushedAt) / lasts;
            if (age >= 1) return;
            // Quickly out and slowly back.
            float share = age < .15f ? age / .15f : 1 - (age - .15f) / .85f;
            for (int i = 0; i < bones.Length; i++) bones[i].position += offset[i] = push[i] * share;
        }
    }
}
