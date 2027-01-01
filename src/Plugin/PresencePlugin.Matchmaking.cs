using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

namespace RetubedCoop
{
    // Three ways into a raid from the facility screen: this room against bots, this room against
    // itself, or against strangers who pulled the same lever somewhere else.
    public sealed partial class PresencePlugin
    {
        internal enum RaidKind { PvE, Online, Room }
        private const int MatchSearchMs = 6000, MatchGraceMs = 20000, MostStrangers = PoseSession.MaxSquads - 1;
        private static readonly int[] Waits = { 30, 60, 120, 180 };
        private static ConfigEntry<RaidKind> raidKind;
        private static ConfigEntry<int> raidWait;
        // matching: still looking. matched: the raid that starts or runs is against strangers.
        // soloMatch: the room exists only for that raid.
        private bool matching, matched, soloMatch, autoHost, autoHosted;
        private long matchUntil, nextMatchSearch, autoUntil, launchedAt;
        private string matchNote;
        private readonly HashSet<string> triedRooms = new HashSet<string>();
        private readonly HashSet<ulong> ownSquad = new HashSet<ulong>();
        private readonly Dictionary<ulong, long> silent = new Dictionary<ulong, long>();
        private readonly Dictionary<ulong, MotionCheck> motions = new Dictionary<ulong, MotionCheck>();
        private readonly List<System.Net.IPEndPoint> strangerRoutes = new List<System.Net.IPEndPoint>();

        // A group that goes to another room: how it finds together again, and where it goes.
        private sealed class Home { internal bool Leads; internal int Kind; internal uint Lookup, Selector; internal ulong Mark; internal int Size; }
        private Home home;
        private string target, groupCode;
        private int targetTries;
        private bool sawGroup;
        private long moveUntil, regroupUntil, nextRegroup, groupLostAt;
        private RoomBrowser.Room moveTo;
        private readonly Dictionary<ulong, long> incomplete = new Dictionary<ulong, long>();
        private bool Regrouping => home != null && !matching && !matched && regroupUntil != 0;

        private void BindMatchmaking()
        {
            raidKind = Config.Bind("Raid", "Mode", RaidKind.PvE, "PvE: your room against bots. Online: finds other players over the internet. Room: the players in your room against each other. The facility screen in the Hub changes this too.");
            raidWait = Config.Bind("Raid", "Wait for players", 60, new ConfigDescription("Seconds to look for other players before bots take the empty places.", new AcceptableValueRange<int>(15, 300)));
        }

        // What the two buttons and the bar on the raid page say.
        private string KindText() => raidKind.Value == RaidKind.PvE ? "Mode: PvE" : raidKind.Value == RaidKind.Online ? "Mode: PvP online" : "Mode: PvP in your room";
        private string ChoiceText() => raidKind.Value == RaidKind.PvE ? "Bots: on" : raidKind.Value == RaidKind.Online ? $"Wait for players: {raidWait.Value} s" : $"{SquadChoice}, bots {(raidBots.Value ? "on" : "off")}";
        private string AboutText() => raidKind.Value == RaidKind.PvE
            ? "Your room is one squad against bots and everything that lives in the facility. Leave through an exit to keep what you carry. Die and it stays behind."
            : raidKind.Value == RaidKind.Online
            ? "The lever looks for other players over the internet. Your room stays one squad. Bots take the places that nobody fills. Unknown mods have to be off."
            : "The players in your room fight each other. Leave through an exit to keep what you carry. Die and it stays behind.";

        private bool RaidBusy => matching || autoHost || matched || Regrouping || campaign?.Counting == true;
        private void NextKind() { if (!RaidBusy) raidKind.Value = raidKind.Value == RaidKind.Room ? RaidKind.PvE : raidKind.Value + 1; }
        private void NextChoice()
        {
            if (RaidBusy) return;
            if (raidKind.Value == RaidKind.Online) { int at = Array.FindIndex(Waits, w => w > raidWait.Value); raidWait.Value = Waits[at < 0 ? 0 : at]; }
            else if (raidKind.Value == RaidKind.Room)
            {
                // Pairs with bots, pairs without, alone with, alone without.
                if (raidSquads == PoseSession.RaidSquads.Together) raidSquads = PoseSession.RaidSquads.Pairs;
                else if (raidBots.Value) { raidBots.Value = false; return; }
                else raidSquads = raidSquads == PoseSession.RaidSquads.Pairs ? PoseSession.RaidSquads.Alone : PoseSession.RaidSquads.Pairs;
                raidBots.Value = true;
            }
        }

