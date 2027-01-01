namespace RetubedCoop
{
    public sealed class RemoteTrack
    {
        // Requests use the sender's pose clock. Reject input from the last
        // known frame of incapacitation even if its first copy arrives late.
        private bool incapacitated;
        private uint? interruptedThrough;
        private uint? resumedAt;
        // Host: when this guest last heard of an enemy.
        internal readonly System.Collections.Generic.Dictionary<ulong, uint> EnemySent = new System.Collections.Generic.Dictionary<ulong, uint>();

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
                Reject(ref restartLeft,ref rejectedLeft);
                Reject(ref restartRight,ref rejectedRight);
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
        internal long AcceptedRestartAt;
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

        // Bare restart poses carry tracking only. Remember identity, never
        // trigger pressure. First live input allows one snapshot round trip.
        private Grip restartLeft, restartRight, rejectedLeft, rejectedRight;
        private long handDeadline;

        private bool HandExpired(long now) => now >= RestartUntil || !awaitingLivePose && now >= handDeadline;

        private static void Reject(ref Grip pending,ref Grip rejected)
        {
            if (pending.Id == 0) return;
            rejected = pending;
            pending = default;
        }

        // Pump can accept several poses before the physics update. A late
        // matching packet must not undo an earlier conflict or deadline.
        private void CheckHand(ref Grip pending,ref Grip rejected,Side side,PoseFrame frame,long now)
        {
            if (pending.Id == 0) return;
            if (incapacitated || RestartReceipt == null || !RestartingGuest && HandExpired(now) ||
                frame.Rescues(side) || (side == Side.Left ? frame.LeftGun : frame.RightGun).Item != 0)
            {
                Reject(ref pending,ref rejected);
                return;
            }
            var grip = side == Side.Left ? frame.LeftGrip : frame.RightGrip;
            if (grip.Id == 0) return;
            if (grip.Id == pending.Id && grip.Epoch == pending.Epoch &&
                ItemLease.DistanceSquared(side == Side.Left ? frame.LeftHand : frame.RightHand,frame.Head) <= 2.25f)
                pending = default;
            else Reject(ref pending,ref rejected);
        }

        internal bool RejectRestartHand(ItemLease lease,long now)
        {
            if (lease.Hand != Side.Left && lease.Hand != Side.Right) return false;
            var rejected = lease.Hand == Side.Left ? rejectedLeft : rejectedRight;
            if (rejected.Id == lease.Id && rejected.Epoch == lease.Epoch) return true;
            var pending = lease.Hand == Side.Left ? restartLeft : restartRight;
            return pending.Id == lease.Id && pending.Epoch == lease.Epoch && HandExpired(now);
        }

        // A previous request may have named a loose item that this player
        // never owned. A newly granted pickup starts an ordinary lease.
        internal void GrantedLooseHand(ItemLease lease)
        {
            ref var rejected = ref (lease.Hand == Side.Left ? ref rejectedLeft : ref rejectedRight);
            if (rejected.Id == lease.Id && rejected.Epoch == lease.Epoch) rejected = default;
        }

        internal bool HoldRestartHand(Side side,uint id,uint epoch,long now)
        {
            if (incapacitated || id == 0 || epoch == 0 || RestartReceipt == null ||
                now >= RestartUntil || (!awaitingLivePose && now >= handDeadline)) return false;
            var rejected = side == Side.Left ? rejectedLeft : side == Side.Right ? rejectedRight : default;
            if (rejected.Id == id && rejected.Epoch == epoch) return false;
            var previous = side == Side.Left ? restartLeft : side == Side.Right ? restartRight : default;
            return previous.Id == id && previous.Epoch == epoch;
        }

        private void UpdateRestartPockets(PoseFrame frame,long now)
        {
            if (RestartingGuest && Initialized)
            {
                // A second crash can follow a reordered outfit before any live
                // pose. Keep the unresolved bits for still-driven leases only.
                if (!awaitingLivePose) pendingPockets = 0;
                if (!awaitingLivePose || now >= RestartUntil)
                {
                    Reject(ref restartLeft,ref rejectedLeft);
                    Reject(ref restartRight,ref rejectedRight);
                    restartLeft = Latest.LeftGrip.WithTrigger(0);
                    restartRight = Latest.RightGrip.WithTrigger(0);
                }
                handDeadline = 0;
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
            if (awaitingLivePose && (HasGameplayInput(frame) || frame.LeftSlot.Capacity != 0 ||
                frame.RightSlot.Capacity != 0 || frame.Pockets != null))
            {
                awaitingLivePose = false;
                handDeadline = now + 750;
            }
            CheckHand(ref restartLeft,ref rejectedLeft,Side.Left,frame,now);
            CheckHand(ref restartRight,ref rejectedRight,Side.Right,frame,now);
            if (pendingPockets == 0) return;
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

        // A live pose cancels permission to repair an outfit. Keep the receipt
        // high-water mark if the owner parks again without publishing a look.
        internal uint? LastWearNotice;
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
        internal uint LastAlarm;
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

        // What to draw: head, hands, then root and muzzle of both guns. A little behind Latest, and even.
        private readonly Playback clock = new Playback();
        private readonly Motion motion = new Motion(7);
        internal double ShownDelay => clock.Delay;
        internal bool Show(double now, TrackedPose[] into)
        {
            if (!motion.Sample(clock.At(now), into)) return false;
            ShownHead = into[0];
            return true;
        }
        // What this computer drew last, and when that was on the other player's own clock. 0 before that.
        internal TrackedPose ShownHead { get; private set; }
        internal uint ShownAt => clock.Shown;

        private readonly TrackedPose[] then = new TrackedPose[7];
        // Host: where this player's head was at that moment of their clock.
        internal bool HeadAt(uint stamp, out TrackedPose head)
        {
            head = default;
            if (!Initialized || unchecked((int)(Latest.TimeMilliseconds - stamp)) > Rewind.Oldest || !motion.Sample(clock.Time(stamp), then)) return false;
            head = then[0];
            return true;
        }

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
            if (motion.Add(clock.Observe(frame.TimeMilliseconds, now)) is { } place)
            {
                place[0] = frame.Head;
                place[1] = frame.LeftHand;
                place[2] = frame.RightHand;
                place[3] = frame.LeftGun.Root;
                place[4] = frame.LeftGun.Muzzle;
                place[5] = frame.RightGun.Root;
                place[6] = frame.RightGun.Muzzle;
            }
            ReceivedAt = now;
            Initialized = true;
            return true;
        }
    }
}
