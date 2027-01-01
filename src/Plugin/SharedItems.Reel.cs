using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // Guest: the host has to hand an item over, which takes a trip there and back. Meanwhile its picture already
    // comes to the hand, so that a grab answers at once. The real item goes on from where the picture is.
    internal sealed partial class SharedItems
    {
        private const float ReelTime = .2f, ReelLimit = 1.2f;
        internal static int Reels { get; private set; }

        internal void Reel(uint id, Side side)
        {
            if (!guest || side is not (Side.Left or Side.Right) || !views.TryGetValue(id, out var view) || !view.Root || view.Shaded ||
                view.Box != null || view.State.Owner != 0 || view.Reel != Side.None) return;
            view.Reel = side;
            view.ReelAt = Time.unscaledTime;
            view.ReelFrom = view.Root.position;
            Reels++;
        }

        // The real item is here.
        internal Vector3? EndReel(Side side, out float took)
        {
            took = -1;
            foreach (var view in views.Values)
            {
                if (view.Reel != side || view.ReelDone || !view.Root) continue;
                took = Time.unscaledTime - view.ReelAt;
                view.ReelDone = true;
                // Until the host's word that it is gone.
                if (!view.Shaded) Shade(view.State.Id, out _);
                return view.Root.position;
            }
            return null;
        }

        private bool Reeling(View view, long now)
        {
            uint id = view.State.Id;
            var side = requested.LeftGrip.Id == id ? Side.Left : requested.RightGrip.Id == id ? Side.Right : Side.None;
            if (side == Side.None) view.ReelAsked = false;
            else if (!view.ReelAsked) { view.ReelAsked = true; Reel(id, side); }
            if (view.Reel == Side.None) return false;
            float since = Time.unscaledTime - view.ReelAt;
            bool over = since > ReelLimit || !view.ReelDone && view.State.Owner != 0;
            if (over)
            {
                if (view.ReelDone) Unshade(id);
                view.Reel = Side.None;
                view.ReelDone = false;
                view.EaseUntil = now + EaseMs;
                return false;
            }
            if (view.ReelDone) return true;
            var hand = view.Reel == Side.Left ? player.LeftInteractionHand : player.RightInteractionHand;
            view.Root.position = Vector3.Lerp(view.ReelFrom, hand.HoverPosition, Mathf.SmoothStep(0, 1, since / ReelTime));
            return true;
        }
    }
}
