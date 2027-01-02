using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace RetubedCoop
{
    // SecureLink keeps outsiders out. The host binds each stream to its first endpoint.
    public sealed partial class PoseSession : IDisposable
    {
        public const int MaxPeers = 11;
        private IDatagramLink socket;
        private readonly IPEndPoint host;
        private readonly PrivateRoom network;
        private readonly byte[] session;
        private uint room;
        private readonly SecureLink link;
        private readonly byte[] sealedOut = new byte[1233 + SecureLink.Overhead], sealedIn = new byte[1233 + SecureLink.Overhead];
        private readonly byte[] incoming = new byte[Math.Max(ExtractedItem.Maximum + RetainedTag, Appearance.MaxSize) + 1];
        private readonly byte[] itemBuffer = new byte[ItemState.MaxSize];
        public event Action<ItemState, long> ItemReceived;
        internal event Action<ulong> SharedGraceExpired;
        private readonly byte[] enemyBuffer = new byte[EnemySnapshot.Size];
        private readonly Dictionary<ulong, EnemyTrack> enemies = new Dictionary<ulong, EnemyTrack>();
        private EnemySnapshot scratch = new EnemySnapshot();
        public IReadOnlyDictionary<ulong, EnemyTrack> Enemies => enemies;
        private readonly byte[] healthBuffer = new byte[HealthSnapshot.Size];
        private readonly Dictionary<ulong, HealthSnapshot> healthStates = new Dictionary<ulong, HealthSnapshot>();
        public IReadOnlyDictionary<ulong, HealthSnapshot> HealthStates => healthStates;
        public HealthSnapshot? LocalHealth { get; private set; }
        // Type 62 appends one byte to a host pose. Relayed guest poses always
        // remain type 1, so they cannot impersonate a settings update.
        private const byte HostPose = 62;
        private readonly byte[] outgoing = new byte[PosePacket.Maximum + 1];
        internal byte? Difficulty { get; private set; }
        private static bool ValidDifficulty(byte value) =>
            value < 64 && (value & 3) < 3 && ((value >> 2) & 3) < 3 && (value >> 4) < 3;

        internal void SetDifficulty(byte value)
        {
            if (host == null && ValidDifficulty(value)) Difficulty = value;
        }
        private readonly Dictionary<ulong, RemoteTrack> tracks = new Dictionary<ulong, RemoteTrack>();
        private readonly Dictionary<ulong, IPEndPoint> routes = new Dictionary<ulong, IPEndPoint>();
        private readonly List<ulong> expired = new List<ulong>(MaxPeers);
        private readonly Dictionary<ulong, RemoteTrack> inactive = new Dictionary<ulong, RemoteTrack>();
        private readonly byte[] shotBuffer = new byte[ShotRequest.Maximum];
        private readonly byte[] receipt = new byte[ShotRequest.AckSize];
        private readonly List<PendingShot> pending = new List<PendingShot>(32);
        private uint shotSequence;
        public int PendingShots => pending.Count;
        public long AcknowledgedShots { get; private set; }
        public event Action<ShotRequest> ShotReceived;

        private struct PendingShot
        {
            public ShotRequest Request;
            public long Started;
            public long LastSent;
        }

        public ulong LocalId { get; private set; }
        public IPEndPoint LocalEndpoint => socket.Local;
        public IReadOnlyDictionary<ulong, RemoteTrack> Tracks => tracks;
        public long Accepted { get; private set; }
        public long Rejected { get; private set; }
        public long Dropped { get; private set; }

        public PoseSession(Guid sessionId, uint room, IPEndPoint bind, IPEndPoint host = null)
            : this(sessionId, room, bind, host, null) { }

        internal PoseSession(Guid sessionId, uint room, IPEndPoint bind, IPEndPoint host, PrivateRoom network, IDatagramLink carrier = null)
        {
            this.network = network;
            if (network != null && (!network.Bind.Equals(bind.Address) || (host != null && !network.Allows(host.Address))))
                throw new ArgumentException("Unknown private gameplay endpoint.");
            if (sessionId == Guid.Empty) throw new ArgumentException("A fresh session ID is required.");
            this.host = host;
            this.room = baseRoom = room;
            session = sessionId.ToByteArray();
            link = new SecureLink(session);
            LocalId = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0);
            socket = RoughLink.Wrap(carrier ?? new UdpLink(bind));
        }

        public void Publish(PoseFrame frame)
        {
            if (probe != null) return;
            var pose = new PosePacket(LocalId, frame);
            if (!pose.Encode(outgoing, session, room)) return;
            localFrame = frame;
            if (host == null && ownPast.Add(frame.TimeMilliseconds) is { } own) own[0] = frame.Head;
            if (host != null) Send(outgoing, host, pose.Length);
            else
            {
                int length = pose.Length;
                if (Difficulty.HasValue)
                {
                    outgoing[3] = HostPose;
                    outgoing[length++] = Difficulty.Value;
                }
                Broadcast(outgoing, LocalId, length);
            }
        }

        public bool RequestShot(uint weapon, uint round, TrackedPose muzzle, long now, ShotModifiers modifiers = default,
            byte barrel = 0, PelletDirection[] additional = null, uint token = 0)
        {
            if (host == null || pending.Count >= 32) return false;
            var shot = new ShotRequest(LocalId, unchecked(++shotSequence), PacketTime(now), weapon, round, muzzle, modifiers, barrel, additional, token,
                LocalHealth?.Revision ?? 0, Sandbox ? SandboxGeneration : 0u, EnemyClock.Shown, Aimed(muzzle, out uint at), at);
            if (!shot.Valid) return false;
            pending.Add(new PendingShot { Request = shot, Started = now, LastSent = now });
            SendShot(shot);
            return true;
        }

        // The body on the screen closes a gap at 70 per second.
        internal const uint Glide = 1000 / 70;
        private readonly TrackedPose[] outline = new TrackedPose[4];
        private readonly Motion ownPast = new Motion(1);
        private readonly TrackedPose[] ownThen = new TrackedPose[1];

        // Who stands in the line of fire on this screen.
        private ulong Aimed(TrackedPose muzzle, out uint at)
        {
            ulong aimed = 0;
            at = 0;
            float near = float.PositiveInfinity;
            var (x, y, z) = Forward(muzzle);
            foreach (var pair in tracks)
            {
                if (pair.Value.ShownAt == 0 || float.IsInfinity(Rewind.MissPlayer(muzzle, x, y, z, pair.Value.ShownHead, outline, out float along)) || along >= near) continue;
                near = along;
                aimed = pair.Key;
                // The body glides after its place and is this much later than the clock says.
                at = unchecked(pair.Value.ShownAt - Glide);
            }
            return aimed;
        }

        internal static (float X, float Y, float Z) Forward(TrackedPose p)
        {
            float size = p.Qx * p.Qx + p.Qy * p.Qy + p.Qz * p.Qz + p.Qw * p.Qw;
            return (2 * (p.Qx * p.Qz + p.Qw * p.Qy) / size, 2 * (p.Qy * p.Qz - p.Qw * p.Qx) / size, 1 - 2 * (p.Qx * p.Qx + p.Qy * p.Qy) / size);
        }

        // Host: how far to move a guest's shot, because the player it was aimed at has moved on since.
        // The guest saw them later than the host did, and later still if both are guests.
        internal bool AimedThen(ShotRequest shot, out TrackedPose then, out int age)
        {
            then = default;
            age = 0;
            uint latest = shot.Aimed == LocalId ? localFrame.TimeMilliseconds : tracks.TryGetValue(shot.Aimed, out var track) && shot.Aimed != shot.Player ? track.Latest.TimeMilliseconds : 0;
            if (latest == 0) return false;
            uint at = shot.AimedAt(latest);
            age = unchecked((int)(latest - at));
            if (age > Rewind.Oldest) return false;
            if (shot.Aimed != LocalId) return tracks[shot.Aimed].HeadAt(at, out then);
            if (!ownPast.Sample(at, ownThen)) return false;
            then = ownThen[0];
            return true;
        }

        internal (float X, float Y, float Z) AimShift(ShotRequest shot, TrackedPose headNow, out float along)
        {
            along = float.PositiveInfinity;
            TrackedPose then;
            if (shot.Aimed == LocalId)
            {
                uint at = shot.AimedAt(localFrame.TimeMilliseconds);
                if (unchecked((int)(localFrame.TimeMilliseconds - at)) > Rewind.Oldest || !ownPast.Sample(at, ownThen)) return default;
                then = ownThen[0];
            }
            else if (shot.Aimed == shot.Player || !tracks.TryGetValue(shot.Aimed, out var track) || !track.HeadAt(shot.AimedAt(track.Latest.TimeMilliseconds), out then)) return default;
            var (x, y, z) = Forward(shot.Muzzle);
            if (float.IsInfinity(Rewind.MissPlayer(shot.Muzzle, x, y, z, then, outline, out float far))) return default;
            along = far;
            return Rewind.Shift(then, headNow, x, y, z);
        }

        private void SendShot(ShotRequest shot)
        {
            shot.Encode(shotBuffer, session, room);
            Send(shotBuffer, host, shot.Length);
        }

        private void RetryShots(long now)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var entry = pending[i];
                if (now - entry.Started >= 750)
                {
                    pending.RemoveAt(i);
                    Dropped++;
                }
                else if (now - entry.LastSent >= 75)
                {
                    SendShot(entry.Request);
                    entry.LastSent = now;
                    pending[i] = entry;
                }
            }
        }

        private bool ReceiveShot(IPEndPoint source, int length, long now)
        {
            if (!ShotRequest.TryDecode(incoming, length, session, room, out var shot) ||
                !routes.TryGetValue(shot.Player, out var route) || !route.Equals(source)) return false;
            var track = tracks[shot.Player];
            // The restarted pose clock can still be inside the shot reorder
            // window. An unseen old shot must neither fire a transferred gun
            // nor acknowledge the new process's first use of that sequence.
            if (now - track.ReceivedAt > 500 || track.PredatesResume(shot.TimeMilliseconds)) return false;

            // Acknowledge receipt, including duplicates after a lost acknowledgement.
            PosePacket.WriteHeader(receipt, session, room, 5, shot.Player);
            PosePacket.Write(receipt, 32, shot.Sequence);
            Send(receipt, route, ShotRequest.AckSize);
            if (shot.Generation != (Sandbox ? SandboxGeneration : 0u)) return false;
            if (!track.Shots.Admit(shot, track.Latest, now)) return false;
            ShotReceived?.Invoke(shot);
            return true;
        }

        private bool ReceiveReceipt(int length)
        {
            if (!PosePacket.ReadHeader(incoming, length, session, room, 5, ShotRequest.AckSize,
                out ulong player) || player != LocalId) return false;
            uint sequence = PosePacket.Read(incoming, 32);
            for (int i = 0; i < pending.Count; i++)
            {
                if (pending[i].Request.Sequence != sequence) continue;
                pending.RemoveAt(i);
                AcknowledgedShots++;
                return true;
            }
            return false;
        }

        private void ApplyLocalHealth(HealthSnapshot health)
        {
            LocalHealth = health;
            if (health.Phase == Life.Standing) return;
            // Down and revival can both arrive before this pump retries input.
            exitUntil = requestUntil = scanUntil = 0;
            ClearConversation();
            pressing = false;
            Waiting = ResourceAction.None;
        }

        public bool PublishHealth(ulong player, HealthSnapshot state)
        {
            if (host != null || (player != LocalId && !routes.ContainsKey(player)) ||
                !state.Encode(healthBuffer, session, room, player)) return false;
            Broadcast(healthBuffer, 0, HealthSnapshot.Size);
            if (tracks.TryGetValue(player,out var track))
            {
                track.ObserveLife(state);
                if (track.RestartReceipt != null) ConfirmRestart(player,track);
            }
            return true;
        }

        // Item IDs are unique for the lifetime of a facility room.
        public event Action<uint> ItemConsumed;
        // Raised just before ItemConsumed when the item broke apart.
        public event Action<uint> ItemShattered;
        private readonly byte[] consumedPacket = new byte[40];
        public bool PublishConsumed(uint id, bool shattered = false)
        {
            if (host != null || !CampaignEnabled || Sandbox || id == 0) return false;
            PosePacket.WriteHeader(consumedPacket, session, room, 38, LocalId);
            PosePacket.Write(consumedPacket, 32, id);
            PosePacket.Write(consumedPacket, 36, shattered ? 1u : 0);
            Broadcast(consumedPacket, 0, consumedPacket.Length);
            return true;
        }

        // Guest: the host no longer has this loose item anywhere to show. It may come back later.
        internal event Action<uint, long> ItemVanished;
        internal void PublishVanished(uint id)
        {
            if (host != null || id == 0) return;
            PosePacket.WriteHeader(consumedPacket, session, room, 38, LocalId);
            PosePacket.Write(consumedPacket, 32, id);
            PosePacket.Write(consumedPacket, 36, 2);
            Broadcast(consumedPacket, 0, consumedPacket.Length);
        }

        public bool PublishItem(ItemState item)
        {
            if (host != null || !item.Valid) return false;
            int length = item.Encode(itemBuffer, session, room);
            Broadcast(itemBuffer, 0, length);
            return true;
        }

        // Guest: all enemies are shown at the same moment of the host's clock.
        internal readonly Playback EnemyClock = new Playback();

        public bool PublishEnemy(EnemySnapshot state)
        {
            if (host != null || !state.Encode(enemyBuffer, session, room)) return false;
            Broadcast(enemyBuffer, 0, EnemySnapshot.Size);
            return true;
        }

        private void Broadcast(byte[] buffer, ulong except, int length = PosePacket.Size)
        {
            foreach (var route in routes)
                if (route.Key != except) Send(buffer, route.Value, length);
        }

        // Only the disposable authority trial opts in. Keep receiving guest poses.
        internal bool SuppressHostTrafficForTrial { get; set; }
        internal long SuppressedHostPackets { get; private set; }

        // What went out, for each kind of message.
        internal readonly long[] Refused = new long[256];
        internal readonly (long Packets, long Bytes)[] Sent = new (long, long)[256];

        private void Send(byte[] buffer, IPEndPoint target, int length = PosePacket.Size)
        {
            if (host == null && SuppressHostTrafficForTrial)
            {
                SuppressedHostPackets++;
                return;
            }
            if (length > 3)
            {
                Sent[buffer[3]].Packets++;
                Sent[buffer[3]].Bytes += length;
            }
            Queue(buffer, length, target);
        }

        public void Pump(long now)
        {
            Flush();
            expired.Clear();
            foreach (var entry in tracks)
                if (entry.Value.Expired(now)) expired.Add(entry.Key);
            foreach (ulong id in expired)
            {
                tracks[id].ClearGreeting();
                if (host != null && id == leader) ClearConversation();
                pendingPersonal.Remove(id);
                repairs.Remove(id);
                tracks[id].RestartReceipt = null;
                inactive[id] = tracks[id];
                tracks.Remove(id);
                routes.Remove(id);
                Delist(id);
                if (!Playing) looks.Remove(id);
                healthStates.Remove(id);
                Bodies.Remove(id);
                pings.Remove(id);
            }

            expired.Clear();
            ExpirePacks(now);
            ExpireWear(now);
            foreach (var enemy in enemies)
                if (now - enemy.Value.ReceivedAt >= RemoteTrack.TimeoutMs) expired.Add(enemy.Key);
            foreach (ulong id in expired) enemies.Remove(id);

            TickGridExit(now,true);
            for (int i = 0; i < 64; i++)
            {
                var arrival = socket.Take(sealedIn, out int length, out var sender);
                if (arrival == Arrival.None) break;
                if (arrival == Arrival.Dropped) { Dropped++; continue; }
                Take(sender, link.Open(sealedIn, length, incoming), now);
            }
            TickGridExit(now,false);
            TickHostLink(now);
            if (HostStatus == HostLink.Lost) return;
            if (probe != null) { TickProbe(now); return; }
            if (Returning)
            {
                TickReturn(now);
                if (Resting) TickFriends(now);
                TickRest(now);
                return;
            }
            if (host != null) { RenewRoute(now); RetryShots(now); }
            RetryHazard(now);
            PublishProfile(now);
            TickAsk(now);
            TickStash(now);
            TickDelivery(now);
            TickLoans(now);
            TickGifts(now);
            TickLoadout(now);
            RetrySpawn(now);
            RetryPack(now);
            RetryResources(now);
            RetryWithdrawal(now);
            RetryScan(now);
            RetryGreeting(now);
            RetryAssignment(now);
            RetryPress(now);
            RetryStrikes(now);
            RepeatEvents(now);
            UpdateShirts(now);
            UpdateNames(now);
            UpdateMatch(now);
            UpdateRules(now);
            UpdateMods(now);
            UpdateWords(now);
            UpdateBestHost(now);
            UpdateLevels(now);
            TickFriends(now);
            TickStations(now);
            TickTravel(now);
            TickRest(now);
            TickBay(now);
            TickPings(now);
            TickRaid(now);
            TickTally(now);
        }

        private bool Process(IPEndPoint source, int length, long now)
        {
            if (network != null && !network.Allows(source.Address)) return false;
            if (host != null && !host.Equals(source)) return false;
            if (length >= 4 && (incoming[3] == 52 || incoming[3] == 53)) return ReceiveProbe(source, length, now);
            if (length >= 4 && incoming[3] == 54) return ReceiveRetained(length,now);
            if (probe != null) return ReceiveAnchor(source, length, now);
            if (length >= 4 && (incoming[3] == 81 || incoming[3] == 82)) return ReceiveJoin(source, length, now);
            if (length == TravelSize && (incoming[3] == 23 || incoming[3] == 24 || incoming[3] == 26)) return ReceiveReturn(source, length, now);
            if (Returning && (!Resting || !(length == 32 && incoming[3] == 22 || length == RestSize && incoming[3] == 91 || RestTraffic(length)))) return false;
            if (length == 32 && incoming[3] == 22) return Resting ? LeaveRest(source, length) : ReceiveDisconnect(source, length);
            if (length == RestSize && incoming[3] == 91) return ReceiveRest(length, now);
            if ((length == TravelSize || length == TravelSize+20) && incoming[3] == 9) return TravelPacket(source, length, now);
            // The last answers arrive while the guest is leaving the Hub.
            if (length >= 4 && (incoming[3] == 69 || incoming[3] == 70)) return ReceiveLoan(source,length);
            // Bought while the party is on its way to the first level.
            if (length >= 4 && (incoming[3] == 73 || incoming[3] == 74)) return ReceiveLoadout(source,length);
            if (CampaignSeed.HasValue && !Playing && !RestTraffic(length)) return false;
            if (length >= 4 && incoming[3] == 92) return Resting && ReceiveBoard(source, length);
            if (length >= 4 && (incoming[3] == 71 || incoming[3] == 72)) return ReceiveGift(source,length);
            if (length >= 4 && incoming[3] == 64) return ReceiveVendoStock(length);
            if (length >= 4 && incoming[3] == 63) return ReceiveDrone(length);
            if (length >= 4 && (incoming[3] == 67 || incoming[3] == 68)) return ReceiveWorld(source,length,now);
            if (length >= 4 && incoming[3] == 59) return ReceiveGreeting(source,length,now);
            if (length >= 4 && (incoming[3] == 60 || incoming[3] == 61))
                return ReceiveAssignment(source,length,now);
            if (host == null && length >= 4 && incoming[3] == 4) return ReceiveShot(source, length, now);
            if (length >= 4 && incoming[3] == 12) return ReceiveBalance(length);
            if (length >= 4 && (incoming[3] == 65 || incoming[3] == 66)) return ReceiveDelivery(source,length);
            if (length >= 4 && (incoming[3] == 51 || incoming[3] == 57 || incoming[3] == 58)) return ReceivePersonal(source,length,now);
            if (length >= 4 && incoming[3] == 50) return ReceiveWear(length);
            if (length >= 4 && (incoming[3] == 48 || incoming[3] == 49)) return ReceiveRoute(source,length,now);
            if (length >= 4 && (incoming[3] == 46 || incoming[3] == 47 || incoming[3] == 55)) return ReceiveResume(source,length);
            if (length >= 4 && incoming[3] == 45) return ReceiveBlast(length);
            if (length >= 4 && incoming[3] == 75) return ReceiveStrike(source,length);
            if (length >= 4 && incoming[3] == 76) return ReceiveSound(source,length);
            if (length >= 4 && incoming[3] == 77) return ReceiveActor(length,now);
            if (length >= 4 && incoming[3] == 78) return ReceiveWound(length);
            if (length >= 4 && incoming[3] == 101) return ReceiveGash(source,length);
            if (length >= 4 && incoming[3] == 79) return ReceiveKnock(source,length);
            if (length >= 4 && incoming[3] == 83) return ReceiveBlueprints(source,length);
            if (length >= 4 && incoming[3] == 84) return ReceiveGuide(length);
            if (length >= 4 && incoming[3] == 85) return ReceiveGuideAsk(source,length);
            if (length >= 4 && incoming[3] == 86) return ReceiveShirtNews(source,length);
            if (length >= 4 && incoming[3] == 87) return ReceiveShirtAsk(source,length);
            if (length >= 4 && incoming[3] == 88) return ReceiveShirtPiece(source,length);
            if (length >= 4 && incoming[3] == 89) return ReceiveName(source,length);
            if (length >= 4 && incoming[3] == MatchPacket) return ReceiveMatch(source, length, now);
            if (length >= 4 && incoming[3] == MovePacket) return ReceiveMove(source, length);
            if (length >= 4 && incoming[3] == RaidPacket) return ReceiveRaid(length);
            if (length >= 4 && incoming[3] == TallyPacket) return ReceiveTally(length);
            if (length >= 4 && incoming[3] == RulesPacket) return ReceiveRules(length, now);
            if (length >= 4 && incoming[3] == ModsPacket) return ReceiveMods(length);
            if (length >= 4 && incoming[3] == GaugePacket) return ReceiveGauge(source, length, now);
            if (length >= 4 && incoming[3] == RoomCardPacket) return ReceiveRoomCard(source, length);
            if (length >= 4 && incoming[3] == WordPacket) return ReceiveWord(source, length);
            if (length >= 4 && incoming[3] == LeverPacket) return ReceiveLever(source, length);
            if (length >= 4 && incoming[3] == CardPacket) return ReceiveCard(source,length,now);
            if (length >= 4 && incoming[3] == CallPacket) return ReceiveCall(source,length,now);
            if (length >= 4 && incoming[3] == FriendPacket) return ReceiveFriend(source,length,now);
            if (length >= 4 && incoming[3] == LevelsPacket) return ReceiveLevels(source,length,now);
            if (length >= 4 && incoming[3] == 80) return ReceiveUpgrades(length);
            if (length >= 4 && incoming[3] == 44) return ReceiveBody(length,now);
            if (length >= 4 && incoming[3] == 43) return ReceiveHazard(source, length, now);
            if (length >= 4 && incoming[3] == 42) return ReceiveOrders(length,now);
            if (length >= 4 && incoming[3] == 41) return ReceiveSlowdown(length);
            if (length >= 4 && incoming[3] == 40) return ReceiveScan(source,length,now);
            if (length >= 4 && incoming[3] == 39) return ReceiveEffects(length);
            if (length >= 4 && incoming[3] == 38)
            {
                if (host == null ||
                    !PosePacket.ReadHeader(incoming,length,session,room,38,consumedPacket.Length,out var sender) ||
                    (Playing ? sender != leader : !tracks.ContainsKey(sender))) return false;
                uint consumed = PosePacket.Read(incoming,32);
                uint how = PosePacket.Read(incoming,36);
                if (consumed == 0 || how > 2) return false;
                if (how == 2) { ItemVanished?.Invoke(consumed, now); return true; }
                if (!CampaignEnabled || Sandbox) return false;
                if (how == 1) ItemShattered?.Invoke(consumed);
                ItemConsumed?.Invoke(consumed);
                return true;
            }
            if (length >= 4 && incoming[3] == 37) return ReceiveReaders(length);
            if (length >= 4 && incoming[3] == 34) return ReceiveTargets(length);
            if (length >= 4 && incoming[3] == 33) return ReceiveBay(length);
            if (length >= 4 && incoming[3] == 32) return ReceiveScore(length);
            if (length >= 4 && (incoming[3] == 30 || incoming[3] == 31)) return ReceiveSpawn(source, length, now);
            if (length >= 4 && ((incoming[3] >= 27 && incoming[3] <= 29) ||
                incoming[3] == Appearance.First || incoming[3] == Appearance.Last)) return ReceiveLook(source, length, now);
            if (length >= 4 && (incoming[3] == 19 || incoming[3] == 20)) return ReceiveStash(source, length, now);
            if (length == exitRequest.Length && (incoming[3] == 21 || incoming[3] == 25)) return ReceiveExit(source, length, now);
            if (host != null && length >= ItemState.Size && incoming[3] == 8)
            {
                if (!ItemState.Decode(incoming, length, session, room, out var item)) return false;
                ItemReceived?.Invoke(item, now);
                return true;
            }
            if (length >= 4 && (incoming[3] == 10 || incoming[3] == 11)) return ReceiveDoors(source, length, now);
            if (length == profilePacket.Length && incoming[3] == 18) return ReceiveProfile(source, length);
            if (length == withdrawal.Length && incoming[3] == 13) return ReceiveWithdrawal(source, length, now);
            if (length >= TubeSize && (incoming[3] == 16 || incoming[3] == 17)) return ReceivePack(source, length, now);
            if (length == ResourceSize) return ReceiveResources(source, length, now);
            if (length == VoicePacket.Size) return ReceiveVoice(source, length, now);
            if (length == WorldPing.Size) return ReceivePing(source, length, now);
            if (host != null && length == ShotRequest.AckSize) return ReceiveReceipt(length);
            if (host != null && length == EnemySnapshot.Size && incoming[3] == 3)
            {
                if (!scratch.Decode(incoming, length, session, room)) return false;
                if (!enemies.TryGetValue(scratch.Id, out var enemy))
                {
                    enemy = new EnemyTrack();
                    enemies.Add(scratch.Id, enemy);
                }
                return enemy.Accept(ref scratch, now, EnemyClock);
            }
            if (host != null && length == HealthSnapshot.Size)
            {
                if (!HealthSnapshot.TryDecode(incoming, length, session, room, out var subject, out var health) ||
                    (subject != LocalId && !tracks.ContainsKey(subject)))
                    return false;
                if (healthStates.TryGetValue(subject, out var prior) &&
                    unchecked((int)(health.Revision - prior.Revision)) <= 0)
                    return false;
                healthStates[subject] = health;
                if (health.Phase == Life.Standing) Bodies.Remove(subject);
                if (subject == LocalId) ApplyLocalHealth(health);
                return true;
            }
            bool hostPose = length >= 4 && incoming[3] == HostPose;
            if (hostPose)
            {
                if (host == null || length <= PosePacket.Size || !ValidDifficulty(incoming[length-1])) return false;
                incoming[3] = 1;
            }
            if (!PosePacket.TryDecode(incoming, hostPose ? length-1 : length, session, room, out var packet)) return false;
            ulong id = packet.Player;
            if (hostPose && Playing && id != leader) return false;
            if (id == LocalId || departed.Contains(id)) return false;
            if (!AllowsHubProfileRoute(id, source)) return false;
            if (Resting && host == null && (!(Returning ? finals : party).TryGetValue(id, out var known) || !known.Equals(source))) return false;
            if (Playing && host == null)
            {
                if (!party.TryGetValue(id,out var admitted)) return false;
                if (!admitted.Equals(source))
                {
                    ChallengeRoute(id,source,packet.Frame.Sequence,now);
                    return false;
                }
            }

            if (!tracks.TryGetValue(id, out var track))
            {
                if (tracks.Count >= MaxPeers) return false;
                if (host == null && routes.ContainsValue(source)) return false;
                if (!inactive.TryGetValue(id, out track))
                {
                    if (inactive.Count >= 256) return false;
                    track = new RemoteTrack();
                }
                else if (host == null && Playing && !ResumeReady(source,id,track,packet.Frame.Sequence,now)) return false;
                // Shared items normally expire in the scene update after Pump.
                // An accepted return pose would otherwise replace the old timestamp
                // before that update sees the deadline. Revoke only on acceptance.
                bool expireShared = host == null && Playing && track.Initialized &&
                    now - track.ReceivedAt >= EquipmentGraceMs;
                if (!track.Accept(packet.Frame, now)) return false;
                if (expireShared) SharedGraceExpired?.Invoke(id);
                if (host == null && track.RestartingGuest)
                {
                    // The old guest's local extractor and previews are gone.
                    // Only uncommitted originals are still in the host ledger.
                    RecallPlayer(id);
                    recalls.Remove(id);
                    ApproveLoose(id,track);
                    track.AcceptedRestartPose = packet.Frame.Sequence;
                    track.AcceptedRestartAt = now;
                    track.RestartUntil = now + 15000;
                    track.RestartingGuest = false;
                }
                track.NextResume = 0;
                track.ResumedThrough = null;
                droppedWear.Remove(id);
                checks.Remove(id);
                inactive.Remove(id);
                tracks.Add(id, track);
                if (host == null) routes.Add(id, source);
            }
            else
            {
                if (host == null && !routes[id].Equals(source)) return false;
                if (!track.Accept(packet.Frame, now)) return false;
            }
            // Commit only after the same route, sequence and clock checks as
            // movement. Delayed datagrams cannot roll back the active settings.
            if (hostPose)
            {
                Difficulty = incoming[length-1];
                menuBoard?.ObserveHost(id,now);
            }
            if (host == null)
            {
                if (Playing && !entered.Contains(id))
                {
                    EnterWithKit(id);
                    entered.Add(id);
                }
                RelayVisiblePose(packet,length);
            }
            return true;
        }

        public void Dispose()
        {
            CancelGuestKits();
            AssignmentResult = null;
            ClearConversation();
            Flush();
            socket.Dispose();
            link.Dispose();
        }
    }
}
