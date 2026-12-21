using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Ballistics;
using Footlong.Ballistics.Content;
using Footlong.Content;
using Footlong.PortCompat;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace RetubedCoop
{
    internal sealed class GuestFire : IDisposable
    {
        private readonly PoseSession session;
        private readonly CombatItems items;
        private readonly Dictionary<ulong, RemoteTarget> targets;
        private readonly Stopwatch clock;
        public int Submitted { get; private set; }
        public int Spawned { get; private set; }

        public GuestFire(PoseSession session, CombatItems items, Dictionary<ulong, RemoteTarget> targets,
            Stopwatch clock, bool guest)
        {
            this.session = session;
            this.items = items;
            this.targets = targets;
            this.clock = clock;
            if (guest) PortGameEvents.Shot += OnLocalShot;
            else session.ShotReceived += OnRequest;
        }

        private void OnLocalShot(Vector3 position, UnityEngine.Object source)
        {
            if (session.LocalHealth.HasValue && session.LocalHealth.Value.Phase != Life.Standing) return;
            if (!(source is FirearmBase firearm) || !firearm.itemDef) return;
            var barrels = firearm.GetBarrels();
            if (barrels.Length != 1 || !barrels[0].MuzzleTransform) return;
            var chamber = barrels[0].chamber;
            if (chamber == null || !chamber.Loaded()) return;
            var round = chamber.LoadedRound();
            if (round == null || !round.fired || !round.def || round.roundDef.NumProjectiles != 1 ||
                !items.TryGetId(firearm.itemDef, out uint gunId) || !items.TryGetId(round.def, out uint roundId)) return;
            if (session.RequestShot(gunId, roundId, PresencePlugin.Capture(barrels[0].MuzzleTransform),
                clock.ElapsedMilliseconds)) Submitted++;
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
            float speed = round.BaseProjectileVelocity;
            if (!(speed > 0 && speed < float.MaxValue) || (muzzle - eye).sqrMagnitude > 4f) return;

            // Prevent firing through the wall between a tracked player and the muzzle.
            if (Physics.Linecast(eye, muzzle, Physics.DefaultRaycastLayers & ~(1 << 11),
                QueryTriggerInteraction.Ignore)) return;

            var source = Singleton<Player>.I.GetDamageSource();
            source.entity = target.Id;
            source.weaponName = DamageSourceUtility.GetWeaponName(weapon);
            var velocity = rotation * Vector3.forward * speed;
            Ballistics.Instance.Spawn(round.ProjectileDef.Baked(), velocity)
                .WithPosition(muzzle).WithSource(source);
            Spawned++;
            if (session.Sandbox) RangeScores.GuestShot(eye);
        }

        public void Dispose()
        {
            PortGameEvents.Shot -= OnLocalShot;
            session.ShotReceived -= OnRequest;
        }
    }
}