        // Null: the lever works.
        private string RaidProblem()
        {
            if (matching && !guest || autoHost && session == null) return null;
            if (Regrouping) return "Going back to your group...";
            if (session != null && session.LeaderHere && !session.MayPull && !soloMatch) return (session.NameOf(session.LeaderId) ?? "Another player") + " leads this room and pulls the levers.";
            if (session != null && guest && session.MayPull && !soloMatch) return raidKind.Value == RaidKind.Online && !session.Server ? internet ? null : "Your room has to be an internet room to find players." : raidKind.Value == RaidKind.Online ? "A server cannot look for other players. Choose PvE or PvP in your room." : session.LevelIn(clock.ElapsedMilliseconds) > 0 ? "Starting..." : null;
            if (session != null && guest) return soloMatch ? null : "The host starts the raid.";
            if (session != null && campaign == null) return "One moment...";
            if (session != null && (session.CampaignSeed.HasValue || campaign.PanelGrinding || campaign.Counting)) return "Starting...";
            if (session != null && !session.PartyReady) return "Waiting for a player to connect...";
            if (session == null && raidKind.Value != RaidKind.Room && (DefaultPending || !NetworkIdle || needsRefresh)) return "One moment...";
            if (campaign?.WaitingForPartyCatalog == true) return "Waiting for blueprint lists...";
            if (raidKind.Value == RaidKind.Room) return session == null ? "Host a room on the multiplayer screen first." : null;
            if (raidKind.Value == RaidKind.PvE) return null;
            if (!EpicNet.Included) return "This version has no internet rooms.";
            if (RaidMods.Unknown() != "") return "Turn these mods off in the launcher: " + RaidMods.Unknown();
            if (session == null) return null;
            if (!internet) return "Your room has to be an internet room to find players.";
            if (session.Tracks.Count >= PoseSession.MaxPeers) return "Your room is full. Choose PvE or PvP in your room.";
            foreach (ulong id in session.Tracks.Keys)
                if (!string.IsNullOrEmpty(session.ModsOf(id))) return $"{session.NameOf(id) ?? "A friend"} has to turn off: {session.ModsOf(id)}";
            return null;
        }

        // Shown in place of "PULL LEVER TO BEGIN".
        private string RaidStatus()
        {
            if (autoHost) return "Opening your room...";
            if (guest && soloMatch && session != null)
            {
                var heard = session.HeardMatch;
                return heard == null ? "Found players. Joining..." : heard.Value.Seconds == 0 ? "The raid starts now" : $"{Math.Max(2, heard.Value.Players)} of 4 players. Starts in {heard.Value.Seconds} s at the latest. Lever: leave";
            }
            if (!matching) return matchNote;
            long left = Math.Max(0, matchUntil - clock.ElapsedMilliseconds + 999) / 1000;
            int here = session == null ? 1 : 1 + session.Tracks.Count;
            return $"Looking for players: {here} of {PoseSession.MaxPeers + 1}. Bots fill in after {left} s. Lever: cancel";
        }

