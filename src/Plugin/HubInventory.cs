using Footlong;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // A guest sees copies of the host's items, so the game cannot put one in
    // its own Hub inventory. Letting go of a shared item over the open grid
    // asks the host for it. The usual delivery then adds it to this save.
    internal sealed class HubInventory
    {
        private const float Reach = .15f;
        private const int Tries = 4;
        private const long RetryMs = 400, WaitMs = 3000;
        private static readonly System.Reflection.FieldInfo GridOf = AccessTools.Field(typeof(InVentO), "grid");

        private struct Slot
        {
            internal uint Item;
            internal bool Pressed, Over;
            internal long Until, Next;
            internal int Asked;
        }

        private readonly PoseSession session;
        private readonly SharedItems shared;
        private InVentO[] stations;
        private Slot left, right;
        internal int Refused { get; private set; }

        internal HubInventory(PoseSession session, SharedItems shared)
        {
            this.session = session;
            this.shared = shared;
        }

        internal static GridStorage Grid(InVentO station) => station ? GridOf?.GetValue(station) as GridStorage : null;

        private bool Near(Vector3 hand, Vector3 item)
        {
            stations ??= Object.FindObjectsByType<InVentO>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var station in stations)
            {
                var grid = Grid(station);
                if (!grid || !grid.isActiveAndEnabled || !grid.canPlayerAddItems) continue;
                if (grid.IsNear(hand, out float a) && a < Reach * Reach || grid.IsNear(item, out float b) && b < Reach * Reach) return true;
            }
            return false;
        }

        // Returns whether the hand should still count as gripping.
        internal bool Hold(Side side, bool pressed, TrackedPose hand, long now)
        {
            ref var slot = ref (side == Side.Left ? ref left : ref right);
            uint item = 0, epoch = 0;
            TrackedPose pose = default;
            foreach (var state in shared.States())
                if (state.Owner == session.LocalId && state.Hand == side) { item = state.Id; epoch = state.Epoch; pose = state.Pose; break; }

            if (slot.Until != 0)
            {
                bool gone = item != slot.Item;
                // The host still has the item after every answer: it cannot be stored.
                if (gone || now >= slot.Until || !session.Choosing && slot.Asked >= Tries && now >= slot.Next)
                {
                    if (!gone)
                    {
                        session.Guard.CancelItem();
                        Refused++;
                        Buzz(side, .4f);
                    }
                    slot = default;
                    return pressed;
                }
                if (!session.Choosing && now >= slot.Next && slot.Asked < Tries && session.Choose(PoseSession.Deposit, now, item, epoch))
                {
                    slot.Asked++;
                    slot.Next = now + RetryMs;
                }
                return true;
            }

            bool over = item != 0 && session.HasPage &&
                Near(new Vector3(hand.X, hand.Y, hand.Z), new Vector3(pose.X, pose.Y, pose.Z));
            if (over && !slot.Over) Buzz(side, 0);
            if (over && slot.Pressed && !pressed && slot.Item == item)
            {
                slot = new Slot { Item = item, Until = now + WaitMs };
                session.Guard.AskItem();
                return true;
            }
            slot = new Slot { Item = item, Over = over, Pressed = pressed };
            return pressed;
        }

        private static void Buzz(Side side, float seconds)
        {
            if (Singleton<Haptic>.I)
                Singleton<Haptic>.I.PlayHaptic(.1f, seconds, side == Side.Left ? Player.Handedness.Left : Player.Handedness.Right);
        }
    }
}