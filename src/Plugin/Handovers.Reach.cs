using System;
using System.Collections.Generic;
using Footlong;
using Footlong.AI;
using UnityEngine;

namespace RetubedCoop
{
    // Closing a hand on something that another player's game has: a loose pack by any
    // part of it, what an enemy wears, or what the other player holds.
    internal sealed partial class Handovers
    {
        private const byte LetGo = 211, AskFrom = 212, Stripped = 213, Near = 64;
        private const float LooseReach = .1f, HeldReach = .07f, WornReach = .08f;
        internal EnemyReplication Enemies;
        internal static Side TrialGrip;
        internal static Vector3? TrialPoint;
        internal Action<ulong> TrialHurt;
        internal static Action<ulong, float> TrialHeal;
        internal int Passed { get; private set; }
        internal int Strips { get; private set; }

        private struct Fist { internal bool Closed, Asked; internal long Since; }
        private Fist leftFist, rightFist;
        // Host: who waits for an item that a guest was asked to let go of.
        private readonly List<(ulong Owner, ulong Requester, Side Hand, long At)> wishes = new List<(ulong, ulong, Side, long)>();
        private readonly List<(Interactable Item, ulong Owner, Side Hand, long At)> fallen = new List<(Interactable, ulong, Side, long)>();

        private void ReachOut(long now)
        {
            if (!wide) return;
            ReachOut(player.LeftInteractionHand, Side.Left, ref leftFist, now);
            ReachOut(player.RightInteractionHand, Side.Right, ref rightFist, now);
        }

        private void ReachOut(InteractionHand hand, Side side, ref Fist fist, long now)
        {
            bool closed = hand && (hand.GripInput || TrialGrip == side);
            if (!closed) { fist = default; return; }
            if (helping.Exists(h => h.Side == side) || rejoin.Exists(r => r.Side == side)) { fist.Closed = fist.Asked = true; return; }
            if (!fist.Closed) { fist.Closed = true; fist.Since = now; }
            // The game's own grip comes first, and so does the one for small items.
            if (fist.Asked || now - fist.Since < 60) return;
            if (now - fist.Since > 250 || hand.IsHoldingSomething || guest && shared.Busy(side)) { fist.Asked = true; return; }
            fist.Asked = Ask(TrialPoint ?? hand.HoverPosition, side, now);
        }

        private bool Ask(Vector3 point, Side side, long now)
        {
            HeldSolid held = null;
            float best = HeldReach;
            ulong wearer = 0;
            byte gear = 0;
            uint gearKind = 0;
            foreach (var solid in HeldSolid.All)
            {
                if (!solid.Shown || !solid.Shown.gameObject.activeInHierarchy) continue;
                float distance = HeldSolid.Distance(solid.Shown, point);
                if (distance >= best) continue;
                best = distance;
                held = solid;
            }
            if (held && Take(held, point, side, now)) return true;
            float worn = held ? float.MaxValue : NearGear(point, PocketReach, out wearer, out gear, out gearKind);
            if (!guest)
            {
                if (worn < float.MaxValue) { WantGear(wearer, gear, gearKind, side, now); return true; }
                if (!held) return false;
                AskToLetGo(held.Owner, held.Side, session.LocalId, side, now);
                return true;
            }
            uint loose = 0, epoch = 0;
            float away = shared.Reach(point, held ? best : LooseReach, out uint id, out uint era);
            if (away < float.MaxValue) { loose = id; epoch = era; held = null; best = away; }
            if (worn < away) { WantGear(wearer, gear, gearKind, side, now); return true; }
            float limit = held || loose != 0 ? Mathf.Min(best, WornReach) : WornReach;
            if (Enemies != null && Enemies.Worn(point, limit, out ulong enemy, out uint content))
            {
                var data = new byte[HeaderSize + 13];
                data[PoseSize] = Stripped;
                BitConverter.GetBytes(enemy).CopyTo(data, HeaderSize);
                PosePacket.Write(data, HeaderSize + 8, content);
                data[HeaderSize + 12] = (byte)side;
                receipts.Enqueue((Guid.NewGuid(), data));
                return true;
            }
            if (loose != 0) { Want(loose, epoch, side, Near); return true; }
            if (!held) return false;
            if (held.Item != 0) { Want(held.Item, held.Epoch, side, Near); return true; }
            var ask = new byte[HeaderSize + 10];
            ask[PoseSize] = AskFrom;
            BitConverter.GetBytes(held.Owner).CopyTo(ask, HeaderSize);
            ask[HeaderSize + 8] = (byte)held.Side;
            ask[HeaderSize + 9] = (byte)side;
            receipts.Enqueue((Guid.NewGuid(), ask));
            return true;
        }

        // Host: the holder's game drops the item, and it comes back like any other.
        private void AskToLetGo(ulong owner, Side from, ulong requester, Side to, long now)
        {
            if (owner == requester || from is not (Side.Left or Side.Right) || to is not (Side.Left or Side.Right) ||
                !session.Tracks.ContainsKey(owner)) return;
            wishes.RemoveAll(w => now - w.At > 4000 || w.Requester == requester && w.Hand == to);
            var data = new byte[HeaderSize + 8];
            BitConverter.GetBytes(requester).CopyTo(data, HeaderSize);
            data[PoseSize] = LetGo;
            data[PoseSize + 1] = (byte)from;
            var id = Guid.NewGuid();
            if (!session.Give(owner, id, data)) return;
            questions.Add(id, now);
            wishes.Add((owner, requester, to, now));
        }

