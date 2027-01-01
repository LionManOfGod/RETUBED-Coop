using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Math = System.Math;

namespace RetubedCoop
{
    // A level runs on the PC that does it best. When the lever is pulled in the Hub, the room moves there first and the level
    // starts on that PC, so nobody loads twice. Whoever opened the room keeps leading
    // it: their levers and their settings count. If the move fails, the leader's PC opens the room again.
    public sealed partial class PresencePlugin
    {
        private const int SettingsWord = 6;
        // The new host has this long to open the room, and the leader this long to be in it. Then the leader opens it again.
        private const int OpenMs = 15000, LeaderMs = 27000, BackMs = 30000, MoveMs = 150000, MoveTellMs = 6000;
        private sealed class Hop { internal FacilityLoadout Kit; internal PoseSession.RoomCard Card; internal bool Host, Back, Meet; internal long OpenAfter; internal string To = ""; internal long Since = -1, Next; }
        private Hop hop;
        // Null: this player's own room, or no room. leads: the room is this player's, wherever it runs.
        private PoseSession.RoomCard? card;
        private bool leads, hopped, noHop;
        // The leader's lever, while the room moves for it. Mates: so many others go along.
        private sealed class Kickoff { internal PoseSession.LeverPull Pull; internal int Mates; internal long Ready, Asked, Until; }
        private Kickoff start;
        private long movedHere;
        private const int SettleMs = 2500, MatesMs = 12000;
        private long moveBy, moveFrom, leaderGone, nextSettings, roomGone;
        private static bool changing;
        private static Harmony changingPatch;

        // A fixed piece of work, away from the game's own thread. The best of several tries: the PC may be busy with something else.
        private static readonly Task<uint> pace = Task.Run(() =>
        {
            double best = double.MaxValue;
            for (int i = 0; i < 10; i++)
            {
                var watch = Stopwatch.StartNew();
                double sum = 1;
                var table = new double[4096];
                for (int n = 1; n < 1500000; n++) { sum += Math.Sqrt(n + table[n & 4095]); table[(n * 31) & 4095] = sum * 1e-9; }
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds + (sum < 0 ? 1 : 0));
            }
            return (uint)Math.Max(1, best * 1000);
        });
        private static ConfigEntry<bool> bestHost;
        private float frameMs = 14;

        private bool ActingHost => session != null && !guest && card is { Token: not 0 } && !leads;
        private bool Calm(long now) => InHub && player && !spawning && local.Phase == Life.Standing && !FLSceneManager.IsLoadingNewScene &&
            (hubLoans == null || hubLoans.Hidden == 0 && hubLoans.Copies == 0) && (handovers == null || handovers.Lent == 0) &&
            campaign != null && !campaign.PanelGrinding && !campaign.Counting && station != null && station.Visible && !station.Machine.Extruding;

        // Everything about the room is over for this player.
        private void ForgetRoom()
        {
            card = null;
            leads = hopped = noHop = gathered = false;
            start = null;
            movedHere = 0;
            takeover = null;
            plan = null;
            hop = null;
            moveBy = leaderGone = 0;
            SetChanging(false);
            ReturnSettings();
        }

