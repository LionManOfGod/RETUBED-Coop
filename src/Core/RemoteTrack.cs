namespace RetubedCoop
{
    public sealed class RemoteTrack
    {
        // Requests use the sender's pose clock. Reject input from the last
        // known frame of incapacitation even if its first copy arrives late.
        private bool incapacitated;
        private uint? interruptedThrough;
        private uint? resumedAt;

        // Only sandbox boundary scoring rewinds. Authority, reach and
        // obstruction checks still use the current pose. Ten samples cover
        // the 250 ms scoring window at the normal 33 ms send interval.
        private const int ScoringWindowMs = 250;
        private readonly (uint Stamp, TrackedPose Head)[] scoring = new (uint, TrackedPose)[10];
        private int scoreNext, scoreCount;

        private void RememberHead(PoseFrame frame, long now)
        {
            if (incapacitated || RestartingGuest)
            {
                scoreCount = 0;
                return;
            }
            if (scoreCount > 0)
            {
                int gap = unchecked((int)(frame.TimeMilliseconds - Latest.TimeMilliseconds));
                // Permit head motion plus up to 8 m/s of locomotion. Never
                // interpolate across a jump, repeated timestamp or long gap.
                float limit = .08f + .008f * gap;
                if (gap <= 0 || gap > 100 || now - ReceivedAt > ScoringWindowMs ||
                    ItemLease.DistanceSquared(frame.Head, Latest.Head) > limit * limit)
                    scoreCount = 0;
            }
            scoring[scoreNext] = (frame.TimeMilliseconds, frame.Head);
            scoreNext = (scoreNext + 1) % scoring.Length;
            if (scoreCount < scoring.Length) scoreCount++;
        }

        internal (float X, float Y, float Z) ScoringHead(uint stamp)
        {
            var head = Latest.Head;
            int age = unchecked((int)(Latest.TimeMilliseconds - stamp));
            if (age > 0 && age <= ScoringWindowMs)
            {
                int index = (scoreNext + scoring.Length - 1) % scoring.Length;
                for (int i = 1; i < scoreCount; i++)
                {
                    var newer = scoring[index];
                    index = (index + scoring.Length - 1) % scoring.Length;
                    var older = scoring[index];
                    int elapsed = unchecked((int)(stamp - older.Stamp));
                    if (elapsed < 0) continue;
                    float t = elapsed / (float)unchecked(newer.Stamp - older.Stamp);
                    var a = older.Head;
                    var b = newer.Head;
                    return (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
                }
            }
            return (head.X, head.Y, head.Z);
        }

        internal bool PredatesResume(uint stamp) =>
            resumedAt.HasValue && unchecked((int)(stamp-resumedAt.Value)) < 0;

        private uint? revivedAt;
        private uint? lastHealth;

        internal void ObserveLife(HealthSnapshot health)
        {
            if (lastHealth.HasValue && unchecked((int)(health.Revision - lastHealth.Value)) <= 0) return;
            lastHealth = health.Revision;
            var phase = health.Phase;
            if (incapacitated && phase == Life.Standing) revivedAt = health.Revision;
            if (Initialized && (incapacitated || phase != Life.Standing))
                interruptedThrough = Latest.TimeMilliseconds;
            incapacitated = phase != Life.Standing;
            if (incapacitated)
            {
                scoreCount = 0;
                pendingPockets = 0;
                ClearGreeting();
            }
        }

        // A newer pose can be in flight at revival. The request itself must
        // acknowledge a standing health revision from this life.
        internal bool AllowsInput(uint stamp, uint seen) => !incapacitated &&
            (!revivedAt.HasValue || (unchecked((int)(seen - revivedAt.Value)) >= 0 &&
                unchecked((int)(lastHealth.Value - seen)) >= 0)) &&
            (!interruptedThrough.HasValue || unchecked((int)(stamp - interruptedThrough.Value)) > 0);

        internal long NextResume;
        internal uint? ResumedThrough;
        internal bool RestartingGuest;
        internal byte[] RestartReceipt;
        internal uint AcceptedRestartPose;
        internal long RestartUntil;

        // Anchor packets have no pocket list. Freeze only already stored
        // equipment until its own native mount is observed, even if occupied.
        private long pocketDeadline;
        private bool awaitingLivePose;
        private uint pendingPockets;
        // Before receiving signed health the new process can send only bare
        // anchors. Bound those retries by the original confirmation window.
        private bool WaitingForMounts(long now) => now < pocketDeadline ||
            (RestartReceipt != null && awaitingLivePose && now < RestartUntil);

        internal bool HoldRestartPocket(Side slot, long now) =>
            !incapacitated && slot >= Side.FirstPocket && slot <= Side.LastPocket &&
            WaitingForMounts(now) && (pendingPockets & (1u << (int)(slot - Side.FirstPocket))) != 0;

        private void UpdateRestartPockets(PoseFrame frame,long now)
        {
            if (RestartingGuest && Initialized)
            {
                // A second crash can follow a reordered outfit before any live
                // pose. Keep the unresolved bits for still-driven leases only.
                if (!awaitingLivePose) pendingPockets = 0;
                pocketDeadline = now + 1500;
                awaitingLivePose = true;
                for (int i=0; i<Holster.Count; i++)
                {
                    byte capacity = Latest.Slot(Side.FirstPocket + (uint)i).Capacity;
                    if (capacity != 0 && capacity != Holster.Occupied) pendingPockets |= 1u << i;
                }
            }
            // A new outfit may precede the first live pose over UDP. Only the
            // pose tells us whether the rebuilt belt still exposes each slot.
            if (pendingPockets == 0) return;
            if (HasGameplayInput(frame) || frame.LeftSlot.Capacity != 0 ||
                frame.RightSlot.Capacity != 0 || frame.Pockets != null) awaitingLivePose = false;
            if (incapacitated || !WaitingForMounts(now)) pendingPockets = 0;
            if (pendingPockets == 0 || frame.Pockets == null) return;
            for (int i=0; i<Holster.Count; i++)
                if (frame.Pockets[i].Capacity != 0) pendingPockets &= ~(1u << i);
        }

        // TrackRejoin sends only head and hands while awaiting confirmation.
        // Keep the last real sample for equipment validation if the new
        // process dies in that window. Never reuse it for input or position.
        private (PoseFrame Frame,long Time)? restartEquipment;
        internal PoseFrame EquipmentFrame => restartEquipment?.Frame ?? Latest;
        internal long EquipmentTime => restartEquipment?.Time ?? ReceivedAt;
        // Host keeps the validated bytes, before dropping any worn carriers.
        // Pending page assembly can already contain part of a newer outfit.
        internal byte[] LastOutfit;
        internal int OutfitLength;
        // A private item or one valid page can precede the full outfit.
        // Do not transfer the previous layout once a newer batch is known.
        internal uint? LatestOutfitSequence { get; private set; }
        internal void ObserveOutfit(uint sequence)
        {
            if (!LatestOutfitSequence.HasValue || unchecked((int)(sequence-LatestOutfitSequence.Value)) > 0)
                LatestOutfitSequence = sequence;
        }

        internal bool HasCurrentOutfit(Appearance look) => look.Seen[0] &&
            LatestOutfitSequence == look.Sequence[0] && EquipmentTime-look.Received[0] <= 1000;

        internal uint? MissingOutfit;
        internal uint MissingMask;
        internal void OutfitReceived(byte[] data,int length)
        {
            restartEquipment = null;
            ObserveOutfit(PosePacket.Read(data,32));
            LastOutfit ??= new byte[Appearance.MaxSnapshot];
            System.Buffer.BlockCopy(data,0,LastOutfit,0,length);
            OutfitLength = length;
        }
        internal ulong LastRotatedEnemy;
        internal uint? LastPing, LastPress;
        internal uint? LastGreeting;
        internal long GreetingAt = -400;
        internal string GreetingNpc;
        internal byte[] AssignmentReply;
        internal long AssignmentAt = -400;
        internal void ClearGreeting()
        {
            GreetingNpc = null;
            AssignmentReply = null;
        }
        // A rejected sequence is remembered without starting a cooldown.
        internal long PressedAt = -350, WithdrewAt = -400;
        internal uint? LastWithdrawal, LastScan;
        internal long ScanAt = -250;
        internal long PingAt = -WorldPing.Cooldown;
        internal readonly VoiceWindow Voice = new VoiceWindow();
        internal readonly ShotWindow Shots = new ShotWindow();
        public const int TimeoutMs = 3000;
        public PoseFrame Latest { get; private set; }
        public long ReceivedAt { get; private set; }
        public bool Initialized { get; private set; }

        public bool Expired(long now) => Initialized && now - ReceivedAt >= TimeoutMs;

        private static bool HasGameplayInput(PoseFrame frame) =>
            frame.Movement != 0 || frame.Patient != 0 || frame.LeftGrip.Id != 0 || frame.RightGrip.Id != 0 ||
            frame.LeftGun.Item != 0 || frame.RightGun.Item != 0;

        public bool Accept(PoseFrame frame, long now)
        {
            if (!frame.IsValid) return false;
            if (Initialized)
            {
                // Half-range comparison handles sequence and millisecond rollover.
                int advance = unchecked((int)(frame.Sequence - Latest.Sequence));
                int elapsed = unchecked((int)(frame.TimeMilliseconds - Latest.TimeMilliseconds));
                if (advance <= 0 || elapsed < 0 || now < ReceivedAt) return false;
            }
            // A restarted guest resumes this clock. Even an unseen request from
            // before the disconnect must not run against the restored pose.
            if (Expired(now))
            {
                resumedAt = frame.TimeMilliseconds;
                uint cutoff = unchecked(frame.TimeMilliseconds-1);
                if (!LastGreeting.HasValue || unchecked((int)(cutoff-LastGreeting.Value)) > 0)
                    LastGreeting = cutoff;
            }
            UpdateRestartPockets(frame,now);
            if (RestartingGuest && Initialized) restartEquipment ??= (Latest,ReceivedAt);
            if (restartEquipment.HasValue && ((!RestartingGuest && now >= RestartUntil) ||
                HasGameplayInput(frame)))
                restartEquipment = null;
            // All affected requests expire within 1.5 s of pose time.
            if (resumedAt.HasValue && unchecked((int)(frame.TimeMilliseconds-resumedAt.Value)) > 1500)
                resumedAt = null;
            if (!incapacitated && interruptedThrough.HasValue &&
                unchecked((int)(frame.TimeMilliseconds - interruptedThrough.Value)) > 1500)
                interruptedThrough = null;
            MissingOutfit = null;
            RememberHead(frame, now);
            Latest = frame;
            ReceivedAt = now;
            Initialized = true;
            return true;
        }
    }
}
