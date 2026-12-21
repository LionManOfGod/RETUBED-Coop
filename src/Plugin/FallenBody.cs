using UnityEngine;

namespace RetubedCoop
{
    // Four linked masses match the native mirror bones. Simulate only on the
    // host, sweeping against the level without pushing tracked hands or props.
    internal sealed class FallenBody
    {
        private const float Step = 1f/60, Radius = .15f, Length = .4f;
        private readonly Vector3[] p = new Vector3[4], previous = new Vector3[4];
        private readonly Vector3 right;
        private readonly int mask;
        private float accumulated;
        internal long NextSend;
        internal readonly TrackedPose[] Links = new TrackedPose[4];

        internal FallenBody(TrackedPose head, int mask)
        {
            this.mask = mask;
            var yaw = Quaternion.Euler(0, new Quaternion(head.Qx,head.Qy,head.Qz,head.Qw).eulerAngles.y, 0);
            right = yaw * Vector3.right;
            var origin = new Vector3(head.X,head.Y,head.Z);
            float height = Physics.Raycast(origin, Vector3.down, out var floor, 2.2f, mask, QueryTriggerInteraction.Ignore)
                ? Mathf.Clamp(floor.distance,.4f,1.65f) : 1.65f;
            var tilt = yaw * Quaternion.Euler(Mathf.Acos(Mathf.Clamp01((height-.3f)/1.2f))*Mathf.Rad2Deg,0,0);
            for (int i=0; i<4; i++)
            {
                p[i] = origin - Vector3.up*.12f - tilt*Vector3.up*(Length*(3-i));
                previous[i] = p[i] - yaw*Vector3.forward*(.004f*i);
            }
        }

        private void Move(int i, Vector3 delta)
        {
            float d = delta.magnitude;
            if (d < .00001f) return;
            if (Physics.SphereCast(p[i],Radius,delta/d,out var hit,d+.002f,mask,QueryTriggerInteraction.Ignore))
            {
                delta = delta/d*Mathf.Max(0,hit.distance-.002f);
                previous[i] = p[i] - Vector3.ProjectOnPlane(p[i]-previous[i],hit.normal)*.74f;
            }
            p[i] += delta;
        }

        internal void Update()
        {
            accumulated = Mathf.Min(.1f, accumulated + Time.unscaledDeltaTime);
            while (accumulated >= Step)
            {
                accumulated -= Step;
                for (int i=0; i<4; i++)
                {
                    var velocity = Vector3.ClampMagnitude((p[i]-previous[i])*.989f,.15f);
                    previous[i] = p[i];
                    Move(i,velocity + Physics.gravity*(Step*Step));
                }
                for (int pass=0; pass<5; pass++)
                    for (int i=0; i<3; i++)
                    {
                        var diff = p[i+1]-p[i];
                        var correction = (diff - diff.normalized*Length)*.5f;
                        Move(i,correction);
                        Move(i+1,-correction);
                        if (i == 0) continue;
                        var span = p[i+1]-p[i-1];
                        if (span.magnitude >= .67f) continue;
                        var bend = span.normalized*(.67f-span.magnitude)*.5f;
                        Move(i-1,-bend);
                        Move(i+1,bend);
                    }
            }
            for (int i=0; i<4; i++)
            {
                var up = (p[Mathf.Min(i+1,3)] - p[Mathf.Max(0,i-1)]).normalized;
                var forward = Vector3.Cross(right,up);
                var q = forward.sqrMagnitude > .001f ? Quaternion.LookRotation(forward,up) : Quaternion.FromToRotation(Vector3.up,up);
                Links[i] = new TrackedPose(p[i].x,p[i].y,p[i].z,q.x,q.y,q.z,q.w);
            }
        }
    }
}
