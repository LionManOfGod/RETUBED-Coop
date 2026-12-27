using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using Unity.Entities;
using UnityEngine;

namespace RetubedCoop
{
    // GRatta's GameModes for a whole room. The host runs the match and its enemies. Everybody else plays the same mode with
    // the host's settings, their own gun, score and lives. Whoever reaches the goal first wins it for the room to see.
    internal static class SharedMatch
    {
        internal const int StateChannel = 2, OwnChannel = 3;
        private const string TimeUp = "Time is up";
        private static readonly string[] Personal = { "leftHanded", "sounds", "haptics" };
        private static readonly Harmony hooks = new Harmony("lionmanofgod.coop.gamemodes");
        private static Type plugin, gameMode, matchType, survival, feedback;
        private static bool patched, works;
        // Survival went by the clock until 0.2.8. Since then a round ends when its enemies are dead, and only the host has those.
        private static bool rounds;

        private static PoseSession session;
        private static bool guest, applying;
        private static Dictionary<ulong, RemoteTarget> targets;
        private static float nextTell;

        private sealed class Player { internal int Kills, Deaths, Gun; }
        private static readonly Dictionary<ulong, Player> scores = new Dictionary<ulong, Player>();
        // Host: the match that runs. Guest: the one that runs here, and the last one that ended here.
        private static int round = Environment.TickCount & 0xffffff, ended;
        private static bool over = true, everybody;
        private static ulong winner;
        private static string reason = "";
        private static readonly Dictionary<ulong, string[]> own = new Dictionary<ulong, string[]>();
        private static readonly Dictionary<ulong, Life> phases = new Dictionary<ulong, Life>();
        // Guest: what the host said.
        private static byte[] heard;
        private static readonly Dictionary<string, int> options = new Dictionary<string, int>();
        private static int counted, alive;
        // This player's own: a wish for the host, a match they say they won, and whether their lives are gone.
        private static uint asks;
        private static string asked = "", askedMode = "";
        private static int claim;
        private static bool gone;

        private static object Plugin => AccessTools.Field(plugin, "I").GetValue(null);
        private static object Current => works ? AccessTools.Field(plugin, "match").GetValue(Plugin) : null;
        private static T Get<T>(object of, string name) => (T)AccessTools.Property(of.GetType(), name).GetValue(of);
        private static void Put(object of, string name, object value) => AccessTools.Property(of.GetType(), name).SetValue(of, value);
        private static object Call(object of, string name, params object[] with) => AccessTools.Method(of.GetType(), name).Invoke(of, with);
        private static bool Active => works && session != null && session.Sandbox && session.Playing && !session.Returning;
        private static string ModeOf(object match) => Get<string>(Get<object>(match, "Mode"), "Id");
        internal static bool Running => Active && Current is { } match && Get<bool>(match, "Running");

        // For trials.
        internal static object TrialMatch => Current;
        internal static object TrialPlugin => works ? Plugin : null;
        internal static Type TrialSurvival => survival;
        internal static bool TrialRounds => rounds;
        internal static string TrialState => $"round={round} over={over} winner={winner:X} all={everybody} reason={reason} alive={alive} scores=" + string.Join(",", scores.Select(s => $"{s.Key:X}:{s.Value.Kills}/{s.Value.Deaths}/{s.Value.Gun}"));
        internal static ulong Winner => winner;
        internal static Player0 ScoreOf(ulong id) => scores.TryGetValue(id, out var s) ? new Player0(s.Kills, s.Deaths, s.Gun) : default;
        internal readonly struct Player0 { internal readonly int Kills, Deaths, Gun; internal Player0(int k, int d, int g) { Kills = k; Deaths = d; Gun = g; } }

        internal static void Arrive(PoseSession room, bool asGuest)
        {
            Patch();
            session = room;
            guest = asGuest;
        }

        internal static void Begin(Dictionary<ulong, RemoteTarget> players) => targets = players;

        internal static void Leave()
        {
            session = null;
            targets = null;
            scores.Clear();
            own.Clear();
            phases.Clear();
            options.Clear();
            heard = null;
            over = true;
            everybody = gone = false;
            winner = 0;
            reason = asked = askedMode = "";
            claim = counted = alive = 0;
        }

