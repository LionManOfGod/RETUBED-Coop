using System;
using Footlong;
using Footlong.Ballistics;
using Footlong.Content;
using Unity.Entities;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Hub trials have no campaign inventory stream. Supply a bare pistol
        // only during this request, without changing the live outfit or pose.
        internal void WithTrialBarePistol(ShotRequest shot, Action<ShotRequest> dispatch)
        {
            if (Playing || host != null || personalGear.ContainsKey(shot.Player) ||
                !looks.TryGetValue(shot.Player,out var look) || !OwnsShot(shot) ||
                tracks[shot.Player].Latest.RightGun.Token != shot.Token)
                throw new InvalidOperationException("Missing held Hub pistol for muzzle trial.");
            var slots = new PersonalItem[Appearance.Capacity+2];
            slots[Appearance.Capacity+1] = new PersonalItem {
                Sequence=look.Sequence[0], Stamp=look.EquipmentStamp, Token=shot.Token, Content=shot.Weapon,
                Snapshot=new ExtractedItem(1,null,new ExtractedItem.Weapon { Chamber=shot.Round })
            };
            personalGear.Add(shot.Player,slots);
            try
            {
                if (!OwnsShot(shot) || !AwaitingShotDevices(shot,false))
                    throw new InvalidOperationException("Missing current bare pistol evidence.");
                dispatch(shot);
            }
            finally { personalGear.Remove(shot.Player); }
        }
    }

    internal sealed partial class GuestFire
    {
        internal Action<ShotRequest> TrialDispatch => OnRequest;
        private bool TrialDevicePending => awaitingPose.Exists(entry => entry.Devices);

        internal bool TrialDeviceExpired()
        {
            // A delayed host frame can deliver both requests in one Pump,
            // before the normal end-of-pump expiry pass.
            ResolveShots(clock.ElapsedMilliseconds);
            return !TrialDevicePending;
        }

        internal void TrialSuppressorClaim(ShotRequest shot)
        {
            // Start the pending window before resolving cold catalog prefabs.
            // The transport already acknowledged the request on receipt.
            session.WithTrialBarePistol(shot,OnRequest);
            if (!TrialDevicePending) throw new InvalidOperationException("Missing device claim did not wait.");
            if (!items.TryGetValue(shot.Round,out var ammo) || !ammo.TryGetProperty<ItemRoundDef>(out var round) ||
                round.NumProjectiles != shot.Count || !(Speed(shot,round) > 0))
                throw new InvalidOperationException("Trial suppressor must be compatible with the loaded gun.");
        }
    }

    // Instrument only the disposable guard. Native damage is applied by SosigLink.
    internal sealed class TrialImpact : MonoBehaviour, IGetHit
    {
        public Entity ExpectedSource;
        public bool Hit { get; private set; }

        public void OnHit(in HitSummary hit)
        {
            if (hit.Hits.Length > 0 && hit.Source.Source.entity == ExpectedSource)
                Hit = true;
        }

        public void OnExit(in HitSummary hit) { }
    }

    internal sealed class ReturnFireTrial
    {
        private readonly bool buckshot = Environment.GetEnvironmentVariable("RETUBED_COOP_BUCKSHOT") == "1";
        private FirearmBase pistol;
        private Attachment suppressor;
        public HeldGun TrialGun { get; private set; }
        private RemoteTarget shooter;
        private long shotAt;
        private long started;
        private TrialImpact impact;
        private float integrity;
        private float mustard;
        private ulong enemyId;
        private long impactAt;
        private bool observed;
        private OrderCreditTrial orders;

        internal static void TracePellet(int index, Vector3 velocity)
        {
            Debug.Log($"[CoopTrial] Pellet {index} direction={velocity.normalized.ToString("F7")} speed={velocity.magnitude:F4}");
        }

        private PoseSession monitored;
        private Action<ShotRequest> onRequest;
        private bool invalidSent, invalidRejected;
        private bool CheckSuppressor => !buckshot && Environment.GetEnvironmentVariable("RETUBED_COOP_SUPPRESSED") != "1";
        private bool claimSeen, claimExpired;
        private long heldSince, claimAcknowledgedAt;
        private bool claimSent;

        // Wrap the normal host listener once so the temporary evidence exists
        // before validation and is gone while the deferred request times out.
        internal void ObserveRequests(PoseSession session,GuestFire fire)
        {
            monitored = session;
            session.ShotReceived -= fire.TrialDispatch;
            onRequest = shot =>
            {
                if (CheckSuppressor && shot.Modifiers[0] != 0)
                {
                    if (!invalidRejected || claimSeen) throw new InvalidOperationException("Unexpected suppressor claim.");
                    fire.TrialSuppressorClaim(shot);
                    claimSeen = true;
                    return;
                }
                if (CheckSuppressor && shot.Weapon != shot.Round)
                {
                    if (!claimSeen || !fire.TrialDeviceExpired() || fire.Spawned != 0 || !orders.NoShots)
                        throw new InvalidOperationException("Unmounted suppressor fired or failed to expire.");
                    claimExpired = true;
                    Debug.Log("[Orders] PASS unmounted suppressor expired without a projectile or credit.");
                }
                if (shot.Weapon == shot.Round && !session.OwnsShot(shot))
                    throw new InvalidOperationException("Invalid ammunition must be tested with a confirmed held gun.");
                fire.TrialDispatch(shot);
                if (shot.Weapon != shot.Round) return;
                if (invalidRejected || fire.Spawned != 0 || orders == null || !orders.NoShots)
                    throw new InvalidOperationException("Rejected ammunition produced a projectile or task credit.");
                invalidRejected = true;
                Debug.Log("[Orders] PASS rejected guest shot left projectiles and credit at zero.");
            };
            monitored.ShotReceived += onRequest;
        }

        public void Cleanup()
        {
            if (monitored != null) monitored.ShotReceived -= onRequest;
            orders?.Dispose();
            if (suppressor)
            {
                if (suppressor.Attached) suppressor.Detach(false);
                UnityEngine.Object.Destroy(suppressor.gameObject);
            }
            if (pistol) UnityEngine.Object.Destroy(pistol.gameObject);
        }

        public void PrepareHost(Sosig guard, RemoteTarget target)
        {
            shooter = target;
            orders = new OrderCreditTrial();
            guard.brain.RemoveAllBehaviors();
            // Keep the replicated weapon visible. A queued reload restores
            // RoundsLeft from _capacity even after removing AI behaviors.
            var held = guard.hands.DominantHand.Holding;
            if (!held || !held.Gun) held = guard.hands.NonDominantHand.Holding;
            if (held && held.Gun)
            {
                HarmonyLib.AccessTools.Field(typeof(SosigGun), "_capacity").SetValue(held.Gun, 0);
                HarmonyLib.AccessTools.PropertySetter(typeof(SosigGun), nameof(SosigGun.RoundsLeft))
                    .Invoke(held.Gun, new object[] { 0 });
            }
            var head = guard.body.HeadLink;
            impact = head.collider.gameObject.AddComponent<TrialImpact>();
            impact.ExpectedSource = target.Id;
            integrity = head.Integrity;
            mustard = guard.body.Mustard;
            Debug.Log($"[CoopTrial] Waiting for guest fire. Integrity={integrity}, mustard={mustard}");
        }

        public bool HostDone(Sosig guard, GuestFire fire, long elapsed)
        {
            var head = guard.body.HeadLink;
            if (!observed && fire.Spawned > 0)
            {
                observed = true;
                if (buckshot && fire.LastCount < 2) throw new InvalidOperationException("Expected buckshot.");
                Debug.Log($"[CoopTrial] Host projectile count={fire.LastCount}");
                Debug.Log($"[CoopTrial] Host projectile direction={fire.LastVelocity.normalized.ToString("F7")} speed={fire.LastVelocity.magnitude:F4} head={head.collider.bounds.center}");
            }
            if (elapsed > 12000)
                throw new TimeoutException($"Return fire incomplete. Spawned={fire.Spawned}, hit={impact.Hit}, integrity={head.Integrity}, mustard={guard.body.Mustard}");
            if (!impact.Hit || fire.Spawned != 1 ||
                (head.Integrity >= integrity && guard.body.Mustard >= mustard && !guard.Dead)) return false;
            if (impactAt == 0) impactAt = elapsed;
            if (elapsed - impactAt < 1600) return false;
            if (!shooter.Holstered || shooter.Arms.armedFirearm)
                throw new InvalidOperationException("Expected native remote aim followed by holster.");
            if (!invalidRejected) throw new InvalidOperationException("Missing rejected shot request.");
            if (CheckSuppressor && !claimExpired) throw new InvalidOperationException("Missing suppressor rejection.");
            orders.VerifyShot();
            Debug.Log($"[CoopTrial] PASS remote gun rendered and holstered, armed writes={shooter.ArmedWrites}");
            Debug.Log($"[CoopTrial] PASS guest projectile damaged host guard. Integrity={head.Integrity}, mustard={guard.body.Mustard}");
            return true;
        }

        public bool GuestDone(CombatItems items, GuestFire fire, PoseSession session, Vector3 eye, long now)
        {
            if (started == 0) started = now;
            if (now - started > 10000) throw new TimeoutException("Guest shot was not acknowledged.");
            if (shotAt != 0)
            {
                if (now - shotAt > 500) TrialGun = default;
                if (session.PendingShots > 0 || now - shotAt < 800) return false;
                if (fire.Submitted != 1 || session.AcknowledgedShots != (CheckSuppressor ? 3 : 2))
                    throw new InvalidOperationException($"Guest shot receipts={session.AcknowledgedShots}, submitted={fire.Submitted}");
                if (!session.Enemies.TryGetValue(enemyId, out var track)) return false;
                var result = track.Latest;
                if (result.HeadIntegrity >= integrity && result.Mustard >= mustard && !result.Dead) return false;
                Debug.Log($"[CoopTrial] PASS guest received guard damage. Integrity={result.HeadIntegrity}, mustard={result.Mustard}");
                Debug.Log("[CoopTrial] PASS native guest firearm event and host receipt");
                return true;
            }

            if (!pistol)
            {
                var item = items.TrialItem(buckshot ? "extref://footlong.base/CoachGun12g" : "extref://footlong.base/M1911A1");
                pistol = Items.SpawnItem(item, eye, Quaternion.identity).GetComponent<FirearmBase>();
                if (!pistol) throw new InvalidOperationException("Trial pistol unavailable.");
                if (!buckshot && Environment.GetEnvironmentVariable("RETUBED_COOP_SUPPRESSED") == "1")
                    suppressor = HandoffTrial.MountTrialSuppressor(pistol);
                return false;
            }

            // Allow the native guard to settle after its burst and use a fresh pose.
            if (now - started < 800) return false;
            EnemySnapshot enemy = null;
            foreach (var track in session.Enemies.Values)
                if (track.Latest.Shots > 0) enemy = track.Latest;
            if (enemy == null) return false;
            enemyId = enemy.Id;
            mustard = enemy.Mustard;
            integrity = enemy.HeadIntegrity;
            var head = enemy.Links[3];
            var direction = new Vector3(head.X, head.Y, head.Z) - eye;
            var barrel = pistol.GetBarrels()[buckshot ? 1 : 0];
            if (barrel.AttachedMuzzles.Length != (suppressor ? 1 : 0))
                throw new InvalidOperationException("Unexpected muzzle chain in return fire trial.");
            var ammo = items.TrialItem(buckshot ? "extref://footlong.base/Round_12GA_2_75_00Buck" : "extref://footlong.base/Round_45ACP_FMJ_M1911");
            if (!barrel.chamber.Loaded()) barrel.chamber.LoadRound(new RoundData(ammo), true);
            if (!barrel.chamber.Loaded()) throw new InvalidOperationException("Trial round failed to load.");
            var muzzle = barrel.MuzzleTransform;
            // A break-action barrel has its own jointed rigidbody. Apply the
            // same rigid transformation to both halves before firing.
            var pivot = muzzle.position;
            var destination = eye + direction.normalized * .55f;
            var turn = Quaternion.LookRotation(direction) * Quaternion.Inverse(muzzle.rotation);
            void Aim(Transform t) => t.SetPositionAndRotation(destination + turn * (t.position - pivot), turn * t.rotation);
            Aim(pistol.transform);
            if (!muzzle.IsChildOf(pistol.transform))
                Aim(muzzle.GetComponentInParent<Rigidbody>().transform);
            if (Vector3.Distance(muzzle.position, destination) > .002f || Vector3.Angle(muzzle.forward, direction) > .1f)
                throw new InvalidOperationException("Trial gun failed to align.");
            Physics.SyncTransforms();
            TrialGun = HeldGunView.Capture(items, pistol, new TrackedPose(eye.x, eye.y, eye.z, 0, 0, 0, 1), fire.GunToken(pistol));
            // Pose publication runs earlier in the frame. Let the first
            // right-hand samples reach the host before testing bad ammo.
            if (TrialGun.Token == 0) throw new InvalidOperationException("Missing trial weapon identity.");
            if (heldSince == 0) heldSince = now;
            if (now-heldSince < 200) return false;
            // Use the real held gun and muzzle with a non-ammunition catalog entry.
            // Wait for its transport receipt before firing the live volley.
            if (!invalidSent)
            {
                if (!session.RequestShot(TrialGun.Item,TrialGun.Item,TrialGun.Muzzle,now,token:TrialGun.Token))
                    throw new InvalidOperationException("Invalid-ammunition fixture was not submitted.");
                invalidSent = true;
                return false;
            }
            if (session.AcknowledgedShots == 0) return false;
            if (CheckSuppressor)
            {
                // The false request uses real ammunition and a compatible
                // Magma45 on a physically bare gun.
                if (!claimSent)
                {
                    if (!items.TryGetId(ammo,out uint cartridge) ||
                        !items.TryGetId(items.TrialItem("extref://footlong.base/Suppressor_Magma45"),out uint device) ||
                        !session.RequestShot(TrialGun.Item,cartridge,TrialGun.Muzzle,now,
                            new ShotModifiers(.5f,device),token:TrialGun.Token))
                        throw new InvalidOperationException("Failed to submit the unmounted suppressor.");
                    claimSent = true;
                    return false;
                }
                if (session.AcknowledgedShots < 2) return false;
                if (claimAcknowledgedAt == 0) claimAcknowledgedAt = now;
                if (now-claimAcknowledgedAt < 400) return false;
            }
            Debug.Log($"[CoopTrial] Guest firing {pistol.name} at {direction} from {muzzle.position}");
            pistol.Fire(barrel.chamber, barrel);
            Debug.Log($"[CoopTrial] Guest projectile count={fire.LastCount}");
            Debug.Log($"[CoopTrial] Guest projectile direction={fire.LastVelocity.normalized.ToString("F7")} speed={fire.LastVelocity.magnitude:F4} barrel={barrel.Length()} devices={barrel.AttachedMuzzles.Length}");
            if (fire.Submitted != 1) throw new InvalidOperationException("Native firing did not produce a guest shot.");
            shotAt = now;
            return false;
        }
    }
}
