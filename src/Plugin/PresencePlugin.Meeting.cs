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
    // In a level of the campaign it is the same, but nobody goes home early: only when the host quits or disappears one of
    // the others runs the level from then on, and leads the room.
    public sealed partial class PresencePlugin
    {
        private const int MeetWord = 7;
        private const int HandMs = 2500, GatherMs = 25000;

        // What the host tells everybody during a raid.
        private sealed class RaidPlan
        {
            internal ulong Token, Leader;
            internal uint Kind, Rooms;
            internal string Title = "";
            internal int Round, Seed, Starts;
            internal bool Bots, Go;
            // Outside a raid Starts is the number of players who go on, and the rest is what each of them knows.
            internal bool Raid = true;
            internal List<ulong> Heirs = new List<ulong>();

            internal byte[] Data() => Encoding.UTF8.GetBytes(string.Join("\n", Raid ? "P" : "L", Token.ToString("X"), Leader.ToString("X"), Kind, Rooms, Round, Seed, Starts, Bots ? 1 : 0, Go ? 1 : 0,
                string.Join(",", Heirs.Select(h => h.ToString("X"))), Title));

            internal static RaidPlan Read(byte[] data)
            {
                var p = Encoding.UTF8.GetString(data).Split(new[] { '\n' }, 12);
                try
                {
                    if (p.Length != 12 || p[0] != "P" && p[0] != "L") return null;
                    return new RaidPlan
                    {
                        Raid = p[0] == "P", Token = ulong.Parse(p[1], NumberStyles.HexNumber), Leader = ulong.Parse(p[2], NumberStyles.HexNumber), Kind = uint.Parse(p[3]), Rooms = uint.Parse(p[4]) & PoseSession.RoomEligibilityMask,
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
            internal bool Launched, InPlace;
            // Outside a raid: the level that goes on.
            internal CampaignTravel.KeptLevel Level;
            internal long Since;
            internal Dictionary<ulong, (int Squad, float Health, Vector3 Feet)> Others = new Dictionary<ulong, (int, float, Vector3)>();
        }

        private RaidPlan plan;
        private Takeover takeover;
        // hostLeaves: the host is out of the raid and asked to go before the others.
        private bool gathered, handing, hostLeaves;
        private long hostOutAt, nextPlan;

        private bool Plans => !session.Sandbox && !session.Server && privateRoom == null && home == null && !matched && !matching && !soloMatch && !smoke;

        private readonly Trail trail = new Trail();
        private PoseSession trailOf;
        private int trailStage;
        private long nextTrail;
        private void FollowTrail(long now)
        {
            if (trailOf != session || trailStage != session.StageNumber)
            {
                // The same level at another PC: they have been there.
                if (trailOf == session || takeover == null) trail.Clear();
                trailOf = session;
                trailStage = session.StageNumber;
            }
            if (now < nextTrail || !player || !player.Head) return;
            nextTrail = now + 300;
            if (guest && KeepLanMap) campaign?.RememberScene(session, shared, now);
            if ((guest ? appliedPhase : local.Phase) == Life.Standing && takeover == null) trail.Note(player.Head.position);
            foreach (var track in session.Tracks.Values) if (track.Latest.Head is var head && (head.X != 0 || head.Z != 0)) trail.Note(At(head));
        }

        // Host: somebody here can go on with the level.
        private bool HasHeir => session != null && !guest && session.Playing && plan != null && Plans && plan.Heirs.Count != 0;

        // Everybody, every frame of a raid or a level. True: this player goes on with another host.
        private bool TickMeeting(long now)
        {
            FollowTrail(now);
            if (takeover != null && session.Playing) Arrive();
            meetRank = Math.Max(0, session.Raiders.OrderBy(id => id).ToList().IndexOf(session.LocalId));
            if (guest)
            {
                if (session.WordOf(session.HostId, MeetWord) is { } told && RaidPlan.Read(told) is { } read) plan = read;
                return plan?.Go == true && TakeOver(now, "The host is out.");
            }
            if (!Plans) { plan = null; return false; }
            if (plan == null || plan.Raid != session.Raid || plan.Seed != Facility.Run.seed)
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
                plan.Raid = session.Raid;
                plan.Seed = Facility.Run.seed;
                plan.Bots = RaidMode.WithBots;
                plan.Starts = session.RaidStarts;
                plan.Rooms = session.RoomEligibility & PoseSession.RoomEligibilityMask;
            }
            if (now < nextPlan) return false;
            nextPlan = now + 500;
            plan.Go = handing;
            plan.Heirs = session.StillInRaid.Where(id => !session.Parked(id)).OrderBy(id => id).ToList();
            if (!plan.Raid)
            {
                // Whoever stands and has the best PC first. The dead come along, but run nothing.
                var phases = targets.ToDictionary(t => t.Key, t => t.Value.Member.Phase);
                Life Phase(ulong id) => phases.TryGetValue(id, out var phase) ? phase : Life.Standing;
                plan.Starts = Math.Max(1, plan.Heirs.Count);
                plan.Heirs = plan.Heirs.Where(id => Phase(id) is Life.Standing or Life.Down).OrderBy(id => Phase(id)).ThenByDescending(session.HeirScore).ThenBy(id => id).ToList();
            }
            session.SetWord(MeetWord, plan.Data());
            return false;
        }

        private RaidPlan inherited;
        // This player's own leadership of a room that never moved.
        private ulong ownLead;

        // Host: dead or out, and others still play. A new host means a new loading screen for them, so this PC runs the raid
        // to its end, unless the host wants to leave.
        private bool HandOver(long now)
        {
            if (!hostOut || !hostLeaves || plan == null) return false;
            var inside = session.StillInRaid.Where(id => !session.Parked(id)).ToList();
            if (inside.Count == 0) return false;
            if (!handing)
            {
                handing = true;
                nextPlan = 0;
                hostOutAt = now;
                Debug.Log($"[Raid] The host is out. {inside.Count} still inside go on without this PC.");
                return true;
            }
            if (now - hostOutAt < HandMs) return true;
            foreach (ulong id in session.StillInRaid.ToList()) session.ReleaseRaider(id, true, now, false);
            return false;
        }

        // Guest: still in the raid, but its host is not.
        private bool TakeOver(long now, string why)
        {
            bool raid = session.Raid;
            if (plan == null || plan.Raid != raid || session.Sandbox || !session.Playing || appliedPhase == Life.Wiped || raid && appliedPhase == Life.Out || !player || !player.Head ||
                (session.MarkOf(session.LocalId) & (PoseSession.RaidMark.Extracted | PoseSession.RaidMark.Dead)) != 0) return false;
            // This PC knows best where it is. Hosts up to 0.55.0 could name the map of an earlier raid.
            if (raid) { plan.Seed = Facility.Run.seed; plan.Starts = session.RaidStarts; }
            string what = raid ? "raid" : "level";
            var heirs = plan.Heirs.Where(id => id == session.LocalId || (session.MarkOf(id) & (PoseSession.RaidMark.Extracted | PoseSession.RaidMark.Dead)) == 0).ToList();
            int rank = heirs.IndexOf(session.LocalId);
            if (heirs.Count == 0 || raid && rank < 0) return false;
            // Outside a raid the dead come along to the next host, and so does somebody who got up a moment ago.
            if (rank < 0) rank = heirs.Count;
            bool dead = appliedPhase == Life.Out;
            var going = new Takeover
            {
                Plan = plan, Squad = Math.Max(1, session.OwnSquad), Expected = raid ? heirs.Count : Math.Max(heirs.Count, plan.Starts), Level = raid ? null : CampaignTravel.KeptLevel.Of(session),
                Health = dead ? player.MaxHealth * .25f : appliedPhase == Life.Down ? 0 : player.CurrentHealth,
                Feet = player.transform.position, Yaw = player.Head.eulerAngles.y, Since = -1
            };
            if (NavMesh.SamplePosition(player.Head.position + Vector3.down * 1.5f, out var floor, 3, NavMesh.AllAreas)) going.Feet = floor.position;
            Debug.Log($"[Raid] {why} {heirs.Count} still inside, this PC is number {rank + 1} to run the {what}. Health {going.Health:F0} at {going.Feet:F1}.");
            CampaignTravel.Continuation continuation = null;
            if (KeepLanMap && rank < heirs.Count)
            {
                try { continuation = campaign.CapturePopulation(session, items); }
                catch (Exception error) { Debug.LogWarning("[InPlace] Capture failed, reloading through the Hub. " + error); }
            }
            try { LostHostGuard.Begin(); }
            catch (Exception error) { Logger.LogWarning("Could not guard the outgoing facility. " + error.Message); }
            card = plan.Room(plan.Round + 1, internet);
            try { StartHop(rank == 0, false, ""); }
            catch { LostHostGuard.End(); throw; }
            hop.Meet = true;
            hop.OpenAfter = dead ? long.MaxValue / 2 : rank == 0 ? 0 : 20000 + rank * 15000;
            takeover = going;
            // Nothing leads back to the old host's level.
            if (!raid) RetireGuestReturn();
            if (continuation != null)
            {
                sameScene = continuation;
                sameScene.Hold(Singleton<Player>.I);
                message = "Switching hosts. The level will continue shortly.";
                sameSceneSince = now;
                return true;
            }
            leftOnPurpose = message = why + $" The {what} goes on in a moment.";
            lostHubAt = now;
            // They keep what they carry.
            StartCoroutine(ReturnAfterFailedLoad(true));
            return true;
        }

        // Out of the raid, and somebody else is or was out earlier.
        private bool Meets => session != null && session.Raid && plan is { Raid: true } && !finalLeave && (guest && !session.HostRests || session.WentAhead || plan.Round > 0);
        private int meetRank, shutSeen;

        private void StartMeeting(bool follows)
        {
            var known = plan;
            // Everybody comes from the same scoreboard: then the one who ran the raid opens the Hub, and the others look longer.
            if (ownLead == known.Leader) leads = true;
            card = known.Room(0, internet);
            StartHop(false, false, "");
            hop.Meet = true;
            // Whoever finds no room opens one, but never two players at the same moment.
            hop.OpenAfter = (follows ? 20000 : 6000) + 8000 * meetRank;
            shutSeen = EpicNet.Shut;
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
                EndHop(takeover != null ? guest ? "Found the new host." : "This PC runs the game now." : guest ? "Found the others' Hub." : "Opened the Hub for the others.");
                return -1;
            }
            message = takeover != null ? $"The {(takeover.Level == null ? "raid" : "level")} goes on in a moment..." : "Looking for the others...";
            if (discovery != null || entering || !NetworkIdle) return -1;
            if (since > MoveMs) { groupCode = null; ForgetRoom(); message = "The others are not there. Host or join again."; return -1; }
            if (now < hop.Next) return -1;
            hop.Next = now + (internet ? 5000 : 2000);
            // Somebody was there and closed it: they are on their way to another room with the same code. Look again before opening one.
            if (internet && EpicNet.Shut != shutSeen) { shutSeen = EpicNet.Shut; hop.OpenAfter = Math.Max(hop.OpenAfter, since + 15000); }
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
            campaign.Kept = own.Level;
            campaign.GoesOn = true;
            campaign.Visited = at => trail.Near(at, 4);
            string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
            session.SetWord(MeetWord, Encoding.UTF8.GetBytes(string.Join("\n", "T", own.Plan.Token.ToString("X"), own.Squad, F(own.Health), F(own.Feet.x), F(own.Feet.y), F(own.Feet.z))));
            message = $"The {(own.Level == null ? "raid" : "level")} goes on in a moment...";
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
            if (own.Launched || !ready || own.Others.Count + 1 < own.Expected && now - own.Since < GatherMs || sameScene == null && !Calm(now)) return -1;
            own.Launched = true;
            if (sameScene != null) return -1;
            if (own.Level != null)
            {
                GoOn(own, now);
                return -1;
            }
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

        // Host: the same level of the campaign, on this PC. The room is this player's from now on, unless its leader is here.
        private void GoOn(Takeover own, long now)
        {
            inherited = own.Plan;
            inherited.Round++;
            plan = null;
            if (!session.LeaderHere && card is { } known)
            {
                leads = true;
                inherited.Title = PlayerName.Clean(OwnRoomName);
                card = CardNow(known.Token, inherited.Title);
            }
            Debug.Log($"[Raid] The level goes on with {own.Others.Count + 1} of {own.Expected}.");
            if (campaign.LaunchKept()) return;
            Debug.LogWarning("[Raid] Could not start the level again.");
            own.Launched = false;
            own.Since = now - GatherMs + 3000;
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
            int sent = 0, fewer = 0;
            if (!guest && !own.InPlace)
            {
                var places = own.Others.Values.Select(o => o.Feet).Append(own.Feet).ToArray();
                var manager = Singleton<AIManager>.I;
                foreach (var enemy in manager ? manager.sosigs.ToArray() : Array.Empty<Sosig>())
                {
                    if (!enemy || !enemy.body || !enemy.hands || enemy.team == AIManager.Team.Friendly ) continue;
                    bool beside = places.Any(p => (p - enemy.transform.position).sqrMagnitude < 25 * 25);
                    // Where they have been most of the enemies are gone already.
                    if (!beside && (!trail.Near(enemy.transform.position + Vector3.up, 6) || UnityEngine.Random.value > .7f)) continue;
                    if (!beside) fewer++;
                    enemy.DestroySosig();
                    manager.sosigs.Remove(enemy);
                    sent++;
                }
            }
            Debug.Log($"[Raid] Goes on at {(floor ? spot.position : player.transform.position):F1}{(floor ? "" : ", the last place is not there")}, health {player.CurrentHealth:F0}, {sent} enemies removed, {fewer} of them where the players had been. {trail.Count} places known.");
        }
    }
}
