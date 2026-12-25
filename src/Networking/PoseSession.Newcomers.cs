using System;
using System.Net;
using System.Text;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Somebody joins while the party is in a level. They ask over the Hub room, which
        // the code already let them into, and get what a returning player keeps on disk.
        // From there on they come in the way a returning player does.
        internal enum JoinAnswer : uint { None, Loading, Scope, Full, Ended, Range, Ticket, Raid }
        internal readonly struct LevelPlace
        {
            internal readonly int Biome, Floor, Seed;
            internal readonly string Level;
            internal LevelPlace(int biome, int floor, string level, int seed) { Biome = biome; Floor = floor; Level = level; Seed = seed; }
        }

        private const int AskSize = 92, AnswerSize = 108, MaxLevelName = 400;
        private readonly byte[] askPacket = new byte[AskSize];
        private readonly byte[] answerPacket = new byte[AnswerSize + MaxLevelName];
        private readonly uint baseRoom;
        private long nextAsk;
        // Host: where the party is.
        internal Func<LevelPlace?> DescribeLevel;
        internal int Newcomers { get; private set; }
        // Guest: what the host said, and when.
        internal JoinAnswer Joining { get; private set; }
        internal long JoiningAt { get; private set; }
        internal GuestTicket JoinTicket { get; private set; }
        // False when the host still holds this player's place and gear.
        internal bool JoinsFresh { get; private set; }

        private void TickAsk(long now)
        {
            if (host == null || !CampaignEnabled || CampaignSeed.HasValue || HubClosed || tracks.Count != 0 ||
                JoinTicket != null || !profiles.TryGetValue(LocalId, out var profile)) { nextAsk = 0; return; }
            // The usual way in answers at once.
            if (nextAsk == 0) nextAsk = now + 1500;
            if (now < nextAsk) return;
            nextAsk = now + 500;
            bool unknown = OwnCash != null && UploadScope == Guid.Empty;
            var cash = unknown ? null : OwnCash?.Invoke(UploadScope);
            PosePacket.WriteHeader(askPacket, session, room, 81, LocalId);
            profile.ToByteArray().CopyTo(askPacket, 32);
            routeKeys[LocalId].CopyTo(askPacket, 48);
            PosePacket.Write(askPacket, 80, unknown ? 2u : cash.HasValue ? 1u : 0u);
            PosePacket.Write(askPacket, 84, (uint)(cash?.Money ?? 0));
            PosePacket.Write(askPacket, 88, unchecked((uint)(cash?.Applied ?? 0)));
            Send(askPacket, host, AskSize);
        }

        private bool ReceiveJoin(IPEndPoint source, int length, long now) =>
            host == null ? ReceiveAsk(source, length, now) : ReceiveAnswer(length, now);

        private bool ReceiveAsk(IPEndPoint source, int length, long now)
        {
            if (!CampaignEnabled || !CampaignSeed.HasValue || profiles.Count == 0 ||
                !PosePacket.ReadHeader(incoming, length, session, baseRoom, 81, AskSize, out var asker) ||
                asker == 0 || asker == LocalId || departed.Contains(asker)) return false;
            uint own = PosePacket.Read(incoming, 80), money = PosePacket.Read(incoming, 84);
            var bytes = new byte[16];
            Array.Copy(incoming, 32, bytes, 0, 16);
            var profile = new Guid(bytes);
            if (own > 2 || money > int.MaxValue || profile == Guid.Empty) return false;
            if (Sandbox) return Reply(JoinAnswer.Range, asker, source);
            if (Returning) return Reply(JoinAnswer.Ended, asker, source);
            var place = Playing && layout != 0 && localFrame.Head.IsValid ? DescribeLevel?.Invoke() : null;
            if (place == null || Encoding.UTF8.GetByteCount(place.Value.Level) > MaxLevelName) return Reply(JoinAnswer.Loading, asker, source);

            ulong known = 0;
            foreach (var pair in profiles) if (pair.Value == profile) known = pair.Key;
            if (known == LocalId) return false;
            if (known != 0 && !SameHubKey(known)) return false;
            if (known != 0 && party.TryGetValue(known, out var seat))
            {
                // Not timed out yet, or about to show up on its own.
                if (tracks.ContainsKey(known) || !inactive.ContainsKey(known) && now < firstPoseDeadline)
                    return Reply(JoinAnswer.Loading, asker, source);
                if (!seat.Equals(source) && !AvailableRoute(source)) return false;
                if (!inactive.ContainsKey(known)) inactive[known] = Doorstep(now);
                return Reply(JoinAnswer.Ticket, asker, source, known, place.Value);
            }
            if (Raid) return Reply(JoinAnswer.Raid, asker, source);
            if (party.Count >= MaxPeers) return Reply(JoinAnswer.Full, asker, source);
            if (own == 2) return Reply(JoinAnswer.Scope, asker, source);
            if (!AvailableRoute(source) || profiles.Count >= 257 || profiles.ContainsKey(asker) || inactive.Count >= 256) return false;
            if (known != 0)
            {
                // Left behind at an exit. Its money may have changed since.
                if (departed.Count >= 256) return false;
                departed.Add(known);
                inactive.Remove(known);
                profiles.Remove(known);
                profileRoutes.Remove(known);
                routeKeys.Remove(known);
                plans.Remove(known);
            }
            var key = new byte[32];
            Array.Copy(incoming, 48, key, 0, key.Length);
            if (Array.TrueForAll(key, b => b == 0)) return false;
            JoiningCash = own == 1 ? ((int)money, unchecked((int)PosePacket.Read(incoming, 88))) : ((int, int)?)null;
            ProfileJoined?.Invoke(asker, profile);
            routeKeys.Add(asker, key);
            profiles.Add(asker, profile);
            party.Add(asker, source);
            inactive[asker] = Doorstep(now);
            Newcomers++;
            return Reply(JoinAnswer.Ticket, asker, source, asker, place.Value);
        }

        // Returning players resume from their last pose. A new one starts from the host's.
        private RemoteTrack Doorstep(long now)
        {
            var track = new RemoteTrack();
            track.Accept(new PoseFrame(1, 1, localFrame.Head, localFrame.Head, localFrame.Head), now);
            return track;
        }

        private bool Reply(JoinAnswer answer, ulong asker, IPEndPoint target, ulong player = 0, LevelPlace place = default)
        {
            Array.Clear(answerPacket, 0, answerPacket.Length);
            PosePacket.WriteHeader(answerPacket, session, baseRoom, 82, asker);
            PosePacket.Write(answerPacket, 32, (uint)answer);
            UploadScope.ToByteArray().CopyTo(answerPacket, 36);
            int length = AnswerSize;
            if (answer == JoinAnswer.Ticket)
            {
                WriteId(52, player);
                WriteId(60, LocalId);
                PosePacket.Write(answerPacket, 68, room);
                PosePacket.Write(answerPacket, 72, layout);
                PosePacket.Write(answerPacket, 76, CampaignOptions);
                PosePacket.Write(answerPacket, 80, (uint)StageNumber);
                PosePacket.Write(answerPacket, 84, unchecked((uint)CampaignSeed.Value));
                PosePacket.Write(answerPacket, 88, (uint)place.Biome);
                PosePacket.Write(answerPacket, 92, (uint)place.Floor);
                PosePacket.Write(answerPacket, 96, unchecked((uint)place.Seed));
                PosePacket.Write(answerPacket, 100, entered.Contains(player) ? 0u : 1u);
                int count = Encoding.UTF8.GetBytes(place.Level, 0, place.Level.Length, answerPacket, AnswerSize);
                PosePacket.Write(answerPacket, 104, (uint)count);
                length += count;
            }
            Send(answerPacket, target, length);
            return true;
        }

        private void WriteId(int at, ulong id)
        {
            PosePacket.Write(answerPacket, at, (uint)id);
            PosePacket.Write(answerPacket, at + 4, (uint)(id >> 32));
        }

        private bool ReceiveAnswer(int length, long now)
        {
            if (CampaignSeed.HasValue || tracks.Count != 0 || JoinTicket != null || length < AnswerSize ||
                !PosePacket.ReadHeader(incoming, length, session, room, 82, length, out var asker) || asker != LocalId) return false;
            var answer = (JoinAnswer)PosePacket.Read(incoming, 32);
            if (answer == JoinAnswer.None || answer > JoinAnswer.Raid) return false;
            var bytes = new byte[16];
            Array.Copy(incoming, 36, bytes, 0, 16);
            var scope = new Guid(bytes);
            if (scope != Guid.Empty)
            {
                if (UploadScope == Guid.Empty) { UploadScope = scope; nextAsk = now; }
                else if (UploadScope != scope) return false;
            }
            if (answer == JoinAnswer.Ticket)
            {
                uint count = PosePacket.Read(incoming, 104), fresh = PosePacket.Read(incoming, 100);
                if (count == 0 || count != length - AnswerSize || count > MaxLevelName || fresh > 1) return false;
                var ticket = new GuestTicket {
                    PrivateNetwork = network != null, Profile = profiles[LocalId], Session = new Guid(session),
                    Player = PosePacket.Read(incoming, 52) | (ulong)PosePacket.Read(incoming, 56) << 32,
                    Leader = PosePacket.Read(incoming, 60) | (ulong)PosePacket.Read(incoming, 64) << 32,
                    RouteKey = (byte[])routeKeys[LocalId].Clone(), Host = host.Address.ToString(), Port = host.Port,
                    Room = PosePacket.Read(incoming, 68), Layout = PosePacket.Read(incoming, 72),
                    Options = PosePacket.Read(incoming, 76), Build = baseRoom ^ 0x434F4F50u,
                    Stage = unchecked((int)PosePacket.Read(incoming, 80)), Seed = unchecked((int)PosePacket.Read(incoming, 84)),
                    Biome = unchecked((int)PosePacket.Read(incoming, 88)), Floor = unchecked((int)PosePacket.Read(incoming, 92)),
                    LevelSeed = unchecked((int)PosePacket.Read(incoming, 96)),
                    Level = Encoding.UTF8.GetString(incoming, AnswerSize, (int)count)
                };
                if (!ticket.Valid()) return false;
                JoinTicket = ticket;
                JoinsFresh = fresh == 1;
            }
            Joining = answer;
            JoiningAt = now;
            return true;
        }
    }
}