        private static void Patch()
        {
            if (patched) return;
            patched = true;
            var mod = MapMods.Mod("GameModes");
            if (mod == null) return;
            // A newer version may look different. Then everybody plays their own match, as without this.
            try
            {
                Type Named(string name) => mod.GetType("Gratta.GameModes." + name, true);
                HarmonyMethod Mine(string name) => new HarmonyMethod(typeof(SharedMatch), name);
                plugin = Named("GameModesPlugin");
                gameMode = Named("GameMode");
                matchType = Named("Match");
                survival = Named("Survival");
                feedback = Named("Feedback");
                var enemies = Named("Enemies");
                foreach (string name in new[] { "match", "starting", "options", "modeChoice" }) if (AccessTools.Field(plugin, name) == null) throw new MissingFieldException(name);
                rounds = AccessTools.DeclaredMethod(survival, "StartRound") != null;
                if (rounds) foreach (string name in new[] { "round", "waiting", "nextAt" }) if (AccessTools.Field(survival, name) == null) throw new MissingFieldException(name);
                hooks.Patch(AccessTools.Method(plugin, "StartMatch"), prefix: Mine(nameof(BeforeStart)), postfix: Mine(nameof(AfterStart)));
                hooks.Patch(AccessTools.Method(plugin, "EndMatch"), prefix: Mine(nameof(BeforeEnd)), postfix: Mine(nameof(AfterEnd)));
                hooks.Patch(AccessTools.Method(plugin, "OnGameEvent"), postfix: Mine(nameof(AfterEvent)));
                hooks.Patch(AccessTools.Method(plugin, "Resolve"), prefix: Mine(nameof(BeforeResolve)));
                hooks.Patch(AccessTools.Method(matchType, "Lose"), prefix: Mine(nameof(BeforeLose)));
                hooks.Patch(AccessTools.Method(survival, "OnTick"), prefix: Mine(nameof(BeforeTick)));
                hooks.Patch(AccessTools.Method(enemies, "Groups"), prefix: Mine(nameof(BeforeGroups)));
                if (rounds) hooks.Patch(AccessTools.Method(enemies, "Alive"), prefix: Mine(nameof(BeforeAlive)));
                foreach (var mode in (IEnumerable)AccessTools.Field(Named("Modes"), "All").GetValue(null))
                    if (AccessTools.DeclaredMethod(mode.GetType(), "Status") is { } status) hooks.Patch(status, postfix: Mine(nameof(AfterStatus)));
                works = true;
            }
            catch (Exception error)
            {
                hooks.UnpatchSelf();
                Debug.LogWarning("[Mods] Matches of GameModes are not shared: " + error.Message);
            }
        }

        private static bool BeforeStart()
        {
            if (!Active || applying || !guest) return true;
            Ask("start", Get<string>(Plugin, "ChosenMode"));
            return false;
        }

        private static void AfterStart()
        {
            if (!Active || guest || Current == null) return;
            round++;
            over = everybody = gone = false;
            winner = 0;
            reason = "";
            scores.Clear();
            Debug.Log($"[Mods] Match {round} of {ModeOf(Current)} begins for everybody.");
        }

        private static bool BeforeEnd(ref object __state)
        {
            if (!Active) return true;
            __state = Current;
            if (__state == null || applying || !guest) return true;
            // The host's clock says the same within a moment.
            if (Get<string>(__state, "Result") == TimeUp) { ended = round; return true; }
            if (Get<bool>(__state, "Victory")) { if (ModeOf(__state) != "survival") claim = round; }
            else if (Get<string>(__state, "Result") == null) Ask("end", "");
            return false;
        }

        private static void AfterEnd(object __state)
        {
            if (guest || __state == null || !Active || Current != null || over) return;
            over = true;
            reason = Get<string>(__state, "Result") ?? "";
            if (winner == 0 && Get<bool>(__state, "Victory"))
            {
                everybody = ModeOf(__state) == "survival";
                if (!everybody) winner = session.LocalId;
            }
            Debug.Log("[Mods] Match over: " + TrialState);
        }

