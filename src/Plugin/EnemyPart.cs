using System;
using System.Collections.Generic;
using Footlong;
using Footlong.AI;
using Footlong.Ballistics;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    // Guest: one limb of an enemy that lives in the host's game. The guest's own fists
    // and weapons hit it with the game's physics, and the host is told what landed.
    internal sealed class EnemyPart : MonoBehaviour, IGetHit, IGetBluntHit, ICuttable
    {
        internal static Func<Strike, bool> Report;
        internal static CombatItems Items;
        internal static int Reported, Bullets, Blunts, Cuts, Shoves, Leans;
        internal ulong Target;
        internal byte Link;
        internal float Radius;
        private readonly CutLog cuts = new CutLog();

        internal EnemyView View;

        // Only this player's own bullets fly here, but a grenade's splinters may come from anybody.
        public void OnHit(in HitSummary hit)
        {
            var player = Singleton<Player>.I;
            if (View == null || !player || hit.Source.Source.entity != player.AIEntity) return;
            try { View.Guess(Link, hit); }
            catch (Exception error) { Debug.LogWarning("[Wounds] Could not show a hit. " + error); View = null; }
            // What is a hit here is one for the host too. The rest of a big shell is left to the host.
            for (int i = 0; i < hit.Hits.Length && i < 9; i++)
            {
                var one = hit.Hits[i];
                float speed = one.Velocity.magnitude;
                if (!(speed > 1)) continue;
                var way = one.Velocity / speed;
                var on = Quaternion.Inverse(transform.rotation) * (one.Hit.point - transform.position);
                Tell(new Strike { Target = Target, Link = Link, Kind = StrikeKind.Bullet, Amount = Mathf.Min(speed, 2000), X = one.Hit.point.x, Y = one.Hit.point.y, Z = one.Hit.point.z,
                    Nx = way.x, Ny = way.y, Nz = way.z, Vx = on.x, Vy = on.y, Vz = on.z });
            }
        }

        public void BluntHit(BluntHitSummary hit)
        {
            // By the speed of the blow. By its strength it was a centimeter, which looked as if nothing had happened.
            float met = Mathf.Abs(Vector3.Dot(hit.normal, hit.relativeVelocity));
            if (!Handovers.Echo(hit.collider)) View?.Nudge(Link, -hit.normal * Mathf.Clamp(met * .03f, .02f, HitGuess.FurthestBlow), transform.position - hit.position);
            ReportBlunt(Target, Link, hit);
        }
        public void StartCut(MeleeBlade.Cut cut)
        {
            var way = cut.blade.weapon.Rigidbody.linearVelocity;
            if (!Handovers.Echo(cut.blade) && way.sqrMagnitude > .01f) View?.Nudge(Link, way.normalized * Mathf.Clamp(way.magnitude * .02f, .02f, .12f), way);
            cuts.Start(cut, Target, Link);
        }
        public void UpdateCut(MeleeBlade.Cut cut) => cuts.Update(cut, Target, Link, transform, Radius);
        public void EndCut(MeleeBlade.Cut cut) => cuts.End(cut, Target, Link);

        private static Strike At(ulong target, byte link, StrikeKind kind, Vector3 position, Vector3 normal, Vector3 velocity, float amount)
        {
            velocity = Vector3.ClampMagnitude(velocity, 100);
            return new Strike
            {
                Target = target, Link = link, Kind = kind, Amount = Mathf.Clamp(amount, 0, 2000),
                X = position.x, Y = position.y, Z = position.z, Nx = normal.x, Ny = normal.y, Nz = normal.z,
                Vx = velocity.x, Vy = velocity.y, Vz = velocity.z
            };
        }

        private static uint WeaponId(Component part)
        {
            var root = part ? part.GetComponentInParent<SerializableObjectRoot>() : null;
            var def = root ? root.ItemDef.GetAsset() : null;
            return def && Items != null && Items.TryGetId(def, out uint id) ? id : 0;
        }

        private static void Tell(Strike strike)
        {
            if (Report == null || !Report(strike)) return;
            Reported++;
            if (strike.Kind == StrikeKind.Blunt) Blunts++; else if (strike.Kind == StrikeKind.Shove) Shoves++; else if (strike.Kind == StrikeKind.Lean) Leans++; else if (strike.Kind == StrikeKind.Bullet) Bullets++; else Cuts++;
        }

        internal static void ReportBlunt(ulong target, byte link, BluntHitSummary hit)
        {
            if (Handovers.Echo(hit.collider)) return;
            var strike = At(target, link, StrikeKind.Blunt, hit.position, hit.normal, hit.relativeVelocity, hit.strength);
            strike.Style = (byte)hit.soundClass;
            if (hit.soundClass != MeleeWeapon.BluntSoundClass.Punch) strike.Weapon = WeaponId(hit.collider);
            Tell(strike);
        }

        // Which way the limb is pushed, how fast the two met, and the mass behind it.
        internal static bool ReportShove(ulong target, byte link, Vector3 at, Vector3 normal, Vector3 middle, Vector3 velocity, Rigidbody hitter)
        {
            if (Vector3.Dot(normal, middle - at) < 0) normal = -normal;
            float speed = Mathf.Abs(Vector3.Dot(normal, velocity));
            if (speed < .3f || !hitter || Handovers.Echo(hitter)) return false;
            var strike = At(target, link, StrikeKind.Shove, at, normal, velocity, speed);
            strike.Push = Mathf.Clamp(1 / Impact.Give(hitter, at, normal), 0, 200);
            strike.Style = (byte)(Fist(hitter) ? 1 : 0);
            Tell(strike);
            return true;
        }

        // A hand or a held thing that keeps pressing. The speed is what it would gain if the
        // limb were not there.
        internal static bool Presses(Rigidbody hitter) => hitter && !Handovers.Echo(hitter) && (hitter.GetComponent<HandCollider>() ||
            hitter.GetComponentInParent<Interactable>() is { } item && item && (item.IsBeingHeld || item.IsBeingHeldCompound));

        internal static void ReportLean(ulong target, byte link, Vector3 at, Vector3 along, float speed, Rigidbody hitter)
        {
            var strike = At(target, link, StrikeKind.Lean, at, along, along * speed, speed);
            strike.Push = Mathf.Clamp(1 / Impact.Give(hitter, at, along), 0, 200);
            Tell(strike);
        }

        private static bool Fist(Rigidbody hitter) => hitter.GetComponent<HandCollider>() ||
            hitter.TryGetComponent<Interactable>(out var item) && item.IsBeingHeld && hitter.GetComponentInChildren<MeleeWeapon>() is { } weapon && weapon && !weapon.IsCutting;

        // SosigLink.UpdateCut keeps the same tally of how deep and how far a blade went.
        internal sealed class CutLog
        {
            private sealed class Tally
            {
                internal float Depth, Left, Right, Pending, Inner, Sever, Drawn;
                internal int Lines;
                internal Vector3 Base, Tip;
                internal int SeverLink = -1;
                internal float NextSend;
                internal uint Weapon;
            }
            private readonly Dictionary<MeleeBlade.Cut, Tally> open = new Dictionary<MeleeBlade.Cut, Tally>();

            internal void Start(MeleeBlade.Cut cut, ulong target, byte link)
            {
                if (Handovers.Echo(cut.blade)) return;
                float slice = cut.GetSlicePos;
                var tally = new Tally { Depth = cut.GetStabDepth, Left = slice, Right = slice, Weapon = WeaponId(cut.blade) };
                open[cut] = tally;
                var velocity = cut.blade.weapon.Rigidbody.linearVelocity;
                var enter = cut.GetEnterPosition();
                Send(StrikeKind.CutStart, cut, tally, target, link, enter, velocity, Strength(cut));
            }

            internal void Update(MeleeBlade.Cut cut, ulong target, byte link, Transform limb, float radius)
            {
                if (!open.TryGetValue(cut, out var tally)) return;
                float reach = cut.GetStabDepth, depth = reach > 0 ? Mathf.Min(Mathf.Sqrt(reach * .5f), .35f) : 0;
                float power = cut.blade.weapon.GetBladeDamageMultiplier(), gain = 0;
                if (tally.Depth < depth) { gain += depth - tally.Depth; tally.Depth = depth; }
                if (cut.blade.edges != MeleeBlade.Edges.None)
                {
                    float slice = cut.GetSlicePos, moved = 0;
                    if (tally.Right < slice) { moved += slice - tally.Right; tally.Right = slice; }
                    if (slice < tally.Left) { moved += tally.Left - slice; tally.Left = slice; }
                    gain += moved;
                    if (moved > 0 && cut.blade.canSeverSosig) Sever(cut, tally, link, limb, radius, moved * power);
                }
                float inside = Mathf.Max(0, cut.ExitDepthClamped - cut.EnterDepthClamped);
                if (gain > 0) tally.Pending += power * gain * inside;
                // SosigLink.UpdateCut paints the whole blade once for every two centimeters that it moves.
                tally.Drawn += gain;
                if (tally.Drawn > .02f)
                {
                    tally.Drawn = Mathf.Repeat(tally.Drawn, .02f);
                    tally.Lines++;
                    var turn = Quaternion.Inverse(limb.rotation);
                    tally.Base = turn * (cut.blade.GetBasePos() - limb.position);
                    tally.Tip = turn * (cut.blade.GetTipPos() - limb.position);
                }
                if (Time.unscaledTime < tally.NextSend) return;
                Flush(cut, tally, target, link);
            }

            private void Flush(MeleeBlade.Cut cut, Tally tally, ulong target, byte link)
            {
                tally.NextSend = Time.unscaledTime + .05f;
                var velocity = cut.blade.weapon.Rigidbody.linearVelocity;
                if (tally.Pending > .00001f)
                {
                    tally.Inner += tally.Pending;
                    Send(StrikeKind.Cut, cut, tally, target, link, cut.GetEnterPosition(), velocity,
                        tally.Pending * 900 * cut.blade.bleedingMultiplier);
                    tally.Pending = 0;
                }
                if (tally.Lines > 0)
                {
                    // Both ends as the limb sees them: it is a moment behind on the host.
                    var along = Vector3.ClampMagnitude(tally.Tip - tally.Base, 1.09f);
                    Tell(new Strike { Target = target, Link = link, Kind = StrikeKind.Slit, Weapon = tally.Weapon, X = cut.GetEnterPosition().x, Y = cut.GetEnterPosition().y, Z = cut.GetEnterPosition().z,
                        Nx = along.x, Ny = along.y, Nz = along.z, Vx = tally.Base.x, Vy = tally.Base.y, Vz = tally.Base.z, Amount = Mathf.Min(tally.Lines, 4), Push = Mathf.Clamp(cut.blade.width + .05f, .05f, .3f) });
                    tally.Lines = 0;
                }
                if (tally.Sever > .001f && tally.SeverLink >= 0)
                {
                    Send(StrikeKind.Sever, cut, tally, target, (byte)tally.SeverLink, cut.GetCutCenter(), velocity, tally.Sever);
                    tally.Sever = 0;
                }
            }

            private static void Sever(MeleeBlade.Cut cut, Tally tally, byte link, Transform limb, float radius, float amount)
            {
                var offset = cut.GetCutCenter() - limb.position;
                bool above = Vector3.Dot(offset, limb.up) > 0;
                if (above && link == 3 || !above && link == 0) return;
                radius = Mathf.Max(.01f, radius);
                float share = Mathf.Clamp01((cut.ExitDepthClamped - cut.EnterDepthClamped) / radius);
                tally.SeverLink = above ? link + 1 : link;
                tally.Sever += share * amount * (1 - Mathf.Abs(Vector3.Dot(limb.up, cut.blade.transform.right))) / radius * .5f;
            }

            internal void End(MeleeBlade.Cut cut, ulong target, byte link)
            {
                if (!open.TryGetValue(cut, out var tally)) return;
                open.Remove(cut);
                if (!cut.blade || !cut.blade.weapon || !cut.blade.weapon.Rigidbody) return;
                Flush(cut, tally, target, link);
                Send(StrikeKind.CutEnd, cut, tally, target, link, cut.GetEnterPosition(), cut.blade.weapon.Rigidbody.linearVelocity,
                    tally.Inner * 300 * cut.blade.bleedingMultiplier);
            }

            private static void Send(StrikeKind kind, MeleeBlade.Cut cut, Tally tally, ulong target, byte link, Vector3 at, Vector3 velocity, float amount)
            {
                var strike = At(target, link, kind, at, (at - cut.GetCutCenter()).normalized, velocity, amount);
                strike.Weapon = tally.Weapon;
                strike.Style = (byte)cut.type;
                Tell(strike);
            }

            private static float Strength(MeleeBlade.Cut cut) =>
                (cut.blade.weapon.Rigidbody.linearVelocity.magnitude / 5f + .2f) * Mathf.Sqrt(cut.blade.length);
        }
    }
}
