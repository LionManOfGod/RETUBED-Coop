using System;
using System.Collections.Generic;
using Footlong;
using Footlong.AI;
using Footlong.Ballistics;

using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Host: what a guest's bullet hit on the guest's own screen is a hit. The bullet that flies here usually meets the
    // same enemy. When it does not, the hit is made up for with one that starts right in front of that limb.
    internal sealed partial class GuestFire
    {
        internal static int Claims, Met, MadeUp, Refused, Covered;
        // How old a guest's picture may be, how long a claim may come after the shot, and how long the own bullet has.
        private const int Freshest = 400, Latest = 1500, Patience = 120;
        private const float Beside = 1f;

        private sealed class Flown
        {
            internal ulong Player;
            internal long At;
            internal Vector3 Seen;
            internal PelletDirection[] Ways;
            internal float Speed;
            internal int Left;
            internal bool Stale;
            internal Unity.Entities.Entity Prefab;
            internal Footlong.Content.DamageSource Source;
        }
        private struct Landing { internal ulong Player; internal Sosig Enemy; internal long At; internal float Step; }
        private struct Claim { internal ulong Player; internal Sosig Enemy; internal Strike Hit; internal Flown Shot; internal long Due; }
        private readonly List<Flown> flown = new List<Flown>();
        private readonly List<Landing> landings = new List<Landing>();
        private readonly List<Claim> claims = new List<Claim>();
        // Bullets that made up for a hit and have not landed yet. They pay for no other claim.
        private readonly List<(ulong Player, Sosig Enemy, long At)> extra = new List<(ulong, Sosig, long)>();
        // Own trials: the bullets here all miss.
        internal static bool TrialMiss;
        private static GuestFire judge;

        private void Judge()
        {
            judge = this;
            var landed = new HarmonyMethod(typeof(GuestFire), nameof(Landed));
            // Bullets come in through the interface, and its method has a body of its own. Missing them would pay for every hit twice.
            int found = 0;
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(SosigLink)))
                if (method.Name is nameof(SosigLink.OnHit) or nameof(SosigLink.OnWearableHit) || method.Name.EndsWith(".OnHit", System.StringComparison.Ordinal)) { patch.Patch(method, prefix: landed); found++; }
            Debug.Log($"[Claim] Watches {found} ways for a bullet to land.");
        }

        private static void Landed(SosigLink __instance, in HitSummary hit)
        {
            if (judge == null || judge.flown.Count == 0 || !__instance.body || hit.Hits.Length == 0) return;
            var source = hit.Source.Source.entity;
            foreach (var pair in judge.targets)
            {
                if (pair.Value.Id != source) continue;
                var enemy = __instance.body.sosig;
                for (int i = 0; i < hit.Hits.Length; i++)
                {
                    int made = judge.extra.FindIndex(e => e.Player == pair.Key && e.Enemy == enemy);
                    if (made >= 0) judge.extra.RemoveAt(made);
                    else judge.landings.Add(new Landing { Player = pair.Key, Enemy = enemy, At = judge.clock.ElapsedMilliseconds, Step = Time.fixedTime });
                }
                return;
            }
        }

        private static float Off(Vector3 from, Vector3 way, Vector3 point, out float along)
        {
            along = Vector3.Dot(point - from, way);
            return (point - from - way * along).magnitude;
        }

        private static bool Wall(Vector3 from, Vector3 to) => Physics.Linecast(from, to,
            Singleton<AIManager>.I.environmentLayerMask & ~(1 << 11 | 1 << HeldSolid.Layer), QueryTriggerInteraction.Ignore);

        // The guest's game says that a bullet hit this enemy.
        internal void Claimed(ulong player, Sosig enemy, Strike hit)
        {
            Claims++;
            long now = clock.ElapsedMilliseconds;
            var at = new Vector3(hit.X, hit.Y, hit.Z);
            var way = new Vector3(hit.Nx, hit.Ny, hit.Nz);
            Flown best = null;
            float least = Beside;
            foreach (var shot in flown)
            {
                if (shot.Player != player || shot.Left <= 0 || now - shot.At > Latest) continue;
                foreach (var pellet in shot.Ways)
                {
                    var line = new Vector3(pellet.X, pellet.Y, pellet.Z);
                    // Bullets drop on the way, so the line may be a little farther off a long way out.
                    float off = Off(shot.Seen, line, at, out float along) - along * .01f;
                    // The muzzle may touch the enemy.
                    if (along < -.3f || off >= least || Vector3.Dot(line, way) < .8f) continue;
                    least = off;
                    best = shot;
                }
            }
            var link = enemy.body.links[hit.Link];
            string why = best == null ? "no such shot" : best.Stale ? "too long ago" : enemy.Dead ? "dead already" : !link || link.IsExploded ? "no such limb" :
                (at - link.transform.position).sqrMagnitude > 2.5f * 2.5f ? "too far from it" : Wall(best.Seen, at - way * .05f) ? "behind a wall" : null;
            if (why != null)
            {
                Refused++;
                if (HitGuess.Told) Debug.Log($"[Claim] refused: {why}");
                return;
            }
            best.Left--;
            claims.Add(new Claim { Player = player, Enemy = enemy, Hit = hit, Shot = best, Due = now + Patience });
        }

        private void Settle(long now)
        {
            for (int i = claims.Count - 1; i >= 0; i--)
            {
                var claim = claims[i];
                int own = landings.FindIndex(l => l.Player == claim.Player && l.Enemy == claim.Enemy && l.At >= claim.Shot.At);
                if (own >= 0)
                {
                    // A bullet through a helmet counts for the helmet and the head.
                    float step = landings[own].Step;
                    if (claim.Shot.Ways.Length == 1) landings.RemoveAll(l => l.Player == claim.Player && l.Enemy == claim.Enemy && l.Step == step);
                    else landings.RemoveAt(own);
                    claims.RemoveAt(i);
                    Met++;
                    continue;
                }
                if (now < claim.Due) continue;
                claims.RemoveAt(i);
                if (!claim.Enemy || !claim.Enemy.body || claim.Enemy.Dead) continue;
                var link = claim.Enemy.body.links[claim.Hit.Link];
                if (!link || link.IsExploded) continue;
                var limb = link.transform;
                var way = new Vector3(claim.Hit.Nx, claim.Hit.Ny, claim.Hit.Nz).normalized;
                var inside = Vector3.ClampMagnitude(new Vector3(claim.Hit.Vx, claim.Hit.Vy, claim.Hit.Vz), .5f);
                Ballistics.Instance.Spawn(claim.Shot.Prefab, way * Mathf.Min(claim.Hit.Amount, claim.Shot.Speed)).WithPosition(limb.position + limb.rotation * inside - way * .04f).WithSource(claim.Shot.Source);
                extra.Add((claim.Player, claim.Enemy, now));
                MadeUp++;
                if (HitGuess.Told) Debug.Log($"[Claim] made up for a hit on limb {claim.Hit.Link} of {claim.Enemy.name}");
            }
            landings.RemoveAll(l => now - l.At > Latest + Patience);
            flown.RemoveAll(f => now - f.At > Latest);
            extra.RemoveAll(e => now - e.At > 200);
        }

        // A player who was in the line of fire on the shooter's screen, and has got behind something since, is still hit.
        private Vector3? Cover(ShotRequest shot, Vector3 muzzle, Vector3 forward, Vector3 head)
        {
            if (!session.AimedThen(shot, out var past, out int age) || age > Freshest) return null;
            var then = new Vector3(past.X, past.Y, past.Z);
            Vector3? part = null;
            if (Off(muzzle, forward, then, out float along) < .13f && along > .3f) part = then;
            for (float down = .3f; part == null && down < 1; down += .15f)
                if (Off(muzzle, forward, then + Vector3.down * down, out along) < .2f && along > .3f) part = then + Vector3.down * down;
            if (part == null || Wall(muzzle, part.Value)) return null;
            var here = head + (muzzle + forward * along - then);
            if (!Wall(muzzle + (head - then), here)) return null;
            Covered++;
            // Close to a wall there is less room for it.
            return here - forward * (Wall(here - forward * .3f, here) ? .15f : .3f);
        }
    }
}