        private bool StartRaid()
        {
            long now = clock.ElapsedMilliseconds;
            matchNote = null;
            // The friends are on their way already.
            if (moveTo != null) return true;
            if (matching || autoHost || guest && soloMatch) { EndMatch("Cancelled."); return true; }
            if (guest && session?.MayPull == true)
            {
                if (raidKind.Value == RaidKind.Online && !session.Server)
                {
                    session.PullLever(new PoseSession.LeverPull(PoseSession.Lever.Match, (uint)raidWait.Value));
                    matchNote = "The room looks for players. Lever: cancel";
                    return true;
                }
                campaign.AskRaid(raidKind.Value == RaidKind.Room ? raidSquads : PoseSession.RaidSquads.Together, raidKind.Value != RaidKind.Room || raidBots.Value);
                return true;
            }
            RaidMode.WithBots = raidKind.Value != RaidKind.Room || raidBots.Value;
            if (raidKind.Value == RaidKind.Room) return campaign.LaunchRaid(raidSquads);
            if (raidKind.Value == RaidKind.PvE)
            {
                if (session != null) return campaign.LaunchRaid(PoseSession.RaidSquads.Together);
                HostForBots(now);
                return true;
            }
            LookForPlayers(now, raidWait.Value);
            return true;
        }

        private void LookForPlayers(long now, int seconds)
        {
            matching = true;
            soloMatch = session == null;
            matchUntil = now + seconds * 1000L;
            nextMatchSearch = signInSince = 0;
            triedRooms.Clear();
            silent.Clear();
            home = null;
            target = null;
            moveTo = null;
            incomplete.Clear();
            ownSquad.Clear();
            if (session != null)
            {
                foreach (ulong id in session.Tracks.Keys) ownSquad.Add(id);
                EpicNet.OpenToStrangers(true);
            }
            Debug.Log($"[Match] Looking for players for {seconds} s. Own squad: {1 + ownSquad.Count}.");
        }

        private void HostForBots(long now)
        {
            autoHost = true;
            autoHosted = false;
            autoUntil = now + 45000;
        }

        // Out of the search, or back from a raid with strangers.
        private void EndMatch(string note)
        {
            bool solo = soloMatch, open = matching || matched;
            matching = matched = soloMatch = autoHost = false;
            matchNote = note;
            RaidMods.SetEven(false);
            motions.Clear();
            if (session != null && !guest) { session.Matching = null; session.Newcoming.Clear(); }
            incomplete.Clear();
            moveTo = null;
            target = null;
            if (session != null) session.Moving = null;
            if (!open && !solo) return;
            Debug.Log("[Match] Over: " + note);
            if (solo)
            {
                if (session != null) { session.DisconnectHub(); StopSession(); }
                discovery?.Dispose();
                discovery = null;
                entering = false;
                EpicNet.Leave();
                message = note;
                if (home == null) return;
                // The group meets in a new room of its own.
                regroupUntil = clock.ElapsedMilliseconds + (home.Leads ? 60000 : 1200000);
                nextRegroup = clock.ElapsedMilliseconds + (home.Leads ? 1000 : 6000);
                return;
            }
            if (session == null || guest) return;
            foreach (ulong id in session.Tracks.Keys.Where(k => !ownSquad.Contains(k)).ToArray()) EpicNet.Remove(session.RouteOf(id), false);
            EpicNet.OpenToStrangers(false);
        }