        // Every frame with a room, in every scene.
        private void TellBestHost(long now)
        {
            if (session == null)
            {
                bool busy = hop != null || card == null || entering || discovery != null || pendingLevel != null || pendingShopReturn != null || returningAfterFailure || FLSceneManager.IsLoadingNewScene;
                if (busy || roomGone == 0) roomGone = now;
                else if (now - roomGone > 3000) ForgetRoom();
                return;
            }
            roomGone = now;
            frameMs = Mathf.Lerp(frameMs, Mathf.Min(100, Time.unscaledDeltaTime * 1000), .02f);
            session.OwnPace = BestHostTrial ? ownTrial == "host" ? 3000u : 1000u : pace.IsCompleted ? pace.Result : 0;
            session.OwnFrame = BestHostTrial ? 14 : (uint)Mathf.RoundToInt(frameMs);
            session.OwnCalm = Calm(now);
            session.OwnStays = !bestHost.Value && !BestHostTrial;
            session.OwnKnowsAll = session.Tracks.Keys.All(id => Friendship.Is(session, id));
            if (guest)
            {
                session.OwnLead = leads && card is { } own ? own.Token : 0;
                if (session.Led is { } told) card = told;
                if (leads && session.MayPull && !session.Server) TellSettings(now);
                return;
            }
            // The code changes when a group comes back from a raid with strangers.
            if (card is { Token: not 0 } led && (!internet || EpicNet.Hosting && EpicNet.Entry == EpicNet.Step.Ready)) card = CardNow(led.Token, led.Title);
            // Keep sending the destination until the others have left this room.
            session.Led = leads && session.MovingTo == 0 ? null : card;
            if (!ActingHost) { ReturnSettings(); return; }
            if (session.LeaderHere)
            {
                leaderGone = 0;
                TakeSettings(session.WordOf(session.LeaderId, SettingsWord));
                if (campaign != null) campaign.AtOnce = movedHere != 0 && now - movedHere < 60000;
                if (serverAsked is { } asked && (now > asked.Until || session.CampaignSeed.HasValue || campaign?.LaunchAsked(asked.Pull) == true)) serverAsked = null;
                if (campaign != null) campaign.AtOnce = false;
                if (session.CampaignSeed.HasValue) movedHere = 0;
                if (campaign?.Counting != true) serverCount = 0; else if (serverCount == 0) serverCount = now;
                return;
            }
            // The leader left. After a while the room is simply this player's.
            if (session.CampaignSeed.HasValue || hop != null) { leaderGone = 0; return; }
            if (leaderGone == 0) leaderGone = now;
            if (now - leaderGone < (gathered ? RaidWaitMs : 150000)) return;
            Debug.Log("[Best host] The leader is gone. The room is this player's now.");
            ForgetRoom();
            session.Led = null;
            hopped = true;
        }

        private PoseSession.RoomCard CardNow(ulong token, string title) => internet
            ? new PoseSession.RoomCard(token, EpicNet.Lookup, EpicNet.Selector, (uint)EpicNet.OwnKind, title)
            : new PoseSession.RoomCard(token, 0, roomCode, HubStation.Host, title);

        // What the leader asks of the PC that runs the room, besides starting levels.
        private bool LeaderAsks(PoseSession.LeverPull pull)
        {
            if (pull.Kind == PoseSession.Lever.Remove)
            {
                ulong who = pull.A | (ulong)pull.B << 32;
                if (internet && session.Tracks.ContainsKey(who) && who != session.LeaderId) EpicNet.Remove(session.RouteOf(who));
                return true;
            }
            if (pull.Kind != PoseSession.Lever.Match) { if (matching) EndMatch("Cancelled."); return false; }
            if (matching) EndMatch("Cancelled.");
            else if (campaign?.Counting == true) campaign.CallOff();
            else if (internet && !session.CampaignSeed.HasValue && session.PartyReady && EpicNet.Included && RaidMods.Unknown() == "") LookForPlayers(clock.ElapsedMilliseconds, (int)Math.Max(15, Math.Min(300, pull.A)));
            return true;
        }

        // Host, in the Hub: everybody's PC and line are measured while there is time.
        private void WeighHosts()
        {
            session.Gauging = !serving && !hopped && !noHop && !matching && !matched && !soloMatch && !autoHost && home == null && session.Tracks.Count != 0 && !session.CampaignSeed.HasValue &&
                privateRoom == null && !smoke && (internet ? EpicNet.Entry == EpicNet.Step.Ready && !EpicNet.Listed && EpicNet.Problem == "" : ownTrial == null || BestHostTrial) && discovery?.Locked == false;
            if (campaign != null) campaign.Elsewhere ??= RunsElsewhere;
        }

        private ulong BetterHost(long now, out string why)
        {
            why = "";
            if (!bestHost.Value && !BestHostTrial || !session.Gauging || !session.OwnCalm || !session.PartyReady) return 0;
            return session.BestHost(now, (id, gauge) => (gauge.Flags & 4) == 0 && (!internet || !EpicNet.FriendsOnly || session.Tracks.Keys.All(k => (session.GaugeOf(k)?.Flags & 2) == 2)), out why);
        }

