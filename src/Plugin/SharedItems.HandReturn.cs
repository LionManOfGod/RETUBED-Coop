namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        private struct ReturnHand
        {
            internal bool Closed;
            internal View Candidate;
            internal Grip Expected;
        }

        private long rebindUntil;
        private ReturnHand returnLeft, returnRight;

        // Called only when creating the facility's new guest views immediately
        // after the signed post-teleport health receipt, never on scene travel.
        internal void BeginHandReturn(long now)
        {
            if (guest && session.Playing && session.RejoinLayoutVerified &&
                session.LocalHealth?.Phase == Life.Standing && rebindUntil == 0)
                rebindUntil = now + 750;
        }

        // The ordinary new-view auto-selection would forget this grant as
        // soon as an empty hand sample arrived. Remember only its first view.
        private bool DeferReturnedGun(View view, ItemState state, long now)
        {
            if (now >= rebindUntil || state.Chamber == ChamberState.None ||
                (state.Hand != Side.Left && state.Hand != Side.Right)) return false;
            ref var pending = ref (state.Hand == Side.Left ? ref returnLeft : ref returnRight);
            if (!pending.Closed)
            {
                if (pending.Candidate != null || !view.Handle) pending.Closed = true;
                else
                {
                    pending.Candidate = view;
                    pending.Expected = new Grip(state.Id,state.Epoch);
                }
            }
            return true;
        }

        private void CheckReturnedView(ItemState state)
        {
            if (rebindUntil == 0) return;
            if (returnLeft.Expected.Id == state.Id && (state.Owner != session.LocalId ||
                state.Hand != Side.Left || state.Epoch != returnLeft.Expected.Epoch)) returnLeft.Closed = true;
            if (returnRight.Expected.Id == state.Id && (state.Owner != session.LocalId ||
                state.Hand != Side.Right || state.Epoch != returnRight.Expected.Epoch)) returnRight.Closed = true;
        }

        private void TryRebind(ref ReturnHand pending, Side side, bool pressed, bool conflict,
            ref Grip current, Grip other, long now)
        {
            if (pending.Closed) return;
            if (conflict || current.Id != 0 || session.LocalHealth?.Phase != Life.Standing ||
                !session.Playing || session.Returning)
            {
                pending.Closed = true;
                return;
            }
            var token = pending.Expected;
            if (token.Id == 0) return;
            if (other.Id == token.Id || !views.TryGetValue(token.Id,out var view) ||
                !ReferenceEquals(view,pending.Candidate) || !view.Root || !view.Handle ||
                view.State.Owner != session.LocalId || view.State.Hand != side ||
                view.State.Epoch != token.Epoch || now < view.Seen || now-view.Seen > 150)
            {
                pending.Closed = true;
                return;
            }
            if (!pressed) return;
            // Seed ordinary selection only. Request still resolves the grip,
            // calibration, trigger and contacts. The host verifies the lease.
            pending.Closed = true;
            current = token;
        }

        internal PoseFrame RequestLive(PoseFrame frame, bool gripLeft, bool gripRight,
            byte leftPressure, byte rightPressure, bool active, Side helping, long now)
        {
            if (rebindUntil != 0)
            {
                if (now < rebindUntil)
                {
                    TryRebind(ref returnLeft,Side.Left,gripLeft,!active || PoseFrame.Covers(helping,Side.Left) ||
                        waitLeft || contactLeft.Active || frame.LeftGun.Item != 0 ||
                        player.LeftInteractionHand.IsHoldingSomething,ref left,right,now);
                    TryRebind(ref returnRight,Side.Right,gripRight,!active || PoseFrame.Covers(helping,Side.Right) ||
                        waitRight || contactRight.Active || frame.RightGun.Item != 0 ||
                        player.RightInteractionHand.IsHoldingSomething,ref right,left,now);
                }
                else
                {
                    rebindUntil = 0;
                    returnLeft = returnRight = default;
                }
            }
            return Request(frame,gripLeft,gripRight,leftPressure,rightPressure,liveNow:now);
        }
    }
}
