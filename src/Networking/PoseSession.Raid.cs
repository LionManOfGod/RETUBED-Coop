using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace RetubedCoop
{
    // A raid is one level that squads enter together and every player leaves alone.
    // The stage word says that the level is a raid and which squad its reader is in.
    public sealed partial class PoseSession
    {
        private const int RaidShift = 16, SquadShift = 17;
        public const int MaxSquads = 12;
        private const byte RaidPacket = 90;
        private const int RaidHeader = 52, RaidEntry = 12, MaxRaiders = 16;
        [Flags] internal enum RaidMark : uint { None, Hostile = 1, Extracted = 2, Dead = 4 }
        internal enum RaidSquads { Off, Together, Pairs, Alone, Matched, Against, Kept }

        // Host: how the next campaign start becomes a raid. Used up by that start.
        internal RaidSquads NextRaid { get; set; }
        public bool Raid => CampaignSeed.HasValue && !Sandbox && (RoomEligibility >> RaidShift & 1u) != 0;
        public int OwnSquad => (int)(RoomEligibility >> SquadShift & 15u);
        // The map needs a start for each squad, and guests build it before they hear who is in which.
        // A raid has no level extras, so their bits say how many.
        private static readonly int[] StartCounts = { 2, 3, 4, 5, 6, 8, 10, 12 };
        internal int RaidStarts => StartsOf(RoomEligibility);
        internal static int StartsOf(uint stage) => StartCounts[stage >> LevelExtrasShift & 7u];
        private readonly Dictionary<ulong, int> squads = new Dictionary<ulong, int>();
        private readonly Dictionary<ulong, RaidMark> marks = new Dictionary<ulong, RaidMark>();

        internal static bool ValidRaidBits(uint stage)
        {
            uint bits = stage >> RaidShift & 31u;
            if (bits == 0) return LevelExtrasOf(stage) <= 3;
            return (bits & 1u) != 0 && bits >> 1 >= 1 && bits >> 1 <= MaxSquads;
        }

        // Only the two vending flags apply in raids. Freeze them for all squads.
        internal bool RaidBlueprints;
        private const int BlueprintBits = 8 | 16;
        // Facility Shuffle leaves a raid's level alone. The word still says which trapped
        // shopkeepers somebody in the raid needs.
        internal static uint RaidStage(int squad, uint rooms = 0, int starts = 2, bool blueprints = false) => WithLevelOptions(rooms & RoomEligibilityMask, (int)LevelOptionsMask & ~(blueprints ? BlueprintBits : 0)) | 1u << RaidShift | (uint)squad << SquadShift |
            (uint)Math.Max(0, Array.FindIndex(StartCounts, c => c >= starts)) << LevelExtrasShift;

        internal int SquadOf(ulong id) => id == LocalId ? OwnSquad : squads.TryGetValue(id, out int squad) ? squad : 0;
        // Outside a raid everybody is on the same side.
        internal bool SameSquad(ulong a, ulong b) => !Raid || a == b || (SquadOf(a) != 0 && SquadOf(a) == SquadOf(b));
        internal bool Teammate(ulong id) => SameSquad(LocalId, id);
        // Somebody from another squad is or was in this raid. What is lost in it stays lost.
        internal bool RaidFoes => Raid && (squads.Count == 0 || squads.Values.Any(s => s != OwnSquad));
        internal RaidMark MarkOf(ulong id) => marks.TryGetValue(id, out var mark) ? mark : RaidMark.None;
        internal IEnumerable<ulong> Raiders => squads.Keys;

        // Host: a raid that began on another PC. The squads, the number of starts and the trapped shopkeepers stay the same,
        // because the map depends on them.
        internal Dictionary<ulong, int> KeptSquads = null;
        internal int KeptStarts = 0;
        internal uint? KeptRooms = null;

        // Every player can be a squad.
        // A trial with two players can stand for a full room: the guest is the last squad.
        internal static bool TrialTwelve = false;
        private void FormSquads()
        {
            squads.Clear();
            marks.Clear();
            released.Clear();
            raidKey = Guid.Empty;
            if (NextRaid == RaidSquads.Off) return;
            raidKey = Guid.NewGuid();
            if (NextRaid == RaidSquads.Matched)
            {
                foreach (var pair in MatchedSquads(LocalId, party.Keys, Newcoming, id => PartyOf(id).Mark)) squads[pair.Key] = pair.Value;
                return;
            }
            if (NextRaid == RaidSquads.Kept)
            {
                foreach (var id in party.Keys.Prepend(LocalId)) squads[id] = KeptSquads != null && KeptSquads.TryGetValue(id, out int kept) ? kept : 1;
                return;
            }
            KeptStarts = 0;
            int index = 0;
            foreach (var id in party.Keys.OrderBy(k => k).Prepend(LocalId))
            {
                // The server's host fights for nobody and takes no place.
                if (IsServer(id)) { squads[id] = 1; continue; }
                squads[id] = NextRaid == RaidSquads.Together ? 1 : NextRaid == RaidSquads.Against ? (index == 0 ? 1 : 2) : (NextRaid == RaidSquads.Pairs ? index / 2 : index) % MaxSquads + 1;
                if (TrialTwelve && index > 0) squads[id] = MaxSquads;
                index++;
            }
        }

        private uint StageFor(ulong id) => squads.Count != 0 && (RoomEligibility >> RaidShift & 1u) != 0 ?
            RaidStage(squads.TryGetValue(id, out int squad) ? squad : 1, RoomEligibility, Math.Max(KeptStarts, squads.Values.Max()), (LevelOptions & BlueprintBits) == 0) : RoomEligibility;

        // What the host tells everybody several times a second.
        internal Func<ulong, ulong, bool> RaidHostile;
        internal (uint State, uint Remaining, uint Section) ExitAlarm { get; private set; }
        private readonly byte[] raidBuffer = new byte[RaidHeader + RaidEntry * MaxRaiders];
        private uint raidSequence;
        private bool receivedRaid;
        private long nextRaidState;

        internal void SetExitAlarm(uint state, uint remaining, uint section) { if (host == null) ExitAlarm = (state, remaining, section); }

        private void TickRaid(long now)
        {
            if (host != null || !Raid || !Playing) return;
            RepeatReleases(now);
            if (now < nextRaidState) return;
            nextRaidState = now + 200;
            var all = squads.Take(MaxRaiders).ToArray();
            foreach (var route in routes)
            {
                PosePacket.WriteHeader(raidBuffer, session, room, RaidPacket, LocalId);
                PosePacket.Write(raidBuffer, 32, ++raidSequence);
                PosePacket.Write(raidBuffer, 36, ExitAlarm.State);
                PosePacket.Write(raidBuffer, 40, ExitAlarm.Remaining);
                PosePacket.Write(raidBuffer, 44, ExitAlarm.Section);
                PosePacket.Write(raidBuffer, 48, (uint)all.Length);
                for (int i = 0; i < all.Length; i++)
                {
                    int at = RaidHeader + i * RaidEntry;
                    ulong id = all[i].Key;
                    var mark = MarkOf(id) | (RaidHostile?.Invoke(route.Key, id) == true ? RaidMark.Hostile : RaidMark.None);
                    PosePacket.Write(raidBuffer, at, (uint)id);
                    PosePacket.Write(raidBuffer, at + 4, (uint)(id >> 32));
                    PosePacket.Write(raidBuffer, at + 8, (uint)all[i].Value | (uint)mark << 8);
                }
                Send(raidBuffer, route.Value, RaidHeader + RaidEntry * all.Length);
            }
        }

        private bool ReceiveRaid(int length)
        {
            if (host == null || !Raid || !Playing || length < RaidHeader || length > raidBuffer.Length ||
                !PosePacket.ReadHeader(incoming, length, session, room, RaidPacket, length, out var sender) || sender != leader) return false;
            uint sequence = PosePacket.Read(incoming, 32), count = PosePacket.Read(incoming, 48), state = PosePacket.Read(incoming, 36);
            if (count > MaxRaiders || length != RaidHeader + RaidEntry * count || state > 2 ||
                receivedRaid && unchecked((int)(sequence - raidSequence)) <= 0) return false;
            for (int i = 0; i < count; i++)
            {
                uint word = PosePacket.Read(incoming, RaidHeader + i * RaidEntry + 8);
                if ((word & 255u) == 0 || (word & 255u) > MaxSquads || word >> 8 > 7) return false;
            }
            receivedRaid = true;
            raidSequence = sequence;
            ExitAlarm = (state, PosePacket.Read(incoming, 40), PosePacket.Read(incoming, 44));
            squads.Clear();
            marks.Clear();
            for (int i = 0; i < count; i++)
            {
                int at = RaidHeader + i * RaidEntry;
                ulong id = PosePacket.Read(incoming, at) | (ulong)PosePacket.Read(incoming, at + 4) << 32;
                uint word = PosePacket.Read(incoming, at + 8);
                squads[id] = (int)(word & 255u);
                marks[id] = (RaidMark)(word >> 8);
                // Nobody waits for the body of a player who got out.
                if ((marks[id] & RaidMark.Extracted) != 0 && id != leader && id != LocalId) Forget(id);
            }
            return true;
        }

        private void Forget(ulong id)
        {
            tracks.Remove(id);
            inactive.Remove(id);
            looks.Remove(id);
            healthStates.Remove(id);
            Bodies.Remove(id);
            pings.Remove(id);
        }

        // Players leave one at a time. Everybody gets the same key, so whoever is out first
        // finds the Hub that the host reopens after the last one.
        private Guid raidKey;
        private sealed class Release { internal IPEndPoint To; internal bool Extracted; internal long Next, Until; }
        private readonly Dictionary<ulong, Release> released = new Dictionary<ulong, Release>();
        private readonly byte[] releasePacket = new byte[TravelSize];
        // Host: this player pulled an exit.
        internal event Action<ulong> RaiderLeft;
        internal bool Released(ulong id) => released.ContainsKey(id);
        // Somebody has not heard yet that they are out.
        internal bool ReleasesPending(long now) => released.Values.Any(r => now < r.Until);
        // Those who still play or whose body still stands somewhere.
        internal IEnumerable<ulong> StillInRaid => party.Keys;

        internal bool ReleaseRaider(ulong id, bool extracted, long now, bool tell = true)
        {
            if (host != null || !Raid || !Playing || id == LocalId || !party.TryGetValue(id, out var endpoint)) return false;
            TellTally(id);
            marks[id] = extracted ? RaidMark.Extracted : RaidMark.Dead;
            released[id] = new Release { To = routes.TryGetValue(id, out var route) ? route : endpoint, Extracted = extracted, Until = tell ? now + 15000 : 0 };
            RecallPlayer(id);
            recalls.Remove(id);
            pendingPersonal.Remove(id);
            repairs.Remove(id);
            Delist(id);
            pings.Remove(id);
            party.Remove(id);
            entered.Remove(id);
            layouts.Remove(id);
            if (extracted)
            {
                // Everything they carried went with them.
                personalGear.Remove(id);
                Forget(id);
            }
            else
            {
                // The body stays and what it wore falls beside it.
                if (tracks.TryGetValue(id, out var track)) { track.ClearGreeting(); track.RestartReceipt = null; inactive[id] = track; }
                tracks.Remove(id);
                healthStates.Remove(id);
            }
            routes.Remove(id);
            RepeatReleases(now);
            return true;
        }

        private void RepeatReleases(long now)
        {
            foreach (var pair in released)
            {
                var release = pair.Value;
                if (now >= release.Until || now < release.Next) continue;
                release.Next = now + 200;
                PosePacket.WriteHeader(releasePacket, session, room, release.Extracted ? (byte)26 : (byte)23, LocalId);
                raidKey.ToByteArray().CopyTo(releasePacket, 32);
                Send(releasePacket, release.To, TravelSize);
            }
        }

        private bool ConfirmRelease(ulong id, IPEndPoint source, Guid key)
        {
            if (raidKey == Guid.Empty || key != raidKey || !released.TryGetValue(id, out var release) || !release.To.Equals(source)) return false;
            release.Until = 0;
            return true;
        }

        // A body without a player keeps its gear for as long as it lives.
        private bool KeepsWear(ulong id) => Raid && (MarkOf(id) & RaidMark.Dead) == 0;
        private long WearGrace(ulong id) => Raid ? 0 : EquipmentGraceMs;

        internal void MarkOwn(RaidMark mark) { if (host == null && Raid) marks[LocalId] = mark; }
        internal bool EndRaid(long now, bool extracted) => Raid && EndRun(now, extracted);
    }
}