        // Host, as the lever is pulled: somebody else's PC is clearly better and runs this level.
        private bool RunsElsewhere(PoseSession.LeverPull pull)
        {
            if (session == null || guest || hop != null || session.MovingTo != 0) return false;
            long now = clock.ElapsedMilliseconds;
            ulong best = BetterHost(now, out string why);
            if (why != "") Debug.Log("[Best host] " + (best == 0 ? "The level runs here: " : "The level runs on another PC: ") + why);
            if (best == 0) return false;
            hopped = true;
            if (!(card is { Token: not 0 } known)) { known = CardNow(BitConverter.ToUInt64(RoomExchange.Random(8), 0) | 1, PlayerName.Clean(OwnRoomName)); leads = true; }
            card = known;
            start = new Kickoff { Pull = pull, Mates = session.Tracks.Count, Until = now + MoveMs };
            session.Led = known;
            session.MovingTo = best;
            moveFrom = now;
            moveBy = now + MoveTellMs;
            message = $"{session.NameOf(best) ?? "Another player"}'s PC runs the level. One moment...";
            SetChanging(true);
            return true;
        }

        // The leader, once the room stands again: now the level starts, wherever the room is.
        private void StartAfterMove(long now)
        {
            if (start == null) return;
            if (now > start.Until || session != null && session.CampaignSeed.HasValue) { start = null; return; }
            if (session == null || hop != null || session.MovingTo != 0) { start.Ready = 0; return; }
            if (!InHub || !player || guest && (!session.HasPage || !session.MayPull)) return;
            if (start.Ready == 0) start.Ready = now;
            // The others come back one by one, and the new host has to hear the leader's settings.
            long since = now - start.Ready;
            if (since < SettleMs || session.Tracks.Count == 0 || session.Tracks.Count < start.Mates && since < MatesMs) return;
            if (!guest)
            {
                if (campaign?.LaunchAfter(start.Pull) == true) { Debug.Log("[Best host] The level starts on this PC after all."); start = null; }
                return;
            }
            if (session.LevelIn(now) > 0 || start.Asked != 0 && now - start.Asked < 15000) return;
            start.Asked = now;
            session.PullLever(start.Pull);
            Debug.Log($"[Best host] The level starts on {session.NameOf(session.HostId) ?? "the other"}'s PC, {session.Tracks.Count} of {start.Mates} others are here.");
        }

        // While the room is on its way for a level. Everybody sees it.
        private string MoveNote()
        {
            if (takeover != null || hop is { Meet: true }) return "";
            if (session != null && session.MovingTo != 0) return session.MovingTo == session.LocalId ? "The level starts in a moment.\nYour PC runs it." : $"The level starts in a moment.\n{session.NameOf(session.MovingTo) ?? "Another player"}'s PC runs it.";
            return start != null || hop != null && !hop.Back || movedHere != 0 && clock.ElapsedMilliseconds - movedHere < 20000 && session?.CampaignSeed.HasValue == false ? "The level starts in a moment." : "";
        }

