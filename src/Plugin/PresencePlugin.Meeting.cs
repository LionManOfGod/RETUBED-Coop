using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Footlong;
using Footlong.AI;
using UnityEngine;
using UnityEngine.AI;
using Debug = UnityEngine.Debug;
using Math = System.Math;

namespace RetubedCoop
{
    // Whoever is out of a raid goes to a Hub and does not wait for the others. All who were in the raid know the same code,
    // so they meet in one Hub, and whoever led the room leads it there too. A host who is out does not keep the others
    // waiting either: one of those still inside runs the raid from then on. The same happens when the host disappears.
    // Every PC can build the map from its seed. What the new host cannot know, enemies and loot, is rolled anew.
    public sealed partial class PresencePlugin
    {
        private const int MeetWord = 7;
        // So long a host who is out waits for the others, so that a squad that leaves together stays together.
        private const int WaitAtExitMs = 15000, HandMs = 2500, GatherMs = 25000;

        // What the host tells everybody during a raid.
        private sealed class RaidPlan
        {
            internal ulong Token, Leader;
            internal uint Kind, Rooms;
            internal string Title = "";
            internal int Round, Seed, Starts;
            internal bool Bots, Go;
            internal List<ulong> Heirs = new List<ulong>();

            internal byte[] Data() => Encoding.UTF8.GetBytes(string.Join("\n", "P", Token.ToString("X"), Leader.ToString("X"), Kind, Rooms, Round, Seed, Starts, Bots ? 1 : 0, Go ? 1 : 0,
                string.Join(",", Heirs.Select(h => h.ToString("X"))), Title));

            internal static RaidPlan Read(byte[] data)
            {
                var p = Encoding.UTF8.GetString(data).Split(new[] { '\n' }, 12);
                try
                {
                    if (p.Length != 12 || p[0] != "P") return null;
                    return new RaidPlan
                    {
                        Token = ulong.Parse(p[1], NumberStyles.HexNumber), Leader = ulong.Parse(p[2], NumberStyles.HexNumber), Kind = uint.Parse(p[3]), Rooms = uint.Parse(p[4]) & PoseSession.RoomEligibilityMask,
                        Round = Mathf.Clamp(int.Parse(p[5]), 0, 1000), Seed = int.Parse(p[6]), Starts = Mathf.Clamp(int.Parse(p[7]), 1, PoseSession.MaxSquads), Bots = p[8] == "1", Go = p[9] == "1",
                        Heirs = p[10].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Take(PoseSession.MaxPeers + 1).Select(h => ulong.Parse(h, NumberStyles.HexNumber)).ToList(), Title = PlayerName.Clean(p[11])
                    };
                }
                catch (Exception error) when (error is FormatException or OverflowException) { return null; }
            }

            // Zero is the Hub where everybody meets. Each host after the first one has a room of its own.
            internal PoseSession.RoomCard Room(int number, bool online)
            {
                ulong mix = unchecked((Token + (ulong)number * 0x9E3779B97F4A7C15) * 0xBF58476D1CE4E5B9);
                mix ^= mix >> 29;
                mix = unchecked(mix * 0x94D049BB133111EB);
                mix ^= mix >> 32;
                uint high = (uint)(mix >> 32), low = (uint)mix;
                return new PoseSession.RoomCard(Leader, online ? 1000000 + high % 9000000 : 0, online ? 10000 + low % 90000 : 100000 + low % 900000, Kind, Title);
            }
        }

        // What a player takes along to the next host.
        private sealed class Takeover
        {
            internal RaidPlan Plan;
            internal int Squad, Expected;
            internal float Health, Yaw;
            internal Vector3 Feet;
            internal bool Launched;
            internal long Since;
            internal Dictionary<ulong, (int Squad, float Health, Vector3 Feet)> Others = new Dictionary<ulong, (int, float, Vector3)>();
        }

        private RaidPlan plan;
        private Takeover takeover;
        private bool gathered, handing;
        private long hostOutAt, nextPlan;

        private bool Plans => session.Raid && !session.Server && privateRoom == null && home == null && !matched && !matching && !soloMatch && !smoke;

        // Everybody, every frame of a raid. True: this player goes on with another host.
        private bool TickMeeting(long now)
        {
            if (takeover != null && session.Playing) Arrive();
            meetRank = Math.Max(0, session.Raiders.OrderBy(id => id).ToList().IndexOf(session.LocalId));
            if (guest)
            {
                if (session.WordOf(session.HostId, MeetWord) is { } told && RaidPlan.Read(told) is { } read) plan = read;
                return plan?.Go == true && TakeOver(now, "The host is out.");
            }
            if (!Plans) { plan = null; return false; }
            if (plan == null)
            {
                plan = inherited ?? new RaidPlan { Token = BitConverter.ToUInt64(RoomExchange.Random(8), 0) };
                inherited = null;
                if (plan.Leader == 0)
                {
                    bool led = card is { Token: not 0 };
                    plan.Leader = led ? card.Value.Token : BitConverter.ToUInt64(RoomExchange.Random(8), 0) | 1;
                    plan.Title = led ? card.Value.Title : PlayerName.Clean(OwnRoomName);
                    plan.Kind = internet ? (uint)EpicNet.OwnKind : HubStation.Host;
                    if (!led) ownLead = plan.Leader;
                }
                plan.Go = false;
                plan.Seed = Facility.Run.seed;
                plan.Bots = RaidMode.WithBots;
                plan.Starts = session.RaidStarts;
                plan.Rooms = session.RoomEligibility & PoseSession.RoomEligibilityMask;
            }
            if (now < nextPlan) return false;
            nextPlan = now + 500;
            plan.Go = handing;
            plan.Heirs = session.StillInRaid.Where(id => !session.Parked(id)).OrderBy(id => id).ToList();
            session.SetWord(MeetWord, plan.Data());
            return false;
        }

