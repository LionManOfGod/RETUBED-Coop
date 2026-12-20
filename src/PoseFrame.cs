namespace RetubedCoop
{
    // Positions in metres relative to a shared scene origin.
    public readonly struct TrackedPose
    {
        public readonly float X, Y, Z, Qx, Qy, Qz, Qw;

        public TrackedPose(float x, float y, float z, float qx, float qy, float qz, float qw)
        {
            X = x; Y = y; Z = z;
            Qx = qx; Qy = qy; Qz = qz; Qw = qw;
        }

        public bool IsValid
        {
            get
            {
                float norm = Qx * Qx + Qy * Qy + Qz * Qz + Qw * Qw;
                return norm >= 0.99f && norm <= 1.01f &&
                    System.Math.Abs(X) <= 10000f && System.Math.Abs(Y) <= 10000f &&
                    System.Math.Abs(Z) <= 10000f;
            }
        }
    }

    public readonly struct PoseFrame
    {
        public readonly uint Sequence, TimeMilliseconds;
        public readonly TrackedPose Head, LeftHand, RightHand;

        public PoseFrame(uint sequence, uint timeMilliseconds, TrackedPose head,
                         TrackedPose leftHand, TrackedPose rightHand)
        {
            Sequence = sequence;
            TimeMilliseconds = timeMilliseconds;
            Head = head; LeftHand = leftHand; RightHand = rightHand;
        }

        public bool IsValid => Head.IsValid && LeftHand.IsValid && RightHand.IsValid;
    }
}