        // The Hub's screen asks what to do next. Everything goes the way a press on it would.
        private int MatchAction(long now, int action, ref RoomBrowser.Room picked)
        {
            if (trialJoins) { trialJoins = false; return HubStation.Join; }
            if (Regrouping) return Regroup(now, action);
            if (moveTo != null && session != null) return HostMatch(now, ref picked);
            if (guest && session?.Moving != null && !matching && !matched) { FollowGroup(now); return -1; }
            if (!matching && !autoHost)
            {
                if (matched && session == null) { EndMatch("The raid is over."); return action; }
                // The countdown ran out without a start, because somebody left.
                if (matched && !guest && campaign != null && !campaign.Counting && !campaign.PanelGrinding && now - launchedAt > 15000) EndMatch("A player left. Pull the lever again.");
                return action;
            }
            if (action >= 0) { EndMatch("Cancelled."); return action; }
            bool idle = session == null && discovery == null && !entering;
            if (autoHost)
            {
                if (now > autoUntil) { EndMatch("Could not open a room."); return -1; }
                if (session != null)
                {
                    if (!session.HasPage || !session.PartyReady || campaign?.LaunchRaid(PoseSession.RaidSquads.Together) != true) return -1;
                    autoHost = false;
                    return -1;
                }
                if (!idle || !NetworkIdle) return -1;
                if (autoHosted) { EndMatch("Could not open a room."); return -1; }
                autoHosted = true;
                return internet ? HubStation.HostCode : HubStation.Host;
            }
            if (session != null)
            {
                if (!guest) return HostMatch(now, ref picked);
                KeepTogether(now);
                return -1;
            }
            if (!idle || !NetworkIdle) return -1;
            if (home != null) return EnterTarget(now, ref picked);
            if (!internet)
            {
                if (signInSince == 0) signInSince = now;
                EpicNet.Start(PlayerName.Clean(playerName.Value), true);
                if (EpicNet.SignIn == EpicNet.Step.Ready) SelectNetwork(null, true);
                else if (EpicNet.SignIn == EpicNet.Step.Failed || now - signInSince > SignInMs)
                {
                    Debug.Log("[Match] The internet rooms do not answer. Bots only.");
                    matching = soloMatch = false;
                    HostForBots(now);
                }
                return -1;
            }
            if (nextMatchSearch == 0) { nextMatchSearch = now + MatchSearchMs; EpicNet.FindMatches(RoomFingerprint()); return -1; }
            if (EpicNet.Matches == null && now < nextMatchSearch) return -1;
            picked = BestMatch(false);
            nextMatchSearch = now + MatchSearchMs;
            return picked != null ? HubStation.Join : HubStation.HostMatch;
        }

        private RoomBrowser.Room BestMatch(bool hosting)
        {
            int size = hosting ? 1 + session.Tracks.Count : 1;
            var room = EpicNet.Matches?.Where(r => r.Compatible && r.Players + size <= PoseSession.MaxPeers + 1 && !triedRooms.Contains(r.Lobby))
                // Two rooms must not run to each other: the smaller one goes.
                .Where(r => !hosting || GoesTo(size, r))
                .OrderByDescending(r => r.Players).ThenBy(r => r.Lobby, StringComparer.Ordinal).FirstOrDefault();
            if (room != null) { triedRooms.Add(room.Lobby); Debug.Log($"[Match] Found a room with {room.Players} of {PoseSession.MaxPeers + 1}."); }
            return room;
        }

        private static bool GoesTo(int size, RoomBrowser.Room room)
        {
            // The trial has only three games, so its group goes to the one who is alone.
            if (MatchKind == "group") return room.Players < size;
            return room.Players > size || room.Players == size && string.CompareOrdinal(room.Lobby, EpicNet.LobbyId) < 0;
        }

        // Host with friends: everybody goes to the other room. This player goes last.
        private void MoveGroup(RoomBrowser.Room room, long now)
        {
            var code = EpicNet.NewCode();
            home = new Home { Leads = true, Kind = EpicNet.OwnKind, Lookup = code.Lookup, Selector = code.Selector, Mark = BitConverter.ToUInt64(RoomExchange.Random(8), 0) | 1, Size = 1 + session.Tracks.Count };
            session.Moving = new PoseSession.Move { Lobby = room.Lobby, Mark = home.Mark, Size = home.Size, Lookup = home.Lookup, Selector = home.Selector };
            moveTo = room;
            moveUntil = now + 6000;
            sawGroup = false;
            groupLostAt = 0;
            Debug.Log($"[Match] The group of {home.Size} goes to another room.");
        }

        // Friend of a host who goes to another room.
        private void FollowGroup(long now)
        {
            var move = session.Moving;
            home = new Home { Lookup = move.Lookup, Selector = move.Selector, Mark = move.Mark, Size = move.Size };
            target = move.Lobby;
            targetTries = 0;
            sawGroup = false;
            groupLostAt = 0;
            matching = soloMatch = true;
            matchNote = null;
            matchUntil = now + 90000;
            nextMatchSearch = 0;
            Debug.Log("[Match] Goes along with the group.");
            session.DisconnectHub();
            StopSession();
        }