        private RaidPlan inherited;
        // This player's own leadership of a room that never moved.
        private ulong ownLead;

        // Host: out, and others still play. After a while one of them takes over.
        private bool HandOver(long now)
        {
            if (!hostOut || plan == null) return false;
            if (hostOutAt == 0) hostOutAt = now;
            var inside = session.StillInRaid.Where(id => !session.Parked(id)).ToList();
            if (inside.Count == 0) return false;
            if (!handing)
            {
                if (now - hostOutAt < WaitAtExitMs) return true;
                handing = true;
                nextPlan = 0;
                hostOutAt = now - WaitAtExitMs;
                Debug.Log($"[Raid] The host is out. {inside.Count} still inside go on without this PC.");
                return true;
            }
            if (now - hostOutAt < WaitAtExitMs + HandMs) return true;
            foreach (ulong id in session.StillInRaid.ToList()) session.ReleaseRaider(id, true, now, false);
            return false;
        }

        // Guest: still in the raid, but its host is not.
        private bool TakeOver(long now, string why)
        {
            if (plan == null || !session.Raid || !session.Playing || local.Phase is Life.Out or Life.Wiped || !player || (session.MarkOf(session.LocalId) & (PoseSession.RaidMark.Extracted | PoseSession.RaidMark.Dead)) != 0) return false;
            var heirs = plan.Heirs.Where(id => id == session.LocalId || (session.MarkOf(id) & (PoseSession.RaidMark.Extracted | PoseSession.RaidMark.Dead)) == 0).ToList();
            int rank = heirs.IndexOf(session.LocalId);
            if (rank < 0) return false;
            var going = new Takeover
            {
                Plan = plan, Squad = Math.Max(1, session.OwnSquad), Expected = heirs.Count, Health = local.Phase == Life.Down ? 1 : player.CurrentHealth,
                Feet = player.transform.position, Yaw = player.Head.eulerAngles.y, Since = -1
            };
            if (NavMesh.SamplePosition(player.Head.position + Vector3.down * 1.5f, out var floor, 3, NavMesh.AllAreas)) going.Feet = floor.position;
            Debug.Log($"[Raid] {why} {heirs.Count} still inside, this PC is number {rank + 1} to run the raid. Health {going.Health:F0} at {going.Feet:F1}.");
            try { LostHostGuard.Begin(); }
            catch (Exception error) { Logger.LogWarning("Could not guard the outgoing facility. " + error.Message); }
            card = plan.Room(plan.Round + 1, internet);
            try { StartHop(rank == 0, false, ""); }
            catch { LostHostGuard.End(); throw; }
            hop.Meet = true;
            hop.OpenAfter = rank == 0 ? 0 : 20000 + rank * 15000;
            takeover = going;
            leftOnPurpose = message = why + " The raid goes on in a moment.";
            lostHubAt = now;
            // They keep what they carry.
            StartCoroutine(ReturnAfterFailedLoad(true));
            return true;
        }

        // Out of the raid, and somebody else is or was out earlier.
        private bool Meets => session != null && session.Raid && plan != null && !finalLeave && (guest && !session.HostRests || session.WentAhead || plan.Round > 0);
        private int meetRank;

        private void StartMeeting()
        {
            var known = plan;
            if (ownLead == known.Leader) leads = true;
            card = known.Room(0, internet);
            StartHop(false, false, "");
            hop.Meet = true;
            // Whoever finds no room opens one, but never two players at the same moment.
            hop.OpenAfter = 6000 + 8000 * meetRank;
            gathered = true;
            Debug.Log($"[Raid] Looks for the others' Hub, opens it after {hop.OpenAfter / 1000} s.");
        }

