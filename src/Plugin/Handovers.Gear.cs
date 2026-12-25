using System;
using System.Collections.Generic;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // Taking things out of the other player's holsters and off their body.
    internal sealed partial class Handovers
    {
        private const byte GearOff = 219, AskGear = 220;
        private const float PocketReach = .05f;
        internal Dictionary<ulong, PlayerView> Views;
        internal Func<ulong, bool> Down;
        internal Func<byte, uint, List<Interactable>> TakeOff;
        internal int Undressed { get; private set; }
        // This player's own switch, which is for the Hub. In a run anybody can reach for a teammate's gear.
        private bool Robbable(ulong by) => !hub || Sharing.May(Sharing.Gear, by);

        private float NearGear(Vector3 point, float within, out ulong owner, out byte index, out uint content)
        {
            owner = 0;
            index = 0;
            content = 0;
            if (Views == null) return float.MaxValue;
            foreach (var pair in Views)
            {
                // Who is down gets helped up instead.
                // In a raid whoever is down can be robbed.
                if (pair.Key == 0 || !session.Raid && Down != null && Down(pair.Key)) continue;
                float distance = pair.Value.Gear(player, point, within, out byte at, out uint id);
                if (id == 0) continue;
                within = distance;
                owner = pair.Key;
                index = at;
                content = id;
            }
            return owner == 0 ? float.MaxValue : within;
        }

        private void WantGear(ulong owner, byte index, uint content, Side side, long now)
        {
            if (!guest) { AskForGear(owner, index, content, session.LocalId, side, now); return; }
            var data = new byte[HeaderSize + 14];
            data[PoseSize] = AskGear;
            BitConverter.GetBytes(owner).CopyTo(data, HeaderSize);
            data[HeaderSize + 8] = index;
            PosePacket.Write(data, HeaderSize + 9, content);
            data[HeaderSize + 13] = (byte)side;
            receipts.Enqueue((Guid.NewGuid(), data));
        }

        // Host: from whoever wears it to whoever reached for it.
        private void AskForGear(ulong owner, byte index, uint content, ulong requester, Side side, long now)
        {
            if (owner == requester || side is not (Side.Left or Side.Right) || !session.Raid && Down != null && Down(owner)) return;
            if (requester != session.LocalId)
            {
                if (!session.Tracks.TryGetValue(requester, out var track)) return;
                var from = session.Tracks.TryGetValue(owner, out var other) ? other.Latest.Head : PresencePlugin.Capture(player.Head);
                if (ItemLease.DistanceSquared(track.Latest.Head, from) > 3 * 3) return;
            }
            if (owner == session.LocalId)
            {
                if (!Robbable(requester)) return;
                var found = Strip(index, content);
                for (int i = 0; i < found.Count; i++)
                {
                    shared.LetGo(found[i]);
                    // Its own body needs a physics step before it can be packed up.
                    if (i == 0) fallen.Add((found[i], requester, side, now + 60));
                }
                return;
            }
            if (!session.Tracks.ContainsKey(owner)) return;
            wishes.RemoveAll(w => now - w.At > 4000 || w.Requester == requester && w.Hand == side);
            var data = new byte[HeaderSize + 13];
            BitConverter.GetBytes(requester).CopyTo(data, HeaderSize + 5);
            data[PoseSize] = GearOff;
            data[HeaderSize] = index;
            PosePacket.Write(data, HeaderSize + 1, content);
            var id = Guid.NewGuid();
            if (!session.Give(owner, id, data)) return;
            questions.Add(id, now);
            wishes.Add((owner, requester, side, now));
        }

        private List<Interactable> Strip(byte index, uint content)
        {
            var found = TakeOff?.Invoke(index, content) ?? new List<Interactable>();
            found.RemoveAll(i => !i);
            foreach (var item in found) Debug.Log($"[Hand] Another player took {item.name} off this one.");
            if (found.Count != 0) Undressed++;
            return found;
        }

        // Guest: it goes to the host at once, who passes it on.
        internal void TrialGiveGear() => GiveGear(new byte[HeaderSize + 13]);
        private void GiveGear(byte[] data)
        {
            if (!Robbable(BitConverter.ToUInt64(data, HeaderSize + 5))) return;
            foreach (var item in Strip(data[HeaderSize], PosePacket.Read(data, HeaderSize + 1)))
            {
                if (mine.TryGetValue(item, out var entry)) { entry.Declined = false; entry.TakenAt = Environment.TickCount; }
                else if (hub) loans.Rush(item);
                else if (SharedItems.Movable(item) || SharedItems.Holds(item)) { mine.Add(item, new Mine { TakenAt = Environment.TickCount }); Bring(item); }
            }
        }
    }
}
