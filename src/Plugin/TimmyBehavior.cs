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
        internal bool Walk, Crouch;
        // Follows his plan and does not start a fight by himself.
        internal bool Hold;
        internal int Scares, Sprayed;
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

        public override float PriorityTick(float deltaTime) => Scared || Hold ? Panic : Calm;

        public override void Tick(float deltaTime)
        {
            var legs = brain.Locomotor;
            if (Scared)
            {
                legs.Walking = false;
                legs.Running = true;
                if (legs.AtDestination || (brain.transform.position - hideout).sqrMagnitude < 1) hideout = Escape();
                legs.MoveTo(hideout);
                return;
            }
            legs.Running = !Walk;
            legs.Walking = Walk;
            brain.Body.SetBodyPose(Crouch ? SosigBody.EBodyPose.Crouching : SosigBody.EBodyPose.Standing);
            legs.MoveTo(Goal);
            if ((Spray ?? Look) is Vector3 at)
            {
                var way = Vector3.ProjectOnPlane(at - brain.transform.position, Vector3.up);
                if (way.sqrMagnitude > .01f) legs.FaceDirection(way.normalized, true, deltaTime * 2);
            }
        }

        public override void Update()
        {
            if (Scared || !(Spray is { } target) || TwinGuns.Busy(brain.Hands)) return;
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
