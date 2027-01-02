using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;

namespace RetubedCoop
{
    // Between two levels everybody stands at the scoreboard until the host goes on.
    public sealed partial class PoseSession
    {
        internal enum RestStep : uint { Wait, Count, Go }
        internal const int RestCountMs = 5000;
        private const int RestSize = 44, BoardHeader = 48, BoardPart = 1000, MaxBoardParts = 12;
        private const long HostRestSilenceMs = 20000;
        internal bool Resting { get; private set; }
        internal RestStep Rest { get; private set; }
        private long restHeard, nextRest, nextBoard, countUntil;
        private readonly byte[] restPacket = new byte[RestSize];

        // Called on every frame while this player is at the scoreboard.
        internal void KeepResting(long now)
        {
            if (Returning) { KeepFinal(now); return; }
            if (!CampaignSeed.HasValue || Playing || TravelFailed || Returning) return;
            if (!Resting) restHeard = now;
            Resting = true;
            // Nobody is late as long as people stand and talk there.
            deadline = now + 120000;
        }

        // The host's Continue button. Alone there is nobody to warn.
        internal void StartCountdown(long now)
        {
            if (host != null || Rest != RestStep.Wait) return;
            Rest = (Returning ? tracks.Count : party.Count) == 0 && !Awaited(now) ? RestStep.Go : RestStep.Count;
            if (Rest == RestStep.Go) SeeWhoWent();
            countUntil = now + RestCountMs;
            nextRest = 0;
        }

        // Host: the raid is over, and somebody who was in it to the end is still loading the scoreboard. Going on without them
        // looked as if they were in a Hub already, and then everybody went looking for everybody.
        private const int LoadsMs = 30000;
        private long finalSince;
        private bool Awaited(long now) => Raid && Returning && now - finalSince < LoadsMs && party.Keys.Any(id => finals.ContainsKey(id) && !tracks.ContainsKey(id));

        // Somebody from this raid is not at the last scoreboard: they are in a Hub already, and everybody else goes there.
        internal bool WentAhead { get; private set; }
        private void SeeWhoWent()
        {
            WentAhead = false;
            if (Raid && Returning) foreach (var id in finals.Keys) WentAhead |= !tracks.ContainsKey(id);
        }

        internal int CountdownLeft(long now) => Rest == RestStep.Count ? (int)Math.Min(RestCountMs / 1000, Math.Max(1, (countUntil - now + 999) / 1000)) : 0;
        internal bool HostGone(long now) => host != null && Resting && now - restHeard > HostRestSilenceMs;

        internal void FinishResting(long now)
        {
            if (!Resting) return;
            Resting = false;
            returnDeadline = now + 30000;
            tracks.Clear();
            looks.Clear();
            routes.Clear();
            inactive.Clear();
            repeats.Clear();
            boards.Clear();
            ownBoard = null;
            localFrame = default;
        }

        // The last scoreboard of a run. Whoever left a raid early is here before the host.
        private readonly Dictionary<ulong, IPEndPoint> finals = new Dictionary<ulong, IPEndPoint>();
        // A guest: the host is at this scoreboard too, and decides when everybody goes on.
        internal bool HostRests { get; private set; }

        private void KeepFinal(long now)
        {
            if (!Resting)
            {
                FinalCleanup();
                restHeard = finalSince = now;
                Resting = true;
            }
            returnDeadline = now + 30000;
        }

        private void FinalCleanup()
        {
            tracks.Clear();
            looks.Clear();
            routes.Clear();
            inactive.Clear();
            repeats.Clear();
            boards.Clear();
            ownBoard = null;
            localFrame = default;
        }

        private void ResetRest()
        {
            HostRests = WentAhead = false;
            Resting = false;
            Rest = RestStep.Wait;
            countUntil = nextRest = nextBoard = 0;
            boards.Clear();
            ownBoard = null;
        }

        private bool RestTraffic(int length)
        {
            if (!Resting || length < 4) return false;
            byte kind = incoming[3];
            // Stage changes clear the tracks and their friend proofs. The Friends
            // room still checks membership while everyone waits at the board.
            if (kind == FriendPacket) return length == QuestionSize || length == ProofSize;
            return kind == 1 || kind == HostPose || length == VoicePacket.Size && kind == 7 || kind >= 27 && kind <= 29 ||
                kind == Appearance.First || kind == Appearance.Last || kind >= 86 && kind <= 89 || kind == 92 || kind == LeverPacket;
        }

        private void TickRest(long now)
        {
            if (!CampaignSeed.HasValue || Playing || TravelFailed || Returning && !Resting && Rest != RestStep.Go) return;
            if (Rest == RestStep.Count && host == null && countUntil - now < 1000 && Awaited(now)) countUntil = now + 1000;
            if (Rest == RestStep.Count && now >= countUntil && host == null) { Rest = RestStep.Go; nextRest = 0; SeeWhoWent(); }
            // The host says so until everybody has arrived, also from the loading screen.
            if (host == null && (StageNumber > 0 || Returning) && now >= nextRest)
            {
                nextRest = now + 200;
                PosePacket.WriteHeader(restPacket, session, Returning ? room : hub, 91, LocalId);
                PosePacket.Write(restPacket, 32, (uint)Rest | (WentAhead ? 256u : 0));
                PosePacket.Write(restPacket, 36, Rest == RestStep.Count ? (uint)Math.Max(0, countUntil - now) : 0);
                PosePacket.Write(restPacket, 40, (uint)StageNumber);
                foreach (var member in Returning ? finals.Values : party.Values) Send(restPacket, member, RestSize);
            }
            if (!Resting || now < nextBoard || tracks.Count == 0) return;
            nextBoard = now + 1000;
            if (ownBoard != null) TellBoard(LocalId, ownBoard);
            if (host == null)
                foreach (var entry in boards)
                    if (entry.Value.Complete) TellBoard(entry.Key, entry.Value.Data);
        }