        // Guest: somebody took this out of the hand.
        private void Release(Side side, ulong requester)
        {
            var hand = side == Side.Left ? player.LeftInteractionHand : player.RightInteractionHand;
            var held = hand ? hand.HoldingInteractable : null;
            var item = held && !held.GetComponent<MultiGrabInstance>() ? SharedItems.Primary(held) : null;
            if (!item || OnItsWay(item) || !SharedItems.Movable(item) && !SharedItems.Holds(item)) return;
            bool known = mine.TryGetValue(item, out var entry);
            if (!known && !hub || Keeps(requester) && IsOwn(item.gameObject)) return;
            shared.OpenHand(side);
            shared.OpenHand(side == Side.Left ? Side.Right : Side.Left);
            SharedItems.DropWhole(player, item);
            if (known) entry.TakenAt = Environment.TickCount;
            else loans.Rush(item);
            Debug.Log($"[Hand] Another player took {item.name}.");
        }

        // Host: an item came back because somebody else wanted it.
        internal void Pass(Interactable item, ulong owner, long now)
        {
            int at = wishes.FindIndex(w => w.Owner == owner && now - w.At <= 4000);
            if (at < 0 || !item) return;
            var (_, requester, side, _) = wishes[at];
            wishes.RemoveAt(at);
            if (((byte)side & Load) != 0 && requester == session.LocalId) { Insert(item, side); Passed++; return; }
            if (requester != session.LocalId)
            {
                if (session.Tracks.ContainsKey(requester)) Offer(item, requester, (byte)side, now);
                Passed++;
                return;
            }
            var hand = side == Side.Left ? player.LeftInteractionHand : player.RightInteractionHand;
            if (hand.IsHoldingSomething || !hand.GripInput && TrialGrip != side)
            {
                Debug.Log($"[Hand] Nobody was there to take {item.name}. holding={hand.IsHoldingSomething}");
                return;
            }
            var place = hand.HoverPosition;
            if ((item.transform.position - place).sqrMagnitude > .3f * .3f) item.Root.transform.position += place - item.transform.position;
            if (item.Rigidbody && !item.Rigidbody.isKinematic) item.Rigidbody.linearVelocity = item.Rigidbody.angularVelocity = Vector3.zero;
            Grasp(hand, item, side, now);
            Passed++;
            Debug.Log($"[Hand] Took {item.name} from player={owner}.");
        }

        private bool Reaching(ulong owner, byte[] data, long now)
        {
            byte command = data[PoseSize];
            if (HearPut(owner, data, now)) return true;
            if (command == AskFrom && data.Length == HeaderSize + 10)
            {
                ulong from = BitConverter.ToUInt64(data, HeaderSize);
                if (from != session.LocalId) AskToLetGo(from, (Side)data[HeaderSize + 8], owner, (Side)data[HeaderSize + 9], now);
                return true;
            }
            if (command == AskGear && data.Length == HeaderSize + 14)
            {
                AskForGear(BitConverter.ToUInt64(data, HeaderSize), data[HeaderSize + 8], PosePacket.Read(data, HeaderSize + 9), owner, (Side)data[HeaderSize + 13], now);
                return true;
            }
            if (command != Stripped || data.Length != HeaderSize + 13) return false;
            var side = (Side)data[HeaderSize + 12];
            var enemy = Enemies?.Find(BitConverter.ToUInt64(data, HeaderSize));
            if (!enemy || side is not (Side.Left or Side.Right) || !session.Tracks.TryGetValue(owner, out var track)) return true;
            uint content = PosePacket.Read(data, HeaderSize + 8);
            var head = new Vector3(track.Latest.Head.X, track.Latest.Head.Y, track.Latest.Head.Z);
            foreach (var worn in enemy.body.wearing.ToArray())
            {
                if (!worn || !worn.Def || !worn.Def.canPlayerSteal || !worn.itemDef.TryGetAsset(out var def) ||
                    !shared.Catalog.TryGetId(def, out uint id) || id != content) continue;
                if (!enemy.body.links[1] || (enemy.body.links[1].transform.position - head).sqrMagnitude > 3 * 3) return true;
                RaidBots.Taken(worn);
                enemy.body.RemoveWearable(worn);
                // Its own body needs a physics step before it can be packed up.
                if (worn.TryGetComponent<Interactable>(out var item)) fallen.Add((item, owner, side, now + 60));
                Strips++;
                Debug.Log($"[Hand] Player={owner} pulled {worn.name} off an enemy.");
                break;
            }
            return true;
        }

        private readonly List<(Interactable Item, ulong Owner)> arrived = new List<(Interactable, ulong)>();
        private void UpdateReach(long now)
        {
            ReachOut(now);
            UpdateGrip(now);
            foreach (var (item, owner) in arrived) Pass(item, owner, now);
            arrived.Clear();
            for (int i = fallen.Count - 1; i >= 0; i--)
            {
                var (item, owner, side, at) = fallen[i];
                if (now < at) continue;
                fallen.RemoveAt(i);
                var part = item ? SharedItems.Primary(item) : null;
                if (!part || part.Root.IsBeingHeld) continue;
                if (!shared.RegisteredItem(part)) shared.Register(part, true);
                if (shared.RegisteredItem(part)) Offer(part, owner, (byte)side, now);
            }
        }
    }
}
