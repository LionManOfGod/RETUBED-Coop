using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Ballistics;
using Footlong.Ballistics.Content;
using Footlong.Content;
using HarmonyLib;
using System.Reflection.Emit;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace RetubedCoop
{
    internal sealed partial class GuestFire : IDisposable
    {
        private static GuestFire local;
        private readonly Harmony patch = new Harmony("org.retubed.coop.projectile");
        private readonly PoseSession session;
        private readonly CombatItems items;
        private readonly Dictionary<ulong, RemoteTarget> targets;
        private readonly Stopwatch clock;
        public Vector3 LastVelocity { get; private set; }
        public int Submitted { get; private set; }
        public int Spawned { get; private set; }

        public GuestFire(PoseSession session, CombatItems items, Dictionary<ulong, RemoteTarget> targets,
            Stopwatch clock, bool guest)
        {
            this.session = session;
            this.items = items;
            this.targets = targets;
            this.clock = clock;
            if (guest)
            {
                patch.Patch(AccessTools.Method(typeof(FirearmBase), nameof(FirearmBase.Fire)),
                    transpiler: new HarmonyMethod(typeof(GuestFire), nameof(Observe)));
                local = this;
            }
            else session.ShotReceived += OnRequest;
        }

        // Observe the final projectile vector after native spread and muzzle device
        // processing. The earlier Shot event can occur without a projectile.
        private static IEnumerable<CodeInstruction> Observe(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var ignore = AccessTools.Method(typeof(FirearmBase), nameof(FirearmBase.IgnoreOwnColliders));
            var variance = AccessTools.PropertyGetter(typeof(ItemRoundDef), nameof(ItemRoundDef.VelocityVariance));
            var random = AccessTools.PropertyGetter(typeof(UnityEngine.Random), nameof(UnityEngine.Random.value));
            var sample = generator.DeclareLocal(typeof(float));
            bool capture = false;
            int count = 0, samples = 0;
            foreach (var op in instructions)
            {
                if (capture)
                {
                    if (!op.Calls(random)) throw new InvalidOperationException("Missing native velocity roll.");
                    yield return op;
                    yield return new CodeInstruction(OpCodes.Dup);
                    yield return new CodeInstruction(OpCodes.Stloc, sample);
                    samples++;
                    capture = false;
                    continue;
                }
                capture = op.Calls(variance);
                if (!op.Calls(ignore)) { yield return op; continue; }
                count++;
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op);
                yield return new CodeInstruction(OpCodes.Ldloc, sample);
                yield return CodeInstruction.Call(typeof(GuestFire), nameof(Projectile));
            }
            if (count != 1 || samples != 1) throw new InvalidOperationException("Unrecognized native projectile path.");
        }

        private static void Projectile(Ballistics.ProjectileBuild build, Transform muzzle, Vector3 velocity, FirearmBase gun, float roll)
        {
            FirearmBase.IgnoreOwnColliders(build, muzzle, velocity);
            local?.OnLocalShot(gun, muzzle, velocity, roll);
        }

        private void OnLocalShot(FirearmBase firearm, Transform muzzle, Vector3 velocity, float roll)
        {
            if (session.LocalHealth.HasValue && session.LocalHealth.Value.Phase != Life.Standing) return;
            if (!firearm.itemDef || !muzzle || !(velocity.sqrMagnitude > 0 && velocity.sqrMagnitude < float.MaxValue)) return;
            var barrels = firearm.GetBarrels();
            if (barrels.Length != 1 || !barrels[0].MuzzleTransform) return;
            var chamber = barrels[0].chamber;
            if (chamber == null || !chamber.Loaded()) return;
            var round = chamber.LoadedRound();
            if (round == null || !round.fired || !round.def || round.roundDef.NumProjectiles != 1 ||
                !items.TryGetId(firearm.itemDef, out uint gunId) || !items.TryGetId(round.def, out uint roundId)) return;
            if (!ReadDevices(barrels[0].AttachedMuzzles, roll, out var mods)) return;
            LastVelocity = velocity;
            var p = muzzle.position;
            var q = Quaternion.LookRotation(velocity);
            var pose = new TrackedPose(p.x, p.y, p.z, q.x, q.y, q.z, q.w);
            if (session.RequestShot(gunId, roundId, pose, clock.ElapsedMilliseconds, mods)) Submitted++;
        }

        private void OnRequest(ShotRequest shot)
        {
            if (!targets.TryGetValue(shot.Player, out var target) || !target.Active ||
                !items.TryGetValue(shot.Weapon, out var weapon) || !items.TryGetValue(shot.Round, out var ammo) ||
                !weapon.TryGetProperty<ItemFirearmDef>(out var firearm) ||
                !ammo.TryGetProperty<ItemRoundDef>(out var round) || round.NumProjectiles != 1 ||
                !round.ProjectileDef || !round.ParentType || Array.IndexOf(firearm.RoundTypes, round.ParentType) < 0)
                return;

            var head = session.Tracks[shot.Player].Latest.Head;
            var eye = new Vector3(head.X, head.Y, head.Z);
            var pose = shot.Muzzle;
            var muzzle = new Vector3(pose.X, pose.Y, pose.Z);
            var rotation = new Quaternion(pose.Qx, pose.Qy, pose.Qz, pose.Qw).normalized;
            if ((muzzle - eye).sqrMagnitude > 4f) return;
            float speed = Speed(shot, round);
            if (!(speed > 0 && speed < float.MaxValue)) return;

            // Prevent firing through the wall between a tracked player and the muzzle.
            if (Physics.Linecast(eye, muzzle, Physics.DefaultRaycastLayers & ~(1 << 11),
                QueryTriggerInteraction.Ignore)) return;

            var source = Singleton<Player>.I.GetDamageSource();
            source.entity = target.Id;
            source.weaponName = DamageSourceUtility.GetWeaponName(weapon);
            var velocity = rotation * Vector3.forward * speed;
            Ballistics.Instance.Spawn(round.ProjectileDef.Baked(), velocity)
                .WithPosition(muzzle).WithSource(source);
            LastVelocity = velocity;
            Spawned++;
            if (session.Sandbox) RangeScores.GuestShot(eye);
        }

        public void Dispose()
        {
            if (local == this)
            {
                local = null;
                patch.UnpatchSelf();
            }
            session.ShotReceived -= OnRequest;
        }
    }
}