        private bool ReceiveRest(int length, long now)
        {
            if (host == null || !CampaignSeed.HasValue || Playing ||
                !PosePacket.ReadHeader(incoming, length, session, Returning ? room : hub, 91, RestSize, out ulong id) || id != leader ||
                PosePacket.Read(incoming, 40) != StageNumber) return false;
            uint step = PosePacket.Read(incoming, 32), left = PosePacket.Read(incoming, 36);
            bool ahead = (step & 256) != 0;
            step &= ~256u;
            if (step > (uint)RestStep.Go || left > RestCountMs) return false;
            restHeard = now;
            HostRests = true;
            WentAhead = ahead;
            if (step < (uint)Rest) return true;
            Rest = (RestStep)step;
            if (Rest == RestStep.Count) countUntil = now + left;
            return true;
        }

        // Somebody left from the scoreboard on their own. The others go on without them.
        private bool LeaveRest(IPEndPoint source, int length)
        {
            if (!Resting || !PosePacket.ReadHeader(incoming, length, session, room, 22, 32, out var id)) return false;
            if (host != null) { if (id != leader) return false; restHeard = long.MinValue / 2; return true; }
            if (!(Returning ? finals : party).TryGetValue(id, out var endpoint) || !endpoint.Equals(source)) return false;
            party.Remove(id);
            finals.Remove(id);
            tracks.Remove(id);
            routes.Remove(id);
            looks.Remove(id);
            boards.Remove(id);
            departed.Add(id);
            return true;
        }

        // Everybody's own scoreboard, as the texts on it.
        internal sealed class Board
        {
            internal uint Hash;
            internal byte[] Data;
            internal bool[] Have;
            internal int Missing;
            internal bool Complete => Data != null && Missing == 0;
        }
        private readonly Dictionary<ulong, Board> boards = new Dictionary<ulong, Board>();
        internal IReadOnlyDictionary<ulong, Board> Boards => boards;
        private byte[] ownBoard;

        internal void ShowBoard(byte[] text)
        {
            var packed = Pack(text);
            if (packed.Length > BoardPart * MaxBoardParts) return;
            ownBoard = packed;
        }

        internal static byte[] Pack(byte[] text)
        {
            using (var output = new MemoryStream())
            {
                using (var press = new DeflateStream(output, CompressionLevel.Optimal, true)) press.Write(text, 0, text.Length);
                return output.ToArray();
            }
        }

        internal static byte[] Unpack(byte[] packed, int most = 65536)
        {
            using (var input = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress))
            {
                var output = new byte[most];
                int read = 0, n;
                while (read < most && (n = input.Read(output, read, most - read)) > 0) read += n;
                if (read == most) throw new InvalidDataException("Oversized scoreboard.");
                Array.Resize(ref output, read);
                return output;
            }
        }

        private void TellBoard(ulong owner, byte[] data)
        {
            uint hash = 2166136261;
            foreach (byte b in data) hash = unchecked((hash ^ b) * 16777619);
            for (int at = 0, part = 0; at < data.Length; at += BoardPart, part++)
            {
                int size = Math.Min(BoardPart, data.Length - at);
                var packet = new byte[BoardHeader + size];
                PosePacket.WriteHeader(packet, session, room, 92, LocalId);
                WriteOwner(packet, owner);
                PosePacket.Write(packet, 40, hash);
                PosePacket.Write(packet, 44, (uint)part << 16 | (uint)data.Length);
                Buffer.BlockCopy(data, at, packet, BoardHeader, size);
                Tell(packet, packet.Length, owner, false);
            }
        }

        private bool ReceiveBoard(IPEndPoint source, int length)
        {
            if (length <= BoardHeader || length > BoardHeader + BoardPart ||
                !PosePacket.ReadHeader(incoming, length, session, room, 92, length, out ulong player) || !ShirtSender(source, player)) return false;
            ulong owner = ReadOwner(incoming);
            if (owner == LocalId || host == null && owner != player || !tracks.ContainsKey(owner)) return false;
            uint hash = PosePacket.Read(incoming, 40), shape = PosePacket.Read(incoming, 44);
            int total = (int)(shape & 0xffff), part = (int)(shape >> 16), parts = (total + BoardPart - 1) / BoardPart;
            if (total == 0 || parts > MaxBoardParts || part >= parts || length - BoardHeader != Math.Min(BoardPart, total - part * BoardPart)) return false;
            if (!boards.TryGetValue(owner, out var board)) boards.Add(owner, board = new Board());
            if (board.Data == null || board.Hash != hash || board.Data.Length != total)
            {
                board.Hash = hash;
                board.Data = new byte[total];
                board.Have = new bool[parts];
                board.Missing = parts;
            }
            if (board.Have[part]) return true;
            Buffer.BlockCopy(incoming, BoardHeader, board.Data, part * BoardPart, length - BoardHeader);
            board.Have[part] = true;
            board.Missing--;
            return true;
        }
    }
}