        // Survival is lost once everybody's lives are gone.
        private static bool BeforeLose()
        {
            if (!Active || applying) return true;
            gone = true;
            return !guest && OthersGone();
        }

        private static bool OthersGone() => session.Tracks.Keys.All(id => own.TryGetValue(id, out var word) && word[4] == "1");

        // The host's game counts whom a guest shot.
        private static void AfterEvent(EventTracker.EventType type, object[] args)
        {
            if (!Active || guest || targets == null || type != EventTracker.EventType.Kill || args == null || args.Length < 2 || !(args[1] is DamageSource damage)) return;
            foreach (var pair in targets) if (pair.Value.Id == damage.entity) { Credit(pair.Key); return; }
        }

        private static void Credit(ulong id)
        {
            if (!(Current is { } match) || !Get<bool>(match, "Running")) return;
            if (id == session.LocalId) { Call(Plugin, "CountKill"); return; }
            Score(id).Kills++;
            int heal = (int)Call(match, "Number", "healOnKill");
            if (heal > 0) targets[id].Member.Heal(targets[id].Member.Maximum * heal / 100);
        }

        private static Player Score(ulong id)
        {
            if (!scores.TryGetValue(id, out var score)) scores.Add(id, score = new Player());
            return score;
        }

        private static bool BeforeResolve(string __1, ref int __result) => !Active || !guest || over || !options.TryGetValue(__1, out __result);
        // The host says when it is won.
        private static bool BeforeTick(object __0) => !Active || !guest ||
            !rounds && Get<float>(__0, "Elapsed") < AtLeastOne(__0, "waves") * System.Math.Max(5, AtLeastOne(__0, "waveSeconds")) - .5f;
        private static int AtLeastOne(object match, string key) => System.Math.Max(1, (int)Call(match, "Number", key));

        private static bool BeforeGroups(ref IEnumerable<Traverse> __result)
        {
            if (!Active || !guest) return true;
            __result = Enumerable.Empty<Traverse>();
            return false;
        }

        private static bool BeforeAlive(ref int __result)
        {
            if (!Active || !guest) return true;
            __result = alive;
            return false;
        }

        private static void AfterStatus(object __0, ref string __result)
        {
            if (!Active || __0 == null || !ReferenceEquals(__0, Current)) return;
            foreach (ulong id in session.Tracks.Keys)
            {
                if (session.IsServer(id)) continue;
                var score = Score(id);
                __result += $"\n{session.NameOf(id) ?? "Friend"}  {score.Kills} {(score.Kills == 1 ? "kill" : "kills")}" + (score.Gun > 0 ? $", gun {score.Gun}" : "");
            }
        }

        private static void Ask(string what, string mode)
        {
            asks++;
            asked = what;
            askedMode = mode ?? "";
        }

        // This player went down or came back.
        internal static void Died()
        {
            if (!Running) return;
            var match = Current;
            Put(match, "Deaths", Get<int>(match, "Deaths") + 1);
            Put(match, "Streak", 0);
            Call(Get<object>(match, "Mode"), "OnDeath", match);
        }

        internal static void CameBack()
        {
            if (Running) Call(Get<object>(Current, "Mode"), "OnRespawn", Current);
        }

        internal static void Update()
        {
            if (!Active || targets == null && !guest || Time.unscaledTime < nextTell) return;
            nextTell = Time.unscaledTime + .1f;
            if (guest) Follow(); else Lead();
        }

        private static int Gun(object match)
        {
            var mode = Get<object>(match, "Mode");
            return AccessTools.Property(mode.GetType(), "Step") is { } step && ModeOf(match) == "gungame" ? (int)step.GetValue(mode) + 1 : 0;
        }

        private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
        private static string Plain(string text) => new string((text ?? "").Where(c => c >= ' ').Take(120).ToArray());