        private int EnterTarget(long now, ref RoomBrowser.Room picked)
        {
            if (target == null || targetTries >= 4) { EndMatch("Your group could not get into that raid."); return -1; }
            if (now < nextMatchSearch) return -1;
            picked = EpicNet.Matches?.FirstOrDefault(r => r.Lobby == target && r.Compatible);
            nextMatchSearch = now + 3000;
            if (picked != null) { targetTries++; return HubStation.Join; }
            if (EpicNet.Matches != null) targetTries++;
            EpicNet.FindMatches(RoomFingerprint());
            return -1;
        }

        // Guest: the group stays together. If one goes before the raid, all go.
        private void KeepTogether(long now)
        {
            if (home == null || session.HeardMatch == null || session.CampaignSeed.HasValue) return;
            int here = 1 + session.Newcoming.Count(session.CameWith);
            if (here >= home.Size) { sawGroup = true; groupLostAt = 0; return; }
            if (groupLostAt == 0) groupLostAt = now;
            if (now - groupLostAt > (sawGroup ? 5000 : 45000)) EndMatch("Your group is not complete.");
        }

        // After the raid, or when it did not come to one.
        private int Regroup(long now, int action)
        {
            if (session != null || action >= 0 || now > regroupUntil)
            {
                bool failed = session == null && action < 0;
                home = null;
                groupCode = null;
                regroupUntil = 0;
                if (failed) message = "Your group did not come back.";
                return action;
            }
            if (discovery != null || entering || !NetworkIdle) return -1;
            message = home.Leads ? "Opening your group's room..." : "Waiting for your group's room. Any button here stops that.";
            if (now < nextRegroup) return -1;
            nextRegroup = now + 8000;
            groupCode = null;
            if (home.Leads) { EpicNet.NextCode = (home.Lookup, home.Selector); return home.Kind; }
            groupCode = home.Lookup.ToString("D7") + home.Selector.ToString("D5");
            return HubStation.Join;
        }

        private int HostMatch(long now, ref RoomBrowser.Room picked)
        {
            if (moveTo != null)
            {
                if (session.Tracks.Count != 0 && now < moveUntil) return -1;
                target = moveTo.Lobby;
                picked = moveTo;
                moveTo = null;
                targetTries = 1;
                nextMatchSearch = now + 3000;
                soloMatch = true;
                session.DisconnectHub();
                StopSession();
                return HubStation.Join;
            }
            var strangers = session.Tracks.Keys.Where(k => !ownSquad.Contains(k)).ToArray();
            session.Newcoming.Clear();
            foreach (ulong id in strangers) session.Newcoming.Add(id);
            session.Matching = new PoseSession.MatchNews((int)Math.Max(1, (matchUntil - now) / 1000), 1 + session.Tracks.Count);
            bool cleared = true;
            foreach (ulong id in strangers)
            {
                string mods = session.ModsOf(id);
                if (mods == "") { silent.Remove(id); continue; }
                cleared = false;
                if (!silent.TryGetValue(id, out long since)) silent[id] = since = now;
                if (mods == null && now - since < 10000) continue;
                Debug.Log("[Match] A player had to leave. Mods: " + (mods ?? "no answer"));
                silent.Remove(id);
                EpicNet.Remove(session.RouteOf(id));
            }
            // Friends who came together wait for each other.
            var marks = strangers.GroupBy(id => session.PartyOf(id).Mark).ToArray();
            foreach (var group in marks)
            {
                if (group.Count() >= group.Max(id => session.PartyOf(id).Size)) { incomplete.Remove(group.Key); continue; }
                cleared = false;
                if (!incomplete.TryGetValue(group.Key, out long since)) incomplete[group.Key] = since = now;
                if (now - since < 45000) continue;
                incomplete.Remove(group.Key);
                Debug.Log("[Match] A group did not arrive in full and had to leave.");
                foreach (ulong id in group) EpicNet.Remove(session.RouteOf(id), false);
            }
            if (strangers.Length == 0 && matchUntil - now > 8000 && now >= nextMatchSearch)
            {
                nextMatchSearch = now + MatchSearchMs + Math.Abs(EpicNet.LobbyId?.GetHashCode() ?? 0) % 2000;
                picked = BestMatch(true);
                if (picked != null && session.Tracks.Count != 0)
                {
                    MoveGroup(picked, now);
                    picked = null;
                    return -1;
                }
                if (picked != null)
                {
                    soloMatch = true;
                    session.DisconnectHub();
                    StopSession();
                    return HubStation.Join;
                }
                EpicNet.FindMatches(RoomFingerprint());
            }
            bool full = marks.Length >= MostStrangers || session.Tracks.Count >= PoseSession.MaxPeers;
            if (!full && now < matchUntil) return -1;
            if (!cleared || !session.HasPage || !session.PartyReady || campaign == null || campaign.WaitingForPartyCatalog)
            {
                if (now > matchUntil + (incomplete.Count != 0 ? 60000 : MatchGraceMs)) EndMatch("The players did not connect. Pull the lever again.");
                return -1;
            }
            strangerRoutes.Clear();
            foreach (ulong id in strangers) strangerRoutes.Add(session.RouteOf(id));
            session.Matching = new PoseSession.MatchNews(0, 1 + session.Tracks.Count);
            RaidMode.WithBots = true;
            if (!campaign.LaunchRaid(PoseSession.RaidSquads.Matched)) return -1;
            matching = false;
            matched = true;
            launchedAt = now;
            EpicNet.CloseMatch();
            Debug.Log($"[Match] Starts with {strangers.Length} strangers. Bots take the rest.");
            return -1;
        }