        // In the Hub, on the way to the others.
        private int MeetAction(long now, long since)
        {
            if (session != null)
            {
                if (guest)
                {
                    arrived = true;
                    if (!session.HasPage || session.Tracks.Count == 0) return -1;
                }
                EndHop(takeover != null ? guest ? "Found the new host." : "This PC runs the raid." : guest ? "Found the others' Hub." : "Opened the Hub for the others.");
                return -1;
            }
            message = takeover != null ? "The raid goes on in a moment..." : "Looking for the others...";
            if (discovery != null || entering || !NetworkIdle) return -1;
            if (since > MoveMs) { groupCode = null; ForgetRoom(); message = "The others are not there. Host or join again."; return -1; }
            if (now < hop.Next) return -1;
            hop.Next = now + (internet ? 5000 : 2000);
            hop.Host = since >= hop.OpenAfter;
            if (hop.Host)
            {
                if (internet) EpicNet.NextCode = (hop.Card.Lookup, hop.Card.Selector);
                return internet ? (int)hop.Card.Kind : HubStation.Host;
            }
            groupCode = internet ? hop.Card.Lookup.ToString("D7") + hop.Card.Selector.ToString("D5") : hop.Card.Selector.ToString("D6");
            return HubStation.Join;
        }

        // Everybody from the raid tells the new host who they were. With all of them there, the raid goes on.
        private int TickTakeover(long now, int action)
        {
            if (action == HubStation.Disconnect) { takeover = null; return action; }
            if (session.CampaignSeed.HasValue) return -1;
            var own = takeover;
            string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
            session.SetWord(MeetWord, Encoding.UTF8.GetBytes(string.Join("\n", "T", own.Plan.Token.ToString("X"), own.Squad, F(own.Health), F(own.Feet.x), F(own.Feet.y), F(own.Feet.z))));
            message = "The raid goes on in a moment...";
            if (guest) return -1;
            if (own.Since < 0) own.Since = now;
            own.Others.Clear();
            foreach (ulong id in session.Tracks.Keys)
            {
                if (!(session.WordOf(id, MeetWord) is { } told)) continue;
                var p = Encoding.UTF8.GetString(told).Split('\n');
                bool Number(int at, out float value) => float.TryParse(p[at], NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !float.IsNaN(value) && !float.IsInfinity(value);
                if (p.Length == 7 && p[0] == "T" && p[1] == own.Plan.Token.ToString("X") && int.TryParse(p[2], out int number) && number >= 1 && number <= PoseSession.MaxSquads &&
                    Number(3, out float health) && Number(4, out float x) && Number(5, out float y) && Number(6, out float z)) own.Others[id] = (number, health, new Vector3(x, y, z));
            }
            bool ready = session.Tracks.Count == 0 || session.PartyReady;
            if (own.Launched || !ready || own.Others.Count + 1 < own.Expected && now - own.Since < GatherMs || !Calm(now)) return -1;
            own.Launched = true;
            session.KeptSquads = own.Others.ToDictionary(o => o.Key, o => o.Value.Squad);
            session.KeptSquads[session.LocalId] = own.Squad;
            session.KeptStarts = own.Plan.Starts;
            session.KeptRooms = own.Plan.Rooms;
            RaidMode.WithBots = own.Plan.Bots;
            inherited = own.Plan;
            inherited.Round++;
            plan = null;
            Debug.Log($"[Raid] Goes on with {own.Others.Count + 1} of {own.Expected}.");
            if (campaign.LaunchRaid(PoseSession.RaidSquads.Kept, own.Plan.Seed, true)) return -1;
            Debug.LogWarning("[Raid] Could not start the raid again.");
            own.Launched = false;
            own.Since = now - GatherMs + 3000;
            return -1;
        }

        // Host, right after everybody got well for the start of a run.
        private void KeepHealth()
        {
            if (takeover == null || !takeover.Launched) return;
            squad.Keep(session.LocalId, takeover.Health);
            foreach (var other in takeover.Others) squad.Keep(other.Key, other.Value.Health);
        }

        // Back in the level: everybody at the place they left, and nobody dangerous beside them.
        private void Arrive()
        {
            if (!player || !player.Head) return;
            // The machine at the start holds a new player for some seconds and would pull them back.
            if (SosigExtruder.All.Any(m => m && m.ExtrudingPlayer)) return;
            var own = takeover;
            takeover = null;
            bool floor = NavMesh.SamplePosition(own.Feet, out var spot, 1.5f, NavMesh.AllAreas);
            if (floor) player.Teleport(spot.position, Quaternion.Euler(0, own.Yaw, 0) * Vector3.forward);
            int sent = 0;
            if (!guest)
            {
                var places = own.Others.Values.Select(o => o.Feet).Append(own.Feet).ToArray();
                var manager = Singleton<AIManager>.I;
                foreach (var enemy in manager ? manager.sosigs.ToArray() : Array.Empty<Sosig>())
                {
                    if (!enemy || !enemy.body || !enemy.hands || enemy.team == AIManager.Team.Friendly || !places.Any(p => (p - enemy.transform.position).sqrMagnitude < 25 * 25)) continue;
                    enemy.DestroySosig();
                    manager.sosigs.Remove(enemy);
                    sent++;
                }
            }
            Debug.Log($"[Raid] Goes on at {(floor ? spot.position : player.transform.position):F1}{(floor ? "" : ", the last place is not there")}, health {player.CurrentHealth:F0}, {sent} enemies beside the players removed.");
        }
    }
}
