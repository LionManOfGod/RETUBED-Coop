using Footlong;
using Footlong.FirearmModules;
using UnityEngine;

namespace RetubedCoop
{
    // The native spring closes the action when this temporary forward stop is removed.
    internal sealed class SharedSlide : CyclicBolt.CyclicEvent
    {
        internal static GrabPoint[] Handles(SelfLoadingFirearm gun)
        {
            var points = new System.Collections.Generic.List<GrabPoint>();
            foreach (var handle in gun.GetComponentsInChildren<CyclicBoltHandle>(true))
            {
                if (!(HarmonyLib.AccessTools.Field(typeof(CyclicBoltHandle), "grabPoints")?.GetValue(handle)
                    is CyclicBoltHandle.BoltHandleGrabPoint[] entries)) continue;
                foreach (var entry in entries)
                    if (entry != null && entry.GrabPoint && entry.GrabPoint.mainPose)
                        points.Add(entry.GrabPoint);
            }
            return points.ToArray();
        }

        private CyclicBolt bolt;
        private float limit, start;
        private Vector3 grab;
        private bool ready;
        public override float BoltPositionNrm() => limit;
        public override Directionality DirectionalityCheckType() => Directionality.Forwards;
        public override PositionCheck PositionCheckType() => PositionCheck.LessThanOrEqual;
        public override bool BlockBolt(FirearmBase firearm, CyclicBolt b, float position, float velocity) => true;
        public override bool CanPlayBoltHitSound() => false;

        public void Release()
        {
            bolt?.DeregisterCyclicEvent(this);
            bolt = null;
            ready = false;
        }

        public bool Pull(SelfLoadingFirearm gun, bool squeeze, bool valid, Vector3 local)
        {
            if (!valid || !squeeze)
            {
                Release();
                ready = valid && !squeeze;
                return false;
            }
            if (bolt == null)
            {
                if (!ready) return false;
                ready = false;
                var b = gun.GetCyclicBolt(0);
                if (b == null || gun.GetCyclicBolt(1) != null || !b.HasMainSpring ||
                    !(b.CycleLengthMeters > .001f) || !b.AnimTransform.Transform) return false;
                var anchor = gun.transform.InverseTransformPoint(b.AnimTransform.Transform.position);
                if ((local-anchor).sqrMagnitude > .16f*.16f) return false;
                bolt = b;
                grab = local;
                start = b.PosNrm;
            }
            var delta = grab-local;
            if (delta.sqrMagnitude > .32f*.32f || delta.x*delta.x+delta.y*delta.y > .12f*.12f)
            {
                Release();
                return false;
            }
            bolt.DeregisterCyclicEvent(this);
            var pull = Mathf.Clamp01(start + delta.z / bolt.CycleLengthMeters);
            if (pull > bolt.PosNrm)
                bolt.MoveBoltTo(pull, Mathf.Max(.005f,Time.unscaledDeltaTime));
            limit = Mathf.Min(pull, bolt.PosNrm);
            bolt.RegisterCyclicEvent(this);
            return true;
        }
    }
}
