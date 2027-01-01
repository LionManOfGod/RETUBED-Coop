using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Each transition uses the previous room for control and a fresh room for gameplay.
        private const int TravelSize = 48;
        private enum Travel : uint { Load = 1, Ready, Play, Reject, Loading, ReadyWithKit }
        // Only Load carries stage eligibility. Options describe the entire route.
        // Bits 0..4 are Canned, Starter, Pocket, Fashion and Hoarding Meat.
        public const uint RoomEligibilityMask = 0x1fu;
        private const int EligibilityShift = 8;
        public Func<uint> CaptureRoomEligibility { get; set; }
        public uint RoomEligibility { get; private set; }

        // The host's Facility Shuffle size uses the next bits, in steps of ten
        // percent. Loads, rejoin replies and checkpoints all carry this word.
        // Zero means the host has no size setting.
        private const int LevelSizeShift = 5;
        public int LevelSize => LevelSizeOf(RoomEligibility);
        internal static int LevelSizeOf(uint stage) => (int)(stage >> LevelSizeShift & 31u) * 10;
        internal static uint WithLevelSize(uint rooms,int percent) => rooms | (uint)(percent / 10) << LevelSizeShift;
        internal static bool ValidStageValue(uint stage)
        {
            uint size = stage >> LevelSizeShift & 31u;
            return stage >> 24 == 0 && ValidRaidBits(stage) && (size == 0 || (size >= 5 && size <= 30));
        }

        // Then six bits for the Facility Shuffle options the host turned off.
        // The route's Shuffle flag already says whether the map order changed.
        private const int LevelOptionsShift = 10;
        internal const uint LevelOptionsMask = 0x3fu;
        public int LevelOptions => LevelOptionsOf(RoomEligibility);
        internal static int LevelOptionsOf(uint stage) => (int)(stage >> LevelOptionsShift & LevelOptionsMask);
        internal static uint WithLevelOptions(uint stage,int off) => stage | ((uint)off & LevelOptionsMask) << LevelOptionsShift;
        // After the raid's bits: what this mod itself adds to the host's levels.
        // 1 is better guns at the exits, 2 is shopkeepers who are always there.
        private const int LevelExtrasShift = 21;
        public int LevelExtras => LevelExtrasOf(RoomEligibility);
        internal static int LevelExtrasOf(uint stage) => (stage >> RaidShift & 1u) != 0 ? 0 : (int)(stage >> LevelExtrasShift & 7u);
        internal static uint WithLevelExtras(uint stage,int on) => stage | ((uint)on & 3u) << LevelExtrasShift;
        public bool RescueRoomEligible => (RoomEligibility & 1u) != 0;
        public bool StarterRoomEligible => (RoomEligibility & 2u) != 0;
        private readonly byte[] travel = new byte[TravelSize+20];
        internal Guid RecoveryKey { get; private set; }
        internal int RecoveryStage { get; private set; }
        private readonly Dictionary<ulong, IPEndPoint> party = new Dictionary<ulong, IPEndPoint>();
        private readonly Dictionary<ulong, uint> layouts = new Dictionary<ulong, uint>();
        private readonly HashSet<ulong> entered = new HashSet<ulong>();
        private ulong leader;
        private uint hub, layout;
        private long nextTravel, deadline, firstPoseDeadline, layoutAt;
        private const long LoadingSilenceMs = 30000;
        private readonly Dictionary<ulong, long> loadingHeard = new Dictionary<ulong, long>();
        public bool WaitingForPartyPoses(long now) =>
            Playing && entered.Count < party.Count && now < firstPoseDeadline;
        public bool CampaignEnabled { get; set; }
        public int? CampaignSeed { get; private set; }
        public uint CampaignOptions { get; private set; }
        private const uint SandboxOption = 0x80000000u;
        public bool Sandbox => CampaignOptions == SandboxOption;
        public void StartSandbox(int map, long now) => StartCampaign(map, now, SandboxOption);
        public bool Playing { get; private set; }
        public bool TravelFailed { get; private set; }

        public void StartCampaign(int seed, long now, uint options = 0, Guid recovery = default, int stage = 0)
        {
            if (!CampaignEnabled || host != null || CampaignSeed.HasValue || !ProfilesReady)
                throw new InvalidOperationException("Campaign departure requires a host with every guest ready.");
            if ((options & SandboxOption) != 0 && options != SandboxOption)
                throw new ArgumentException("Invalid sandbox route.", nameof(options));
            if (stage < 0 || stage > 65535 || (stage == 0) != (recovery == Guid.Empty) ||
                (stage != 0 && options == SandboxOption)) throw new ArgumentException("Invalid campaign recovery.");
            RecoveryKey = recovery;
            RecoveryStage = StageNumber = stage;
            foreach (var route in routes) party.Add(route.Key, route.Value);
            CampaignOptions = options;
            if (Sandbox || recovery != Guid.Empty) NextRaid = RaidSquads.Off;
            FormSquads();
            BeginTravel(LocalId, seed, now);
            NextRaid = RaidSquads.Off;
            TickTravel(now);
        }

        public int StageNumber { get; private set; }
        internal Func<ulong,bool> AllowInteraction;
        internal bool CanInteract(ulong player) =>
            (player != LocalId || host == null || (!AwaitingHazard &&
                (!LocalHealth.HasValue || LocalHealth.Value.Phase == Life.Standing))) &&
            (AllowInteraction == null || AllowInteraction(player));

        public Func<ulong, PoseFrame, uint, bool> CanAdvance, CanExtract;
        public uint TravelExit { get; private set; }
        private readonly Dictionary<ulong,uint> triedExit = new Dictionary<ulong,uint>();
        private long exitUntil, nextExit;
        private readonly byte[] exitRequest = new byte[44];

        public void PullExit(long now, bool toHub = false, uint handle = 0)
        {
            if (!Playing || !CanInteract(LocalId) || (Sandbox ? !toHub || handle != 0 : handle == 0)) return;
            if (host == null)
            {
                TryGridExit(LocalId,toHub,handle,now);
            }
            else
            {
                PosePacket.WriteHeader(exitRequest, session, room, toHub ? (byte)25 : (byte)21, LocalId);
                PosePacket.Write(exitRequest, 32, localFrame.TimeMilliseconds);
                PosePacket.Write(exitRequest, 36, handle);
                PosePacket.Write(exitRequest, 40, LocalHealth?.Revision ?? 0);
                exitUntil = now + 900;
                nextExit = now;
            }
        }

        private bool ReceiveExit(IPEndPoint source, int length, long now)
        {
            bool toHub = incoming[3] == 25;
            if (!Playing || host != null ||
                !PosePacket.ReadHeader(incoming, length, session, room, toHub ? (byte)25 : (byte)21, exitRequest.Length, out var id) ||
                !routes.TryGetValue(id, out var route) || !route.Equals(source) ||
                !tracks.TryGetValue(id, out var track)) return false;
            uint stamp = PosePacket.Read(incoming, 32), handle = PosePacket.Read(incoming, 36);
            int age = unchecked((int)(track.Latest.TimeMilliseconds - stamp));
            if (age < -150 || age > 1000 || (Sandbox ? !toHub || handle != 0 : handle == 0) ||
                (triedExit.TryGetValue(id, out var last) && unchecked((int)(stamp - last)) <= 0)) return false;
            // A rejected pull must not become valid when a door opens or
            // pose updates resume during UDP retries.
            triedExit[id] = stamp;
            if (now - track.ReceivedAt > 400 || track.PredatesResume(stamp)) return false;
            if (!track.AllowsInput(stamp, PosePacket.Read(incoming, 40)) || !CanInteract(id) || (toHub ? CanExtract : CanAdvance)?.Invoke(id, track.Latest, handle) != true) return false;
            // A standing guest can carry a downed host through the exit.
            TryGridExit(id,toHub,handle,now);
            return true;
        }

        private void RemoveAbsentAtExit(long now)
        {
            if (host != null) return;
            // A peer may confirm the layout and disappear before its first
            // pose. It has no track to time out. Preserve its current-level
            // rewards and the initial Play retry window, then release its seat
            // at the boundary so the party can finish travel without it.
            foreach (var id in new List<ulong>(party.Keys))
                if (inactive.ContainsKey(id) || (now >= firstPoseDeadline && !entered.Contains(id)))
                    party.Remove(id);
        }

        private void Advance(long now, uint handle, uint eligibility = 0)
        {
            RemoveAbsentAtExit(now);
            CancelGuestKits();
            TravelExit = handle;
            triedExit.Clear();
            Playing = false;
            ForgetTransfers();
            layout = 0;
            layouts.Clear();
            entered.Clear();
            nextTravel = exitUntil = 0;
            StageNumber++;
            pressing = receivedDoors = receivedReaders = receivedWorld = false;
            responses.Clear();
            Pool = default;
            Waiting = ResourceAction.None;
            outgoingTransfer.State = Step.Idle;
            transfers.Clear();
            privateItems.Clear();
            recalls.Clear();
            lostItems.Clear();
            nextRecall = 0;
            BeginTravel(leader, CampaignSeed.Value, now, eligibility);
        }

        public event Action<long> Departing;

        private void BeginTravel(ulong owner, int seed, long now, uint eligibility = 0)
        {
            // Freeze before the first transmission. A rescue during play affects
            // subsequent stages, never retransmissions or a current-stage rejoin.
            if (host == null) eligibility = Sandbox ? 0u : NextRaid != RaidSquads.Off ? RaidStage(squads[LocalId], NextRaid == RaidSquads.Kept && KeptRooms.HasValue ? KeptRooms.Value : CaptureRoomEligibility?.Invoke() ?? 0u, Math.Max(KeptStarts, System.Linq.Enumerable.Max(squads.Values)), RaidBlueprints) : (CaptureRoomEligibility?.Invoke() ?? 0u);
            if (!ValidStageValue(eligibility))
                throw new InvalidOperationException("Unknown campaign room eligibility.");
            RoomEligibility = eligibility;
            ClearConversation();
            if (host == null) Departing?.Invoke(now);
            leader = owner;
            CampaignSeed = seed;
            hub = room;
            deadline = now + 120000;
            layoutAt = 0;
            loadingHeard.Clear();
            room = StageNumber == 0 ? room ^ 0x43414D50 : unchecked(room + 0x9e3779b9u);
            tracks.Clear();
            looks.Clear();
            OrderBoard = orderPending = null;
            LeaveMenuShops();
            checks.Clear();
            droppedWear.Clear();
            transferredWear.Clear();
            personalGear.Clear();
            looseApprovals.Clear();
            pendingPersonal.Clear();
            repairs.Clear();
            outgoingRepair.Seen = 0;
            backupLength = 0;
            nextRenewal = 0;
            restoredSequence = blockedAnchor = offeredAnchor = null;
            inactive.Clear();
            routes.Clear();
            requestUntil = 0;
            pending.Clear();
            enemies.Clear();
            droneStates.Clear();
            ClearVendoStock();
            healthStates.Clear();
            seenBlasts = 0;
            Bodies.Clear();
            LocalHealth = null;
            hazardUntil = 0;
            receivedRaid = false;
            ExitAlarm = default;
            effectsReceived = false;
            slowReceived = false;
            pings.Clear();
            awaitingPing = false;
            localFrame = default;
            ResetRest();
        }

        public void ConfirmLayout(uint fingerprint)
        {
            if (!CampaignSeed.HasValue || layout != 0 || fingerprint == 0)
                throw new InvalidOperationException("Unexpected campaign layout.");
            layout = fingerprint;
            nextTravel = 0;
        }

        private bool TravelPacket(IPEndPoint source, int length, long now)
        {
            if (!CampaignEnabled || (length != TravelSize && length != TravelSize+20)) return false;
            uint control = PosePacket.Read(incoming, 32);
            uint eligibility = control >> EligibilityShift;
            var phase = (Travel)(control & 0xffu);
            if (!ValidStageValue(eligibility) ||
                (uint)phase < (uint)Travel.Load || (uint)phase > (uint)Travel.ReadyWithKit ||
                (eligibility != 0 && phase != Travel.Load)) return false;
            bool loading = CampaignSeed.HasValue && !Playing;
            // A guest may have sent Ready and missed every Play before the host left.
            // Only the next Load uses the confirmed gameplay room while still loading.
            bool missedPlay = loading && host != null && layout != 0 && !TravelFailed &&
                phase == Travel.Load && PosePacket.Read(incoming, 20) == room;
            if (!PosePacket.ReadHeader(incoming, length, session, loading && !missedPlay ? hub : room,
                9, length, out ulong id) || id == LocalId) return false;
            int seed = unchecked((int)PosePacket.Read(incoming, 36));
            uint fingerprint = PosePacket.Read(incoming, 40);
            uint options = PosePacket.Read(incoming, 44);
            if ((options & SandboxOption) != 0 && (options != SandboxOption || eligibility != 0)) return false;
            if (length == TravelSize+20)
            {
                if (host == null || phase != Travel.Load || Playing || missedPlay || fingerprint != 0 ||
                    options == SandboxOption || (CampaignSeed.HasValue && leader != id)) return false;
                var keyBytes = new byte[16];
                Array.Copy(incoming,48,keyBytes,0,16);
                var key = new Guid(keyBytes);
                uint stage = PosePacket.Read(incoming,64);
                if (stage == 0 || stage > 65535 || key == Guid.Empty ||
                    (CampaignSeed.HasValue && (RecoveryKey != key || StageNumber != stage))) return false;
                if (!CampaignSeed.HasValue)
                {
                    RecoveryKey = key;
                    RecoveryStage = StageNumber = (int)stage;
                }
            }
            if (CampaignSeed.HasValue && (seed != CampaignSeed.Value || options != CampaignOptions))
                return false;
            if (host != null)
            {
                if (CampaignSeed.HasValue && id != leader) return false;
                if (phase == Travel.Load)
                {
                    // Load carries the agreed previous map's exit index in the fingerprint field.
                    if (Playing || missedPlay)
                    {
                        if (Sandbox || fingerprint == 0) return false;
                        Advance(now, fingerprint, eligibility);
                    }
                    else if (fingerprint != TravelExit) return false;
                    else if (!CampaignSeed.HasValue) { CampaignOptions = options; BeginTravel(id, seed, now, eligibility); }
                    else if (eligibility != RoomEligibility) return false;
                    return true;
                }
                if (!CampaignSeed.HasValue || TravelFailed) return false;
                if (phase == Travel.Reject && !Playing) { TravelFailed = true; return true; }
                if (phase != Travel.Play || layout == 0 || fingerprint != layout) return false;
                if (!Playing && StageNumber == 0 && LoadoutPaid == true) Guard.Ask(askedPrice,now,300000);
                Playing = true;
                return true;
            }
            if (!party.TryGetValue(id, out var endpoint) || !endpoint.Equals(source)) return false;
            if (phase == Travel.Loading) { loadingHeard[id] = now; return true; }
            if (phase is not (Travel.Ready or Travel.ReadyWithKit) || fingerprint == 0) return false;
            if (layouts.TryGetValue(id, out uint prior)) return prior == fingerprint;
            // A timed-out or denied sale uses the free kit. Repeat the choice
            // with every Ready so a missing approval never turns into a debit.
            if (phase == Travel.ReadyWithKit)
            {
                if (StageNumber != 0 || !heldKits.Contains(id)) return false;
            }
            else CancelGuestKit(id);
            layouts.Add(id, fingerprint);
            nextTravel = 0;
            return true;
        }

        private void SendTravel(Travel phase, IPEndPoint endpoint, ulong member = 0)
        {
            PosePacket.WriteHeader(travel, session, hub, 9, LocalId);
            PosePacket.Write(travel, 32, (uint)phase | (phase == Travel.Load ? StageFor(member) << EligibilityShift : 0u));
            PosePacket.Write(travel, 36, unchecked((uint)CampaignSeed.Value));
            PosePacket.Write(travel, 40, phase == Travel.Load ? TravelExit : layout);
            PosePacket.Write(travel, 44, CampaignOptions);
            if (phase == Travel.Load && RecoveryStage > 0 && StageNumber == RecoveryStage)
            {
                Array.Copy(RecoveryKey.ToByteArray(),0,travel,48,16);
                PosePacket.Write(travel,64,(uint)RecoveryStage);
                Send(travel,endpoint,TravelSize+20);
            }
            else Send(travel, endpoint, TravelSize);
        }

        // A guest who quits or crashes on the loading screen has no track to
        // time out. Leave them behind instead of failing the run for everyone.
        private void DropMissingLoaders(long now)
        {
            if (host != null || Playing || TravelFailed || layout == 0) return;
            if (layoutAt == 0) layoutAt = now;
            foreach (var member in new List<KeyValuePair<ulong, IPEndPoint>>(party))
            {
                if (layouts.ContainsKey(member.Key)) continue;
                loadingHeard.TryGetValue(member.Key, out long heard);
                if (now < deadline && now - Math.Max(heard, layoutAt) < LoadingSilenceMs) continue;
                SendTravel(Travel.Reject, member.Value);
                party.Remove(member.Key);
                CancelGuestKit(member.Key);
                DroppedLoaders++;
            }
        }
        internal int DroppedLoaders { get; private set; }

        private void TickTravel(long now)
        {
            if (host != null && exitUntil != 0 && !CanInteract(LocalId)) exitUntil = 0;
            if (host != null && Playing && now < exitUntil && now >= nextExit)
            {
                Send(exitRequest, host, exitRequest.Length);
                nextExit = now + 120;
            }
            if (!CampaignSeed.HasValue || now < nextTravel || TravelFailed) return;
            nextTravel = now + 200;
            DropMissingLoaders(now);
            // The host fails only when its own level never finished loading.
            if (!Playing && now >= deadline && (host != null || layout == 0)) TravelFailed = true;
            if (host != null)
            {
                if (!Playing && !TravelFailed)
                {
                    var ready = StageNumber == 0 && LoadoutPaid == true ? Travel.ReadyWithKit : Travel.Ready;
                    SendTravel(layout != 0 ? ready : Travel.Loading, host);
                }
                return;
            }
            if (Playing && (entered.Count == party.Count || now >= deadline)) return;
            if (layout != 0)
            {
                foreach (uint report in layouts.Values)
                    if (report != layout) TravelFailed = true;
                if (!TravelFailed && !Playing && layouts.Count == party.Count)
                {
                    firstPoseDeadline = now + RemoteTrack.TimeoutMs;
                    Playing = true;
                }
            }
            if (TravelFailed) CancelGuestKits();
            foreach (var member in party)
            {
                if (entered.Contains(member.Key)) continue;
                if (TravelFailed) SendTravel(Travel.Reject, member.Value);
                else if (Playing) SendTravel(Travel.Play, member.Value);
                else if (!layouts.ContainsKey(member.Key)) SendTravel(Travel.Load, member.Value, member.Key);
            }
        }
    }
}
