using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Ballistics;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class FacilityDrones
    {
        private readonly bool fireTrial;
        private const float Range = .75f;
        private const string Pistol = "extref://footlong.base/M1911A1";
        private FirearmBase pistol;
        private Vector3 direction;
        private TrackedPose head;
        private long aimingAt, firedAt, receiptsBefore;
        private int shotsBefore;
        private TrialImpact impact;
        private float initialDamage;
        private bool damageVerified;
        internal bool FireTrialActive => fireTrial && !Verified;

        private static Vector3 Point(TrackedPose pose) => new Vector3(pose.X,pose.Y,pose.Z);

        // Run after the scripted door poses but before loot reaches begin.
        // Only present a pistol after the guest has seen ID 1 return.
        internal PoseFrame FirePose(PoseFrame frame, GuestFire fire, long now)
        {
            if (!guest || !FireTrialActive || !returnedView || trialRetired || !views.TryGetValue(1,out var view)) return frame;
            if (!pistol)
            {
                head = frame.Head;
                var eye = Point(head);
                for (int i=0; i<8; i++)
                {
                    var lane = Quaternion.Euler(-9,i*45,0)*Vector3.forward;
                    if (Physics.SphereCast(eye,.12f,lane,out _,1.6f,Physics.DefaultRaycastLayers & ~(1 << 11),
                        QueryTriggerInteraction.Ignore)) continue;
                    // The new target pose must be distinct from its reactivation pose.
                    if (Vector3.Distance(eye+lane*(.55f+Range),Point(view.Pose)) < 1f) continue;
                    direction = lane;
                    break;
                }
                if (direction == Vector3.zero) throw new InvalidOperationException("No clear drone shot lane.");
                pistol = Items.SpawnItem(items.TrialItem(Pistol),eye+direction*.4f,Quaternion.identity).GetComponent<FirearmBase>();
                if (!pistol) throw new InvalidOperationException("Missing drone trial pistol.");
                if (pistol.TryGetComponent<Rigidbody>(out var body)) body.constraints = RigidbodyConstraints.FreezeAll;
                shotsBefore = fire.Submitted;
                receiptsBefore = session.AcknowledgedShots;
                return frame;
            }

            var barrel = pistol.GetBarrels()[0];
            var muzzle = barrel.MuzzleTransform;
            var start = Point(head)+direction*.55f;
            if (firedAt == 0)
            {
                if (!barrel.chamber.Loaded())
                    barrel.chamber.LoadRound(new RoundData(items.TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911")),true);
                if (!barrel.chamber.Loaded()) throw new InvalidOperationException("Drone trial chamber is empty.");
                pistol.transform.rotation = Quaternion.LookRotation(direction)*Quaternion.Inverse(muzzle.rotation)*pistol.transform.rotation;
                pistol.transform.position += start-muzzle.position;
                Physics.SyncTransforms();
            }
            var gun = HeldGunView.Capture(items,pistol,head,fire.GunToken(pistol));
            if (gun.Token == 0) throw new InvalidOperationException("Missing drone trial weapon identity.");
            if (aimingAt == 0) aimingAt = now;
            // The host moves ID 1 onto this lane only after receiving our gun pose.
            if (firedAt == 0 && now-aimingAt >= 250 &&
                Vector3.Distance(Point(view.Pose),start+direction*Range) < .5f &&
                Vector3.Distance(view.Root.transform.position,Point(view.Pose)) < .03f)
            {
                pistol.Fire(barrel.chamber,barrel);
                firedAt = now;
                if (fire.Submitted != shotsBefore+1) throw new InvalidOperationException("Drone shot submission failed.");
            }
            return new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,frame.LeftHand,gun.Root,default,gun);
        }

        internal void PrepareFire(GuestFire fire, Dictionary<ulong,RemoteTarget> targets, long now)
        {
            if (!FireTrialActive) return;
            if (aimingAt != 0 && now-aimingAt > 5000)
                throw new TimeoutException($"Drone fire guest={guest} fired={firedAt} spawned={fire.Spawned} hit={impact?.Hit}");
            if (guest || reenabledAt == 0 || damageVerified) return;
            if (!impact)
            {
                if (session.Tracks.Count != 1) return;
                var peer = session.Tracks.Single();
                var gun = peer.Value.Latest.RightGun;
                if (gun.Token == 0 || !items.TryGetId(items.TrialItem(Pistol),out uint id) || gun.Item != id ||
                    !targets.TryGetValue(peer.Key,out var target) || !target.Active) return;
                var m = gun.Muzzle;
                var lane = new Quaternion(m.Qx,m.Qy,m.Qz,m.Qw)*Vector3.forward;
                var start = Point(m);
                var behavior = AccessTools.Field(typeof(WeenieComponent),"_destructBehavior");
                var candidates = trialUnit.GetComponentsInChildren<Collider>()
                    .Where(c => c.enabled && !c.isTrigger && c.TryGetComponent<WeenieComponent>(out var part) &&
                        (WeenieComponent.DestructionBehavior)behavior.GetValue(part) != WeenieComponent.DestructionBehavior.Detonation)
                    .OrderByDescending(c => c.bounds.size.sqrMagnitude).ToArray();
                foreach (var collider in candidates)
                {
                    var offset = collider.bounds.center-trialUnit.transform.position;
                    if (offset.magnitude >= .48f) continue;
                    trialUnit.transform.position = start+lane*Range-offset;
                    Physics.SyncTransforms();
                    if (!Physics.Raycast(start,lane,out var hit,Range+.2f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore) ||
                        hit.collider != collider) continue;
                    impact = collider.gameObject.AddComponent<TrialImpact>();
                    impact.ExpectedSource = target.Id;
                    shotsBefore = fire.Spawned;
                    initialDamage = DamageTaken();
                    aimingAt = now;
                    Debug.Log($"[Drone] Armed native hitbox {collider.name} for guest shot.");
                    return;
                }
                throw new InvalidOperationException($"No visible native drone hitbox among {candidates.Length} candidates.");
            }
            if (!impact.Hit) return;
            var source = (DamageSource)AccessTools.Field(typeof(Weenie),"lastHitSource").GetValue(trialUnit);
            float delta = DamageTaken()-initialDamage;
            if (fire.Spawned != shotsBefore+1 || source.entity != impact.ExpectedSource || !(delta > 0))
                throw new InvalidOperationException($"Drone impact attribution failed. Damage delta={delta}");
            damageVerified = true;
            Debug.Log($"[Drone] PASS host native guest projectile damaged drone 1 by {delta}.");
        }

        private float DamageTaken() => (float)AccessTools.Field(typeof(Weenie),"_damageTaken").GetValue(trialUnit);

        private bool GuestReceipt(long now)
        {
            if (firedAt == 0) throw new InvalidOperationException("Drone retired before guest shot.");
            if (session.PendingShots != 0 || now-firedAt < 250) return false;
            if (session.AcknowledgedShots != receiptsBefore+1)
                throw new InvalidOperationException("Unexpected drone shot receipt count.");
            ReleasePistol();
            Debug.Log("[Drone] PASS guest fired one native pistol shot and received host acknowledgement.");
            return true;
        }

        private void ReleasePistol()
        {
            if (pistol) UnityEngine.Object.Destroy(pistol.gameObject);
            pistol = null;
        }
    }
}