        private static void Lead()
        {
            foreach (ulong id in session.Tracks.Keys.ToArray())
            {
                var data = session.WordOf(id, OwnChannel);
                if (data == null) continue;
                var word = Encoding.UTF8.GetString(data).Split('\t');
                if (word.Length != 7) continue;
                bool known = own.TryGetValue(id, out var before);
                own[id] = word;
                if (int.TryParse(word[5], out int deaths)) Score(id).Deaths = deaths;
                if (int.TryParse(word[6], out int gun)) Score(id).Gun = gun;
                if (word[0] != "0" && (!known || before[0] != word[0]))
                {
                    if (word[1] == "end") Call(Plugin, "EndMatch");
                    else if (word[1] == "start" && Current == null) Start(word[2]);
                }
                if (!over && word[3] == round.ToString() && Current is { } won)
                {
                    winner = id;
                    Put(won, "Result", (session.NameOf(id) ?? "Your friend") + " won");
                    Sound("Down", won);
                    Call(Plugin, "EndMatch");
                }
            }
            var match = Current;
            if (match != null && ModeOf(match) != "survival") CountFights(); else phases.Clear();
            if (match != null && gone && OthersGone())
            {
                applying = true;
                try { Call(match, "Lose", "everybody is out of lives."); }
                finally { applying = false; }
                match = null;
            }
            session.SetWord(StateChannel, Bytes(State(match)));
        }

        private static void Sound(string name, object match) => AccessTools.Method(feedback, name).Invoke(null, new[] { match });

        // Players who bring each other down, when the host lets them.
        private static void CountFights()
        {
            foreach (var pair in targets) Fell(pair.Key, pair.Value.Member.Phase, pair.Value.Id);
            Fell(session.LocalId, LocalPhase, Singleton<Footlong.Player>.I ? Singleton<Footlong.Player>.I.AIEntity : default);
        }

        internal static Life LocalPhase;

        private static void Fell(ulong id, Life phase, Entity body)
        {
            bool fell = phase == Life.Down && phases.TryGetValue(id, out var before) && before == Life.Standing;
            phases[id] = phase;
            if (!fell || !FriendlyFire.Last.TryGetValue(body, out var by) || by == body) return;
            if (Singleton<Footlong.Player>.I && by == Singleton<Footlong.Player>.I.AIEntity) { Credit(session.LocalId); return; }
            foreach (var pair in targets) if (pair.Value.Id == by) { Credit(pair.Key); return; }
        }

        private static T Of<T>(string field) => (T)AccessTools.Field(survival, field).GetValue(Get<object>(Current, "Mode"));

        private static string State(object match)
        {
            var text = new StringBuilder();
            bool waves = rounds && match != null && ModeOf(match) == "survival";
            bool waits = waves && Of<bool>("waiting");
            text.Append(string.Join("\t", round, over ? 1 : 0, match == null ? "" : ModeOf(match), waves ? Of<int>("round") : 0, waits ? 1 : 0,
                waits ? System.Math.Max(0, Mathf.CeilToInt(Of<float>("nextAt") - Time.time)) : 0,
                waves ? AccessTools.Method(survival.Assembly.GetType("Gratta.GameModes.Enemies"), "Alive").Invoke(null, null) : 0, winner, everybody ? 1 : 0, Plain(reason)));
            text.Append('\n');
            if (match != null)
            {
                var me = Score(session.LocalId);
                me.Kills = Get<int>(match, "Kills");
                me.Deaths = Get<int>(match, "Deaths");
                me.Gun = Gun(match);
                var map = AccessTools.Field(matchType, "Map").GetValue(match);
                var list = (IEnumerable)AccessTools.Field(AccessTools.Field(plugin, "options").FieldType, "Items").GetValue(AccessTools.Field(plugin, "options").GetValue(Plugin));
                foreach (var option in list)
                {
                    string key = (string)AccessTools.Field(option.GetType(), "Key").GetValue(option);
                    if (Personal.Contains(key) || text.Length > 800) continue;
                    text.Append(key).Append('=').Append(((int)Call(Plugin, "Resolve", map, key)).ToString(CultureInfo.InvariantCulture)).Append(';');
                }
            }
            text.Append('\n');
            foreach (var pair in scores.Where(s => s.Key == session.LocalId ? !session.Server : session.Tracks.ContainsKey(s.Key)))
                text.Append($"{pair.Key},{pair.Value.Kills},{pair.Value.Deaths},{pair.Value.Gun};");
            return text.ToString();
        }

