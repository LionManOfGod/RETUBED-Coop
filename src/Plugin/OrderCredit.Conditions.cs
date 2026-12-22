using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using HarmonyLib;

namespace RetubedCoop
{
    internal sealed partial class OrderCredit
    {
        internal static byte Movement(Player player)
        {
            var c = player.CharacterController;
            if (!c) return 0;
            return (byte)(PoseFrame.MovementSample | (c.IsJumping ? 1 : 0) | (c.crouched ? 2 : 0) |
                (c.IsGrounded ? 4 : 0) | (c.IsStill ? 8 : 0) | (c.isClimbing ? 16 : 0) | (c.IsFalling ? 32 : 0));
        }

        // Only replace conditions which otherwise enumerate the host's native
        // controller or wearable slots. Leave the original objective untouched.
        private static bool ActorConditions(EventTracker.EventType __0,ref List<EventFilter> __1,
            object[] __4,ref bool __result)
        {
            if (__1 == null || __1.Count == 0) return true;
            if (__0 == EventTracker.EventType.Give && OrderDeliveries.RejectOtherDelivery(__1,__4))
            {
                __result = false;
                return false;
            }
            var actor = Actor(__0,__4);
            if (actor == null) return true;
            List<EventFilter> rest = null;
            for (int i=0;i<__1.Count;i++)
            {
                var condition = __1[i];
                if (condition == null) continue;
                if (condition.objectType != EventFilter.ObjectType.Movement &&
                    condition.objectType != EventFilter.ObjectType.ItemEquipped)
                {
                    rest?.Add(condition);
                    continue;
                }
                if (!Matches(actor,condition))
                {
                    __result = false;
                    return false;
                }
                if (rest == null) rest = __1.GetRange(0,i);
            }
            if (rest != null) __1 = rest;
            return true;
        }

        private static bool Matches(RemoteTarget actor,EventFilter filter)
        {
            if (!actor.Member.Connected) return false;
            if (filter.objectType == EventFilter.ObjectType.Movement)
            {
                byte flags = actor.OrderFrame.Movement;
                int index = (int)filter.movementType;
                if ((flags & PoseFrame.MovementSample)==0 || (uint)index>=6) return false;
                bool moving = (flags & (1<<index))!=0;
                return filter.preposition == (moving ? EventFilter.Preposition.While : EventFilter.Preposition.NotWhile);
            }
            var look = actor.OrderLook;
            if (look == null || actor.OrderTrack == null || !actor.OrderTrack.HasCurrentOutfit(look) ||
                actor.OrderTime-look.Received[0]>500 ||
                !filter.itemDef || !effects.Catalog.TryGetId(filter.itemDef,out var id)) return false;
            bool equipped = Array.IndexOf(look.Worn,id)>=0;
            return filter.preposition == (equipped ? EventFilter.Preposition.With : EventFilter.Preposition.Without);
        }

        private static readonly Func<EventTracker,EventFilter,InteractionHand,bool> NativeHand =
            AccessTools.MethodDelegate<Func<EventTracker,EventFilter,InteractionHand,bool>>(
                AccessTools.Method(typeof(EventTracker),"CheckHandForInteractable"));

        private static bool ActorHand(EventTracker tracker,EventFilter filter,InteractionHand hand,
            EventTracker.EventType kind,object[] data)
        {
            var actor = Actor(kind,data);
            if (actor == null) return NativeHand(tracker,filter,hand);
            if (!actor.Member.Connected) return false;
            bool left = hand == Singleton<Player>.I.LeftInteractionHand;
            uint content = effects.HandContent(actor,left);
            if (content==0 || !effects.Catalog.TryGetValue(content,out var item)) return false;
            return filter.itemDef ? item == filter.itemDef : tracker.ItemPropertyMatches(item,filter);
        }
    }

    internal sealed partial class SharedItems
    {
        internal uint HandContent(RemoteTarget actor,bool left)
        {
            var side = left ? Side.Left : Side.Right;
            var pose = actor.OrderFrame;
            var grip = left ? pose.LeftGrip : pose.RightGrip;
            if (grip.Id != 0)
            {
                var item = FindBody(grip.Id);
                if (!item || !bodies.TryGetValue(item,out var body) || body.Suspended ||
                    body.Lease.Owner != actor.OrderOwner || body.Lease.Epoch != grip.Epoch || body.Lease.Hand != side)
                    return 0;
                return body.Content;
            }
            var gun = left ? pose.LeftGun : pose.RightGun;
            if (gun.Item != 0) return session.VisibleGun(actor.OrderOwner,gun).Item;
            int part = left ? 1 : 2;
            var look = actor.OrderLook;
            return look != null && look.Seen[part] && actor.OrderTime-look.Received[part]<=250
                ? look.HeldItems[part-1] : 0;
        }
    }
}