        // Every frame, in every scene.
        private void TrackMatch(long now)
        {
            if (session == null)
            {
                if (RaidMods.Even && !matched) RaidMods.SetEven(false);
                return;
            }
            session.OwnMods ??= RaidMods.Unknown();
            session.OwnParty = home != null && soloMatch ? (home.Mark, home.Size) : (0ul, 1);
            if (guest && session.HeardMatch != null && session.CampaignSeed.HasValue) { matching = false; matched = true; }
            bool playing = matched && session.Raid;
            if (playing || RaidMods.Even) RaidMods.SetEven(playing);
            if (playing && !guest) WatchMotion(now);
        }

        // Host: a player who crosses the map in no time loses the raid.
        private void WatchMotion(long now)
        {
            if (!session.Playing) { motions.Clear(); return; }
            foreach (var pair in targets)
            {
                if (ownSquad.Contains(pair.Key) || session.Released(pair.Key) || !session.Tracks.TryGetValue(pair.Key, out var track) || !track.Initialized) continue;
                if (!motions.TryGetValue(pair.Key, out var check)) motions[pair.Key] = check = new MotionCheck();
                // Somebody who comes back, or is carried, does not walk.
                if (pair.Value.Member.Phase != Life.Standing || now - track.ReceivedAt > 500) { check.Reset(); continue; }
                var head = track.Latest.Head;
                if (!check.Step(head.X, head.Y, head.Z, now)) continue;
                Debug.LogWarning($"[Match] Player {pair.Key} moved in an impossible way, {check.Strikes} of {MotionCheck.Most}. Farthest step {check.Worst:F0} m.");
                if (check.Strikes < MotionCheck.Most) continue;
                Debug.LogWarning($"[Match] Player {pair.Key} is out of the raid.");
                session.ReleaseRaider(pair.Key, false, now);
                return;
            }
        }

        // The raid is over. A room that was only made for it closes. A room of friends goes on without the strangers.
        private bool LeaveMatch(bool gotOut)
        {
            if (!matched) return false;
            string note = gotOut ? "You got out." : "The raid is over.";
            if (soloMatch) { EndMatch(note); return true; }
            matched = false;
            matchNote = note;
            RaidMods.SetEven(false);
            motions.Clear();
            if (guest) return false;
            foreach (var route in strangerRoutes) if (route != null) EpicNet.Remove(route, false);
            strangerRoutes.Clear();
            EpicNet.OpenToStrangers(false);
            return false;
        }
    }
}
