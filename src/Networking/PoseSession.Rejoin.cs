using System;
using System.Net;
using System.Security.Cryptography;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // This exchange authorizes loading only. It cannot replace a route,
        // activate a player or reset any of the host's replay windows.
        private const int ProofOffset = 108, ProbeSize = ProofOffset + 32;
        private uint timeOffset, lastGearToken;
        private uint[] lookCounters;
        internal uint PacketTime(long now) => unchecked((uint)now + timeOffset);

        internal void RestoreAppearanceCounters(Action<uint[],uint> restore)
        {
            if (lookCounters == null) return;
            restore(lookCounters,lastGearToken);
            lookCounters = null;
        }

        private void WriteCounters(ulong id, RemoteTrack track)
        {
            PosePacket.Write(incoming,56,track.Shots.Newest);
            PosePacket.Write(incoming,60,track.Voice.Newest);
            PosePacket.Write(incoming,64,track.LastPing ?? 0);
            PosePacket.Write(incoming,68,track.LastPress ?? 0);
            PosePacket.Write(incoming,72,track.LastScan ?? 0);
            PosePacket.Write(incoming,76,track.LastWithdrawal ?? 0);
            PosePacket.Write(incoming,80,responses.TryGetValue(id,out var response) ? response.Id : 0);
            PosePacket.Write(incoming,84,transfers.TryGetValue(id,out var transfer) ? transfer.Sequence : 0);
            looks.TryGetValue(id,out var look);
            PosePacket.Write(incoming,88,track.LatestOutfitSequence ?? look?.Sequence[0] ?? 0);
            for (int i=1;i<3;i++) PosePacket.Write(incoming,88+i*4,look?.Sequence[i] ?? 0);
            uint highest = 0;
            foreach (var token in transferredWear)
                if (token.Item1 == id) highest = Math.Max(highest,token.Item2);
            PosePacket.Write(incoming,100,highest);
        }

        private void ReadCounters()
        {
            shotSequence = PosePacket.Read(incoming,56);
            voiceSequence = unchecked(PosePacket.Read(incoming,60)+1);
            pingSequence = PosePacket.Read(incoming,64);
            pressSequence = PosePacket.Read(incoming,68);
            scanSequence = PosePacket.Read(incoming,72);
            withdrawalSequence = PosePacket.Read(incoming,76);
            requestId = PosePacket.Read(incoming,80);
            outgoingTransfer.Sequence = PosePacket.Read(incoming,84);
            lookCounters = new uint[3];
            for (int i=0;i<3;i++) lookCounters[i] = PosePacket.Read(incoming,88+i*4);
            lastGearToken = PosePacket.Read(incoming,100);
        }
        private byte[] probe;
        private long retryProbe, probeDeadline;
        internal bool RejoinConfirmed { get; private set; }
        private bool layoutLoaded;
        internal bool RejoinLayoutVerified { get; private set; }
        internal uint AnchorSequence { get; private set; }
        internal uint AnchorTime { get; private set; }

        internal void BeginRejoin(GuestTicket ticket, long now)
        {
            if (ticket == null || host == null || !CampaignEnabled || CampaignSeed.HasValue ||
                tracks.Count != 0 || localFrame.Head.IsValid || ticket.Session != new Guid(session) ||
                ticket.PrivateNetwork != (network != null) ||
                ticket.Host != host.Address.ToString() || ticket.Port != host.Port ||
                ticket.Build != (room ^ 0x434F4F50u) || ticket.Layout == 0 || ticket.Room == 0 ||
                ticket.Player == 0 || ticket.Leader == 0 || ticket.Player == ticket.Leader ||
                ticket.RouteKey?.Length != 32 || (ticket.Options & SandboxOption) != 0 ||
                !profiles.TryGetValue(LocalId, out var profile) || profile != ticket.Profile)
                throw new InvalidOperationException("Guest ticket does not match this connection.");

            LeaveMenuShops();
            routeKeys.Remove(LocalId);
            profiles.Remove(LocalId);
            LocalId = ticket.Player;
            profiles.Add(LocalId, profile);
            routeKeys.Add(LocalId, (byte[])ticket.RouteKey.Clone());
            leader = ticket.Leader;
            CampaignOptions = ticket.Options;
            CampaignSeed = ticket.Seed;
            StageNumber = ticket.Stage;
            room = ticket.Room;
            layout = ticket.Layout;
            StartProbe(now);
        }

        // Loading can outlast the original level. Require a new reply for the
        // same parked pose before reconciling the guest's possessions.
        internal void CheckLoadedFacility(uint fingerprint, long now)
        {
            if (!RejoinConfirmed || layoutLoaded || TravelFailed || probe == null)
                throw new InvalidOperationException("Unexpected guest facility check.");
            if (fingerprint != layout || now >= probeDeadline)
            {
                TravelFailed = true;
                return;
            }
            layoutLoaded = true;
            StartProbe(now);
        }

        private bool restoringAnchor;
        private long nextAnchorPose;
        internal uint RejoinSequence { get; private set; }
        internal uint RejoinTime { get; private set; }

        // The caller samples fresh tracking each tick. Never forward the
        // pre-teleport hands, interactions or equipment as a live pose.
        internal void TrackRejoin(long now, TrackedPose head, TrackedPose left, TrackedPose right)
        {
            if (probe == null || !RejoinLayoutVerified || RestorePosition == null || TravelFailed)
                throw new InvalidOperationException("Guest recovery is not ready.");
            if (now >= probeDeadline) { TravelFailed = true; return; }
            if (now < nextAnchorPose) return;
            uint sequence = unchecked((restoringAnchor ? RejoinSequence : AnchorSequence) + 1);
            uint time = unchecked(AnchorTime + (uint)(now - (probeDeadline - 15000)) + 1);
            var frame = new PoseFrame(sequence, time, head, left, right);
            var packet = new PosePacket(LocalId, frame);
            if (!packet.Encode(outgoing, session, room)) return;
            restoringAnchor = true;
            nextAnchorPose = now + 50;
            RejoinSequence = sequence;
            RejoinTime = time;
            localFrame = frame;
            Send(outgoing, host, packet.Length);
        }

        // The receipt covers the fresh post-load nonce, anchor, through-sequence,
        // drop mask and extractor sequence. Each confirmation also covers the
        // most recent door sequence, including updates while a retry was pending.
        private byte[] restartReceipt;
        private const int RestartDoors = HealthSnapshot.Size + 4;
        private const int RestartTag = RestartDoors + 4;
        private const int RestartSize = RestartTag + 32;
        private byte[] RestartProof(ulong id,byte[] receipt,byte[] packet)
        {
            using var mac = new HMACSHA256(routeKeys[id]);
            mac.TransformBlock(receipt,0,receipt.Length,null,0);
            mac.TransformFinalBlock(packet,0,RestartTag);
            return mac.Hash;
        }

        private void ConfirmRestart(ulong id,RemoteTrack track)
        {
            if (track.ReceivedAt >= track.RestartUntil)
            {
                track.RestartReceipt = null;
                return;
            }
            var reply = new byte[RestartSize];
            Buffer.BlockCopy(healthBuffer,0,reply,0,HealthSnapshot.Size);
            reply[3] = 56;
            PosePacket.Write(reply,HealthSnapshot.Size,track.AcceptedRestartPose);
            PosePacket.Write(reply,RestartDoors,doorSequence);
            RestartProof(id,track.RestartReceipt,reply).CopyTo(reply,RestartTag);
            Send(reply,routes[id],reply.Length);
        }

        private bool ReceiveAnchor(IPEndPoint source, int length, long now)
        {
            if (!restoringAnchor || TravelFailed || now >= probeDeadline || length < 4) return false;
            if (incoming[3] == 48) return ReceiveRoute(source, length, now);
            if (incoming[3] == 46 && length == resumePacket.Length && PosePacket.Read(incoming,32) == AnchorSequence)
                return ReceiveResume(source, length);
            if (length != RestartSize || incoming[3] != 56 || restartReceipt == null ||
                restoredSequence != AnchorSequence) return false;
            var tag = RestartProof(LocalId,restartReceipt,incoming);
            int difference = 0;
            for (int i=0;i<tag.Length;i++) difference |= tag[i] ^ incoming[RestartTag+i];
            uint accepted = PosePacket.Read(incoming,HealthSnapshot.Size);
            if (difference != 0 || unchecked((int)(accepted-restoredThrough)) <= 0 ||
                unchecked((int)(RejoinSequence-accepted)) < 0) return false;
            incoming[3] = 2;
            if (!HealthSnapshot.TryDecode(incoming,HealthSnapshot.Size,session,room,out var subject,out var health) ||
                subject != LocalId) return false;
            restartReceipt = null;
            ApplyLocalHealth(health);
            healthStates[subject] = health;
            timeOffset = unchecked(RejoinTime + 1 - (uint)now);
            // A reused endpoint can still receive pre-restart door snapshots.
            // Wait for the next full publication before exposing any door callbacks.
            doorSequence = PosePacket.Read(incoming,RestartDoors);
            receivedDoors = true;
            restoringAnchor = false;
            probe = null;
            Playing = true;
            return true;
        }

        private void StartProbe(long now)
        {
            probe = new byte[ProbeSize];
            PosePacket.WriteHeader(probe, session, room, 52, LocalId);
            RandomKey(16).CopyTo(probe, 32);
            PosePacket.Write(probe,104,layoutLoaded ? 1u : 0u);
            ProbeMac(probe, LocalId, leader).CopyTo(probe, ProofOffset);
            retryProbe = now;
            probeDeadline = now + 15000;
        }

        // Bind both directions to the registered profile and exact game state
        // without sending persistent profile identifiers in another datagram.
        private byte[] ProbeMac(byte[] message, ulong guest, ulong owner)
        {
            byte[] data = new byte[ProofOffset + 40];
            Buffer.BlockCopy(message, 0, data, 0, ProofOffset);
            profiles[guest].ToByteArray().CopyTo(data, ProofOffset);
            PosePacket.Write(data, ProofOffset + 16, (uint)owner);
            PosePacket.Write(data, ProofOffset + 20, (uint)(owner >> 32));
            PosePacket.Write(data, ProofOffset + 24, layout);
            PosePacket.Write(data, ProofOffset + 28, (uint)StageNumber);
            PosePacket.Write(data, ProofOffset + 32, unchecked((uint)CampaignSeed.Value));
            PosePacket.Write(data, ProofOffset + 36, CampaignOptions);
            using var mac = new HMACSHA256(routeKeys[guest]);
            return mac.ComputeHash(data);
        }

        private bool ProbeMatches(ulong guest, ulong owner)
        {
            byte[] expected = ProbeMac(incoming, guest, owner);
            int difference = 0;
            for (int i = 0; i < expected.Length; i++) difference |= expected[i] ^ incoming[ProofOffset+i];
            return difference == 0;
        }

        private bool ProbeAnswered => layoutLoaded ? RejoinLayoutVerified : RejoinConfirmed;

        private void TickProbe(long now)
        {
            if (now >= probeDeadline) TravelFailed = true;
            if (TravelFailed || ProbeAnswered || now < retryProbe) return;
            Send(probe, host, ProbeSize);
            retryProbe = now + 500;
        }

        private bool ReceiveProbe(IPEndPoint source, int length, long now)
        {
            if (TravelFailed || Returning || Sandbox || !CampaignSeed.HasValue ||
                !PosePacket.ReadHeader(incoming, length, session, room, host == null ? (byte)52 : (byte)53,
                    ProbeSize, out ulong id)) return false;
            if (host != null)
            {
                if (probe == null || ProbeAnswered || now >= probeDeadline || id != LocalId) return false;
                for (int i = 32; i < 48; i++) if (incoming[i] != probe[i]) return false;
                if (!ProbeMatches(id, leader)) return false;
                if (layoutLoaded)
                {
                    if (PosePacket.Read(incoming, 48) != AnchorSequence || PosePacket.Read(incoming, 52) != AnchorTime)
                        TravelFailed = true;
                    else
                    {
                        ReadCounters();
                        expectedGear = PosePacket.Read(incoming,104);
                        CheckRetained(now);
                    }
                    return true;
                }
                // First reply precedes native generation. The second still uses
                // this word for the complete retained gear mask.
                uint eligibility = PosePacket.Read(incoming,104);
                if ((eligibility & ~RoomEligibilityMask) != 0) return false;
                RoomEligibility = eligibility;
                AnchorSequence = PosePacket.Read(incoming, 48);
                AnchorTime = PosePacket.Read(incoming, 52);
                RejoinConfirmed = true;
                probeDeadline = now + 120000;
                return true;
            }
            if (!Playing || !inactive.TryGetValue(id, out var track) || !party.TryGetValue(id, out var prior) ||
                (!prior.Equals(source) && !AvailableRoute(source)) || !profiles.ContainsKey(id) ||
                !routeKeys.ContainsKey(id) || !ProbeMatches(id, LocalId)) return false;
            uint loaded = PosePacket.Read(incoming,104);
            if (loaded > 1) return false;
            RetainedGear[] gear = loaded == 1 ? CaptureRetained(id,track) : null;
            uint mask = 0;
            if (gear != null)
                for (int i=0;i<gear.Length;i++) if (gear[i] != null) mask |= 1u << i;
            incoming[3] = 53;
            PosePacket.Write(incoming,104,loaded == 0 ? RoomEligibility : mask);
            PosePacket.Write(incoming, 48, track.Latest.Sequence);
            PosePacket.Write(incoming, 52, track.Latest.TimeMilliseconds);
            WriteCounters(id,track);
            ProbeMac(incoming, id, LocalId).CopyTo(incoming, ProofOffset);
            Send(incoming, source, ProbeSize);
            if (mask != 0) SendRetained(source,id,gear,mask);
            return true;
        }
    }
}
