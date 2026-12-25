using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Ballistics;
using Footlong.Ballistics.Content;
using Footlong.Content;
using Footlong.FirearmModules;
using HarmonyLib;
using System.Reflection.Emit;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace RetubedCoop
{
    internal sealed partial class GuestFire : IDisposable
    {
        private static GuestFire local;
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.projectile");
        private readonly PoseSession session;
        private readonly CombatItems items;
        private readonly Dictionary<ulong, RemoteTarget> targets;
        private readonly Stopwatch clock;
        private readonly bool orderTrial;
        private readonly Func<ShotRequest,ExtractedItem.Mount,bool?> directMuzzle;
        internal readonly Func<FirearmBase,uint> GunToken;
        private readonly List<(RemoteTrack Track, ShotRequest Shot, long Deadline, uint Generation, bool Devices)> awaitingPose = new();
        private struct Volley
        {
            internal Vector3 First;
            internal PelletDirection[] Extra;
            internal int Count;
        }

        // Host: the way to an enemy's place now from the one the guest saw.
        internal Func<TrackedPose, Vector3, uint, Vector3> Shift;
        private readonly bool trace = Environment.GetEnvironmentVariable("RETUBED_COOP_REPLY") == "1";
        public int LastCount { get; private set; }
        public Vector3 LastVelocity { get; private set; }
        public int Submitted { get; private set; }
        public int Spawned { get; private set; }
        internal static int TrialShots;

        public GuestFire(PoseSession session, CombatItems items, Dictionary<ulong, RemoteTarget> targets,
            Stopwatch clock, bool guest, bool orderTrial, Func<FirearmBase,uint> gunToken)
        {
            this.session = session;
            this.items = items;
            this.targets = targets;
            this.clock = clock;
            this.orderTrial = orderTrial;
            directMuzzle = IsDirectMuzzle;
            GunToken = gunToken;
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
            // Keep partial shells local to this Fire call, including nested discharges.
            var volley = generator.DeclareLocal(typeof(Volley));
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
                yield return new CodeInstruction(OpCodes.Ldarg_2);
                yield return new CodeInstruction(OpCodes.Ldloc, sample);
                yield return new CodeInstruction(OpCodes.Ldloca, volley);
                yield return CodeInstruction.Call(typeof(GuestFire), nameof(Projectile));
            }
            if (count != 1 || samples != 1) throw new InvalidOperationException("Unrecognized native projectile path.");
        }

        private static void Projectile(Ballistics.ProjectileBuild build, Transform muzzle, Vector3 velocity, FirearmBase gun, Barrel barrel, float roll, ref Volley volley)
        {
            FirearmBase.IgnoreOwnColliders(build, muzzle, velocity);
            local?.OnLocalShot(gun, barrel, muzzle, velocity, roll, ref volley);
        }

        private void OnLocalShot(FirearmBase firearm, Barrel barrel, Transform muzzle, Vector3 velocity, float roll, ref Volley volley)
        {
            if (session.LocalHealth.HasValue && session.LocalHealth.Value.Phase != Life.Standing) return;
            if (!firearm.itemDef || !muzzle || !(velocity.sqrMagnitude > 0 && velocity.sqrMagnitude < float.MaxValue)) return;
            var chamber = barrel.chamber;
            if (chamber == null || !chamber.Loaded()) return;
            var round = chamber.LoadedRound();
            if (round == null || !round.fired || !round.def) return;
            int count = round.roundDef.NumProjectiles;
            if (count < 1 || count > ShotRequest.MaxProjectiles || volley.Count >= count) return;
            if (trace && count > 1) ReturnFireTrial.TracePellet(volley.Count, velocity);
            if (volley.Count == 0)
            {
                volley.First = velocity;
                if (count > 1) volley.Extra = new PelletDirection[count - 1];
            }
            else
            {
                var dir = velocity.normalized;
                volley.Extra[volley.Count - 1] = new PelletDirection(dir.x, dir.y, dir.z);
            }
            if (++volley.Count != count) return;
            int index = Array.IndexOf(firearm.GetBarrels(), barrel);
            if ((uint)index > byte.MaxValue || !items.TryGetId(firearm.itemDef, out uint gunId) ||
                !items.TryGetId(round.def, out uint roundId) || !ReadDevices(barrel.AttachedMuzzles, roll, out var mods)) return;
            LastVelocity = volley.First;
            LastCount = count;
            var p = muzzle.position;
            var q = Quaternion.LookRotation(volley.First);
            var pose = new TrackedPose(p.x, p.y, p.z, q.x, q.y, q.z, q.w);
            uint token = GunToken(firearm);
            if (token != 0 && session.RequestShot(gunId, roundId, pose, clock.ElapsedMilliseconds, mods,
                (byte)index, volley.Extra, token)) Submitted++;
        }

        private void OnRequest(ShotRequest shot)
        {
            var track = session.Tracks[shot.Player];
            bool held = session.OwnsShot(shot);
            if (held && !session.AwaitingShotDevices(shot,false,directMuzzle)) Spawn(shot);
            else if (awaitingPose.Count < 64 && (held || session.AwaitingDraw(shot,track)))
                awaitingPose.Add((track, shot, clock.ElapsedMilliseconds + 250, RangeScores.ShotGeneration, held));
        }

        private void Spawn(ShotRequest shot)
        {
            if (!targets.TryGetValue(shot.Player, out var target) || !target.Active ||
                !items.TryGetValue(shot.Weapon, out var weapon) || !items.TryGetValue(shot.Round, out var ammo) ||
                !weapon.TryGetProperty<ItemFirearmDef>(out var firearm) ||
                !ammo.TryGetProperty<ItemRoundDef>(out var round) || round.NumProjectiles != shot.Count ||
                !round.ProjectileDef || !round.ParentType || Array.IndexOf(firearm.RoundTypes, round.ParentType) < 0)
                return;

            var frame = session.Tracks[shot.Player].Latest;
            var head = frame.Head;
            var eye = new Vector3(head.X, head.Y, head.Z);
            var pose = shot.Muzzle;
            var muzzle = new Vector3(pose.X, pose.Y, pose.Z);
            var rotation = new Quaternion(pose.Qx, pose.Qy, pose.Qz, pose.Qw).normalized;
            if ((muzzle - eye).sqrMagnitude > 4f) return;
            float speed = Speed(shot, round);
            if (!(speed > 0 && speed < float.MaxValue)) return;

            // Prevent firing through the wall between a tracked player and the muzzle.
            // Neither a body nor a held item is a wall. The shot's own gun lies on this line.
            if (Physics.Linecast(eye, muzzle, Physics.DefaultRaycastLayers & ~(1 << 11 | 1 << HeldSolid.Layer),
                QueryTriggerInteraction.Ignore)) return;

            var source = Singleton<Player>.I.GetDamageSource();
            source.entity = target.Id;
            source.weaponName = DamageSourceUtility.GetWeaponName(weapon);
            var forward = rotation * Vector3.forward;
            // Validate the entire pattern before spawning any of it.
            for (int i = 0; i < shot.Count - 1; i++)
            {
                var d = shot.Additional(i);
                if (Vector3.Dot(forward, new Vector3(d.X, d.Y, d.Z)) <= 0) return;
            }
            if (Shift != null) muzzle += Shift(pose, forward, shot.Seen);
            var prefab = round.ProjectileDef.Baked();
            LastVelocity = forward * speed;
            HeldSolid.Fired(shot.Player);
            for (int i = 0; i < shot.Count; i++)
            {
                var direction = forward;
                if (i > 0)
                {
                    var d = shot.Additional(i - 1);
                    direction = new Vector3(d.X, d.Y, d.Z).normalized;
                }
                Ballistics.Instance.Spawn(prefab, direction * speed).WithPosition(muzzle).WithSource(source);
                if (trace && shot.Count > 1) ReturnFireTrial.TracePellet(i, direction * speed);
            }
            LastCount = shot.Count;
            Spawned++;
            TrialShots++;
            if (session.Sandbox)
            {
                var position = session.Tracks[shot.Player].ScoringHead(shot.TimeMilliseconds);
                RangeScores.GuestShot(new Vector3(position.X,position.Y,position.Z));
            }
            else if (session.CampaignEnabled || orderTrial) CreditPersonalShot(shot.Player,weapon);
        }

        // A shot can beat the first pose after a draw. Remove before dispatch
        // so even a failing native listener cannot replay the projectile.
        internal void ResolveShots(long now)
        {
            for (int i = awaitingPose.Count - 1; i >= 0; i--)
            {
                var entry = awaitingPose[i];
                var shot = entry.Shot;
                if (now > entry.Deadline || session.Returning ||
                    (session.Sandbox && entry.Generation != RangeScores.ShotGeneration) ||
                    !session.Tracks.TryGetValue(shot.Player, out var track) || track != entry.Track ||
                    now - track.ReceivedAt > 500 || !track.AllowsInput(shot.TimeMilliseconds,shot.HealthRevision) ||
                    unchecked((int)(track.Latest.TimeMilliseconds - shot.TimeMilliseconds)) > 250)
                {
                    awaitingPose.RemoveAt(i);
                    continue;
                }
                if (!session.OwnsShot(shot))
                {
                    if (!session.AwaitingDraw(shot,track)) awaitingPose.RemoveAt(i);
                    continue;
                }
                if (session.AwaitingShotDevices(shot,entry.Devices,directMuzzle))
                {
                    entry.Devices = true;
                    awaitingPose[i] = entry;
                    continue;
                }
                awaitingPose.RemoveAt(i);
                Spawn(shot);
            }
        }

        // One Shoot event per accepted discharge, even for a multi-pellet shell.
        // A shared gun fires natively on the host and already sends this event.
        private static void CreditPersonalShot(ulong player,ItemDef weapon)
        {
            var tracker = Singleton<EventTracker>.I;
            if (!tracker) return;
            // Native listeners inspect the FirearmBase. Borrow the catalog prefab
            // for synchronous dispatch without spawning or firing a second gun.
            ObjectHandle<GameObject> handle = null;
            try
            {
                handle = weapon.Prefab.GetHandle();
                var gun = handle.Object.GetComponentInChildren<FirearmBase>(true);
                if (gun) OrderCredit.TrackGuest(player,EventTracker.EventType.Shoot, gun);
            }
            catch (Exception error)
            {
                // The volley is already live. Never replay it on a listener failure.
                Debug.LogWarning($"[Orders] Guest shot event failed for {weapon.name}: {error.Message}");
            }
            finally { handle?.Release(); }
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