        private void StartHop(bool host, bool back, string to)
        {
            if (!(card is { } known)) return;
            // Only a pre-launch move carries this player's choice. A fresh room starts empty.
            var kit = session == null ? hop?.Kit : session.CampaignSeed.HasValue ? null : campaign?.LocalKit;
            hop = new Hop { Card = known, Host = host, Back = back, To = to, Kit = kit };
            SetChanging(true);
            if (session != null)
            {
                session.DisconnectHub();
                StopSession();
            }
            discovery?.Dispose();
            discovery = null;
            entering = false;
            EpicNet.Leave();
            Debug.Log($"[Best host] {(back ? "Back to the leader's PC" : "To another PC")}. This one {(host ? "opens the room" : "follows")}.");
        }

        // The PC that runs somebody else's room went away. True: the room goes on at the leader's.
        private bool RoomGoesHome()
        {
            if (!guest || hop != null || session?.Led is not { Token: not 0 } || card == null || session.Server || soloMatch || home != null) return false;
            noHop = true;
            StartHop(leads, true, leads ? "" : card.Value.Title);
            message = leads ? "Opening your room again..." : "Going back to the room...";
            return true;
        }

        // What the Hub's screen does next, as with a press on it.
        private int HopAction(long now, int action)
        {
            StartAfterMove(now);
            if (takeover != null && hop == null && session != null) return TickTakeover(now, action);
            if (hop == null)
            {
                if (session == null)
                {
                    if (action == HubStation.Host || action == HubStation.Join || action == HubStation.HostCode || action == HubStation.HostFriends || action == HubStation.HostPublic) ForgetRoom();
                    return action;
                }
                if (guest)
                {
                    if (session.MovingTo == 0 || !(card is { Token: not 0 })) return action;
                    bool here = session.MovingTo == session.LocalId;
                    hopped = true;
                    StartHop(here, false, here ? "" : session.NameOf(session.MovingTo) ?? "another player");
                    return -1;
                }
                if (session.MovingTo == 0) { WeighHosts(); return action; }
                // Everybody else goes first. A level that somebody started meanwhile wins.
                if (session.CampaignSeed.HasValue) { session.MovingTo = 0; SetChanging(false); return action; }
                if (now < moveFrom + 700 || session.Tracks.Count != 0 && now < moveBy) return -1;
                StartHop(false, false, session.NameOf(session.MovingTo) ?? "another player");
                return -1;
            }

            if (hop.Since < 0) { hop.Since = now; hop.Next = now + (hop.Host ? internet ? 300 : 900 : internet ? 4000 : 1500); }
            long since = now - hop.Since;
            if (action >= 0 && action != HubStation.Refresh)
            {
                // The player wants something else.
                bool leaves = action == HubStation.Disconnect;
                if (leaves || session == null) { groupCode = null; ForgetRoom(); return action; }
            }
            if (hop.Meet) return MeetAction(now, since);
            if (session != null)
            {
                if (guest)
                {
                    // Already standing in this Hub: no trip through the machine.
                    arrived = true;
                    if (!session.HasPage || session.Tracks.Count == 0) return -1;
                    EndHop("In the room again.");
                    return -1;
                }
                if (leads || session.LeaderHere) { EndHop(leads ? "The room is open at the leader's." : "This PC runs the room. The leader is here."); return -1; }
                if (since < LeaderMs) return -1;
                Debug.LogWarning("[Best host] The leader could not get in here.");
                noHop = true;
                hop.Host = false;
                hop.To = hop.Card.Title;
                session.DisconnectHub();
                StopSession();
                EpicNet.Leave();
                return -1;
            }
            message = hop.Host ? "Opening the room on your PC..." : hop.Back && leads ? "Opening your room again..." : $"Going along to {(hop.To == "" ? "the room" : hop.To + "'s PC")}...";
            if (discovery != null || entering || !NetworkIdle) return -1;
            if (hop.Host && !hop.Back && since > OpenMs) { hop.Host = false; noHop = true; Debug.LogWarning("[Best host] Could not open the room here."); }
            if (!hop.Host && leads && since > BackMs)
            {
                Debug.LogWarning("[Best host] The move did not work. The room opens here again.");
                noHop = true;
                hop.Host = hop.Back = true;
                hop.Since = now;
                return -1;
            }
            if (since > MoveMs) { groupCode = null; ForgetRoom(); message = "The room did not come back. Host or join again."; return -1; }
            if (now < hop.Next) return -1;
            hop.Next = now + (internet ? 5000 : 2000);
            if (hop.Host)
            {
                if (TrialShut) return -1;
                if (internet) EpicNet.NextCode = (hop.Card.Lookup, hop.Card.Selector);
                return internet ? (int)hop.Card.Kind : HubStation.Host;
            }
            groupCode = internet ? hop.Card.Lookup.ToString("D7") + hop.Card.Selector.ToString("D5") : hop.Card.Selector.ToString("D6");
            return HubStation.Join;
        }

        private void EndHop(string how)
        {
            Debug.Log($"[Best host] {how} It took {(clock.ElapsedMilliseconds - hop.Since) / 1000f:F1} s.");
            if (hop.Back) noHop = true;
            else if (!guest && !hop.Meet && session?.LeaderHere == true) movedHere = clock.ElapsedMilliseconds;
            hop = null;
            hopped = true;
            groupCode = null;
            moveBy = 0;
            SetChanging(false);
        }

        // The room list and friends know the room by its leader.
        private string RoomTitle => hop != null && hop.Card.Title != "" ? hop.Card.Title : OwnRoomName;

        // For the wrist menu.
        private string HostText()
        {
            if (session == null || session.Server || session.Tracks.Count == 0) return "";
            if (guest) return (session.NameOf(session.HostId) ?? "The other player") + "'s PC runs the game." + (session.MayPull ? " You lead the room. " : " ");
            return "Your PC runs the game." + (session.LeaderHere ? $" {session.NameOf(session.LeaderId) ?? "Another player"} leads the room. " : " ");
        }

        // No lever starts a level for one player while the room is on its way.
        private static bool NotWhileChanging() => !changing;
        private static void SetChanging(bool on)
        {
            changing = on;
            if (!on || changingPatch != null) return;
            changingPatch = new Harmony("lionmanofgod.coop.besthost");
            var stop = new HarmonyMethod(typeof(PresencePlugin), nameof(NotWhileChanging)) { priority = Priority.First };
            changingPatch.Patch(AccessTools.Method(typeof(FacilityPanel), "GoToFacility", new[] { typeof(FacilityRun.Config), typeof(FacilityGameMode) }), prefix: stop);
            changingPatch.Patch(AccessTools.Method(typeof(SosigGrinder), "GrindPlayer"), prefix: stop);
            changingPatch.Patch(AccessTools.Method(typeof(SandboxPanel), "GoToDestination"), prefix: stop);
        }

        // The settings that the host decides for everybody. The leader's count, wherever the room runs.
        private static readonly string[] sharedMods = { CampaignTravel.ShuffleId, "local.retubed.hitfeedback", "local.retubed.dispenserammo" };
        private static List<(ConfigFile File, ConfigEntryBase Entry)> RoomSettings()
        {
            var all = new List<ConfigEntryBase> { friendlyFire, LevelExtras.Guns, LevelExtras.Keepers, LevelExtras.Doors, RunSquads.On, RunSquads.Others };
            all.AddRange(RunSquads.Chances);
            all.Add(CampaignLevel);
            foreach (string id in sharedMods)
                if (Chainloader.PluginInfos.TryGetValue(id, out var mod) && mod.Instance)
                    all.AddRange(mod.Instance.Config.Keys.OrderBy(k => k.Section + "/" + k.Key, StringComparer.Ordinal).Select(k => mod.Instance.Config[k]));
            return all.Where(e => e != null).Select(e => (e.ConfigFile, e)).ToList();
        }

        private void TellSettings(long now)
        {
            if (now < nextSettings) return;
            nextSettings = now + 1000;
            var data = Encoding.UTF8.GetBytes(string.Join("\n", RoomSettings().Select(s => s.Entry.GetSerializedValue())));
            if (data.Length <= PoseSession.WordMost) session.SetWord(SettingsWord, data);
        }

        // This player's own values, while the leader's count. The files on disk keep these.
        private Dictionary<ConfigEntryBase, string> settingsBefore;
        private Dictionary<ConfigFile, bool> savesBefore;
        private byte[] settingsTaken;
        private void TakeSettings(byte[] data)
        {
            if (data == null || ReferenceEquals(data, settingsTaken)) return;
            settingsTaken = data;
            var values = Encoding.UTF8.GetString(data).Split('\n');
            var mine = RoomSettings();
            if (values.Length != mine.Count) { Debug.LogWarning($"[Best host] The leader has {values.Length} room settings, this PC {mine.Count}. Keeping its own."); return; }
            if (settingsBefore == null)
            {
                settingsBefore = mine.ToDictionary(s => s.Entry, s => s.Entry.GetSerializedValue());
                savesBefore = mine.Select(s => s.File).Distinct().ToDictionary(f => f, f => f.SaveOnConfigSet);
                foreach (var file in savesBefore.Keys) file.SaveOnConfigSet = false;
            }
            int changed = 0;
            for (int i = 0; i < values.Length; i++)
            {
                if (mine[i].Entry.GetSerializedValue() == values[i]) continue;
                mine[i].Entry.SetSerializedValue(values[i]);
                changed++;
            }
            Debug.Log($"[Best host] Goes by the leader's settings, {changed} differ.");
        }

        private void ReturnSettings()
        {
            settingsTaken = null;
            if (settingsBefore == null) return;
            foreach (var pair in settingsBefore) if (pair.Key.GetSerializedValue() != pair.Value) pair.Key.SetSerializedValue(pair.Value);
            foreach (var pair in savesBefore)
            {
                pair.Key.SaveOnConfigSet = pair.Value;
                // What the player changed meanwhile, such as the microphone.
                if (pair.Value) pair.Key.Save();
            }
            settingsBefore = null;
            savesBefore = null;
            Debug.Log("[Best host] This player's own settings count again.");
        }
    }
}