        // With the mode the others play. This player's own choice in the menu stays.
        private static void Start(string mode)
        {
            var choice = (ConfigEntry<string>)AccessTools.Field(plugin, "modeChoice").GetValue(Plugin);
            var file = ((BaseUnityPlugin)Plugin).Config;
            string before = choice.Value;
            bool saves = file.SaveOnConfigSet;
            file.SaveOnConfigSet = false;
            applying = guest;
            try
            {
                choice.Value = mode;
                Call(Plugin, "StartMatch");
            }
            finally
            {
                applying = false;
                choice.Value = before;
                file.SaveOnConfigSet = saves;
            }
        }

        private static void Follow()
        {
            var data = session.WordOf(session.HostId, StateChannel);
            if (data != null && !ReferenceEquals(data, heard))
            {
                heard = data;
                Hear(Encoding.UTF8.GetString(data).Split('\n'));
            }
            var match = Current;
            session.SetWord(OwnChannel, Bytes(string.Join("\t", asks, asked, Plain(askedMode), claim, gone ? 1 : 0,
                match == null ? 0 : Get<int>(match, "Deaths"), match == null ? 0 : Gun(match))));
        }

        private static void Hear(string[] lines)
        {
            if (lines.Length != 3) return;
            var head = lines[0].Split('\t');
            if (head.Length != 10 || !int.TryParse(head[0], out int number) || !int.TryParse(head[3], out int wave) || !int.TryParse(head[5], out int left) ||
                !int.TryParse(head[6], out int standing) || !ulong.TryParse(head[7], out ulong best)) return;
            bool done = head[1] == "1";
            scores.Clear();
            foreach (string part in lines[2].Split(';'))
            {
                var score = part.Split(',');
                if (score.Length == 4 && ulong.TryParse(score[0], out ulong id) && int.TryParse(score[1], out int kills) && int.TryParse(score[2], out int deaths) && int.TryParse(score[3], out int gun))
                    scores[id] = new Player { Kills = kills, Deaths = deaths, Gun = gun };
            }
            alive = standing;
            if (!done)
            {
                options.Clear();
                foreach (string part in lines[1].Split(';'))
                {
                    int at = part.IndexOf('=');
                    if (at > 0 && int.TryParse(part.Substring(at + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)) options[part.Substring(0, at)] = value;
                }
                if (number != round || over && number != ended)
                {
                    round = number;
                    over = false;
                    gone = false;
                    counted = claim = 0;
                    winner = 0;
                    Start(head[2]);
                    Debug.Log($"[Mods] Plays match {round} of {head[2]} with the host: {Current != null}.");
                    if (Current == null) ended = round;
                }
                if (Current is { } match && Get<bool>(match, "Running"))
                {
                    for (int kills = Score(session.LocalId).Kills; counted < kills && Current != null; counted++) Call(Plugin, "CountKill");
                    if (rounds && ModeOf(match) == "survival") Wave(match, wave, head[4] == "1", left);
                }
                return;
            }
            if (over || number != round) { round = number; over = true; ended = number; return; }
            over = true;
            ended = number;
            winner = best;
            everybody = head[8] == "1";
            reason = head[9];
            if (!(Current is { } last)) return;
            bool won = everybody || winner == session.LocalId;
            if (everybody || winner == 0) Put(last, "Result", reason == "" ? null : reason);
            else if (!won) Put(last, "Result", (session.NameOf(winner) ?? "Your friend") + " won");
            bool rang = Get<bool>(last, "Victory");
            Put(last, "Victory", won);
            if (!rang && Get<string>(last, "Result") != null) Sound(won ? "Win" : "Down", last);
            applying = true;
            try { Call(Plugin, "EndMatch"); }
            finally { applying = false; }
            Debug.Log("[Mods] Match over: " + TrialState);
        }

        private static void Wave(object match, int wave, bool waits, int left)
        {
            var mode = Get<object>(match, "Mode");
            var waiting = AccessTools.Field(survival, "waiting");
            if (wave > Of<int>("round")) Call(mode, "StartRound", match, wave);
            if (waits && !(bool)waiting.GetValue(mode)) Sound("Up", match);
            waiting.SetValue(mode, waits);
            if (waits) AccessTools.Field(survival, "nextAt").SetValue(mode, Time.time + left);
        }
    }
}
