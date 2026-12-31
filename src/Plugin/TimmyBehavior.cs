using Footlong;
using Footlong.AI;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    // One bot. He goes where his squad sends him. When he is scared nothing else counts.
    internal sealed class TimmyBehavior : SosigBehavior
    {
        internal const float Calm = 6, Panic = 20;
        internal Vector3 Goal;
        internal Vector3? Look, Spray;
        // Whom he shoots at while he runs away, in short bursts and badly.
        internal Vector3? Cover;
        internal float CoverSpread = 1.3f;
        // Runs backwards the whole time, not only while he shoots.
        internal bool CoverFacing;
        internal int Covered, Reloads;
        private Vector3 miss;
        private float burstAt, burstEnd, readyAt;
        private bool Bursting => Cover != null && Time.timeSinceLevelLoad < burstEnd;
        internal Vector3 Danger => from;
        internal bool Walk, Crouch;
        // Follows his plan and does not start a fight by himself.
        internal bool Hold;
        // Walks on although he thinks that he sees somebody (RaidBots.Standoff).
        internal bool Pass;
        internal int Scares, Sprayed;
        // A quick step to the side while he goes on with what he does.
        private const float StepLasts = .5f, StepFast = 4.4f;
        private Vector3 aside;
        private float asideUntil;
        private bool stands;
        private Vector3 from, hideout;
        private float scaredUntil, braveUntil, nextShot;
        // The way to a friend, away from this danger.
        internal System.Func<Vector3, Vector3?> Friend;
        internal bool Scared => Time.timeSinceLevelLoad < scaredUntil;

        internal void Scare(Vector3 danger, float seconds)
        {
            float now = Time.timeSinceLevelLoad;
            // Someone who only ever runs is no opponent. He shoots back for a while in between.
            if (now < braveUntil) return;
            scaredUntil = now + seconds;
            braveUntil = scaredUntil + 6;
            from = danger;
            hideout = Escape();
            // First his legs, then the gun.
            burstAt = Mathf.Max(burstAt, now + .4f);
            Scares++;
            brain.Speak(SosigVoice.Line.Flee);
        }

        // Away from the danger, but not everybody the same way.
        private Vector3 Escape()
        {
            if (Friend?.Invoke(from) is { } friend && NavMesh.SamplePosition(friend, out var beside, 2.5f, NavMesh.AllAreas)) return beside.position;
            Vector3 here = brain.transform.position, best = here;
            float most = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                var turn = Quaternion.Euler(0, Random.value * 360, 0) * Vector3.forward * Random.Range(5f, 12f);
                if (!NavMesh.SamplePosition(here + turn, out var spot, 2.5f, NavMesh.AllAreas)) continue;
                float worth = (spot.position - from).magnitude + Random.Range(0f, 7f);
                if (worth > most) { most = worth; best = spot.position; }
            }
            return best;
        }

        public override void Init() => Goal = brain.transform.position;

        public override float PriorityTick(float deltaTime) => Scared || Hold || Pass ? Panic : Calm;

        public override void Tick(float deltaTime)
        {
            var legs = brain.Locomotor;
            if (Scared)
            {
                legs.Walking = false;
                legs.Running = true;
                if (legs.AtDestination || (brain.transform.position - hideout).sqrMagnitude < 1) hideout = Escape();
                legs.MoveTo(hideout);
                FaceCover(legs, deltaTime);
                return;
            }
            legs.Running = !Walk;
            legs.Walking = Walk;
            brain.Body.SetBodyPose(Crouch ? SosigBody.EBodyPose.Crouching : SosigBody.EBodyPose.Standing);
            legs.MoveTo(Goal);
            if (Spray == null && Cover != null && (Bursting || CoverFacing)) FaceCover(legs, deltaTime);
            else if ((Spray ?? Look) is Vector3 at)
            {
                var way = Vector3.ProjectOnPlane(at - brain.transform.position, Vector3.up);
                if (way.sqrMagnitude > .01f) legs.FaceDirection(way.normalized, true, deltaTime * 2);
            }
        }

        private void FaceCover(SosigLocomotor legs, float deltaTime)
        {
            if (Cover == null || !Bursting && !CoverFacing) return;
            var way = Vector3.ProjectOnPlane(Cover.Value - brain.transform.position, Vector3.up);
            if (way.sqrMagnitude > .01f) legs.FaceDirection(way.normalized, true, deltaTime * 2);
        }

        // Not into a friend's back, and not into the wall beside him.
        private bool Clear(Vector3 muzzle, Vector3 target, Transform gun)
        {
            var way = target - muzzle;
            float far = way.magnitude, first = far;
            foreach (var hit in Physics.RaycastAll(muzzle, way, far, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.transform.IsChildOf(gun)) continue;
                var who = hit.collider.GetComponentInParent<Sosig>();
                if (who == brain.sosig) continue;
                if (RaidBots.Spares(brain.sosig, who)) return false;
                if (!who && !hit.rigidbody) first = Mathf.Min(first, hit.distance);
            }
            return first > Mathf.Min(8, far * .6f) && !DoorFire.Closed(muzzle, target);
        }

        // His plan does not let the game reload for him.
        private bool Loading(SosigGun gun)
        {
            float now = Time.timeSinceLevelLoad;
            if (readyAt > 0)
            {
                if (now < readyAt) return true;
                readyAt = 0;
                if (gun) { gun.Reload(); Reloads++; }
                return false;
            }
            if (!gun || gun.RoundsLeft > 0 || brain.Hands.Reloading || !(Hold || Scared || Pass)) return false;
            float takes = Mathf.Max(1, gun.reloadDuration);
            readyAt = now + takes;
            brain.Hands.DominantHand.ReloadAnim(takes, false);
            if (!gun.reloadSound.IsNull) Singleton<global::Audio>.I.PlaySound(gun.reloadSound, new SoundParams { Transform = brain.transform, OcclusionGroup = AudioOcclusionGroup.Near });
            brain.Speak(SosigVoice.Line.Reload);
            return true;
        }

        private void FireAway()
        {
            float now = Time.timeSinceLevelLoad;
            if (now >= burstAt)
            {
                burstEnd = now + Random.Range(.4f, .9f);
                burstAt = burstEnd + Random.Range(.5f, 1.3f);
                miss = Random.insideUnitSphere * CoverSpread;
            }
            if (!Bursting || !HoldingGun(brain.Hands.dominantHandSide, out var gun) || !gun || gun.RoundsLeft < 1 || brain.Hands.Reloading || !brain.Body.FullyInControl) return;
            var target = Cover.Value + miss;
            brain.Hands.AimAt(target, .3f);
            brain.Hands.DominantHand.Posture = SosigHands.Posture.HipFire;
            if (now < nextShot || Vector3.Angle(gun.Muzzle.forward, target - gun.Muzzle.position) > 25) return;
            nextShot = now + gun.fullAutoFireTime;
            if (!Clear(gun.Muzzle.position, target, gun.transform)) return;
            gun.TryToFire();
            Covered++;
        }

        internal void StepAside(Vector3 way)
        {
            aside = way;
            asideUntil = Time.timeSinceLevelLoad + StepLasts;
            // Who stands still stays where he lands.
            stands = Vector3.ProjectOnPlane(Goal - brain.transform.position, Vector3.up).sqrMagnitude < 1;
        }

        private void Aside()
        {
            float left = asideUntil - Time.timeSinceLevelLoad;
            var nav = brain.Locomotor.nav;
            if (left <= 0 || !nav || !nav.enabled || !nav.isOnNavMesh || nav.isOnOffMeshLink || !brain.Body.FullyInControl) return;
            nav.Move(aside * (StepFast * left / StepLasts * Time.deltaTime));
            if (stands) Goal = nav.nextPosition;
        }

        public override void Update()
        {
            Aside();
            if (TwinGuns.Busy(brain.Hands) || Loading(HoldingGun(brain.Hands.dominantHandSide, out var own) ? own : null)) return;
            if (Cover != null && (Scared || Spray == null)) { FireAway(); return; }
            if (Scared || !(Spray is { } target)) return;
            brain.Hands.AimAt(target, .3f);
            if (Time.timeSinceLevelLoad < nextShot || !HoldingGun(brain.Hands.dominantHandSide, out var gun) || !gun || gun.RoundsLeft < 1) return;
            var hand = brain.Hands.DominantHand;
            if (!brain.Hands.Reloading) hand.Posture = SosigHands.Posture.HipFire;
            nextShot = Time.timeSinceLevelLoad + gun.fullAutoFireTime;
            if (Vector3.Angle(gun.Muzzle.forward, target - gun.Muzzle.position) > 25) return;
            gun.TryToFire();
            Sprayed++;
        }

        public override void OnStart() { }
        public override void OnStop()
        {
            brain.Locomotor.Running = brain.Locomotor.Walking = false;
            brain.Locomotor.ClearFacingDirection();
            brain.Body.SetBodyPose(SosigBody.EBodyPose.Standing);
        }
        public override PerceptionMultiplier GetPerceptionMultiplier() => PerceptionMultiplierPresets.Combat;
        public override SosigBody.StatusSymbol GetStatusSymbol() => Scared ? SosigBody.StatusSymbol.Fleeing : SosigBody.StatusSymbol.None;
    }
}
