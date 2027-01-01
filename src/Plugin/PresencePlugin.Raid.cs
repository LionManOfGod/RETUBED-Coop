using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using TMPro;
using Unity.Entities;
using UnityEngine;

namespace RetubedCoop
{
    // Host rules of a raid that need everybody's health, and what a raid shows.
    public sealed partial class PresencePlugin
    {
        private const int MarkMs = 120000, RaidHealAfterMs = 1000;
        private const float RaidHealPercent = 1, RaidHealUpTo = .2f;
        // Who hurt somebody of which squad, and until when that marks them.
        private readonly Dictionary<(ulong By, int Squad), long> grudges = new Dictionary<(ulong, int), long>();
        private readonly Dictionary<Squad.Member, (float Health, long At)> raidHurt = new Dictionary<Squad.Member, (float, long)>();
        private bool hostOut, hostExtracted, raidBound;
        // After a raid the host may play on for a long time before the Hub opens again.
        private const long RaidWaitMs = 3600000;
        private bool waitingForRaid;

        private ulong PlayerOf(Entity entity)
        {
            if (player && entity == player.AIEntity) return session.LocalId;
            foreach (var pair in targets) if (pair.Value.Id == entity) return pair.Key;
            return 0;
        }

        private FriendlyFire fairness;
        // Host: a hit between two players who are not to hurt each other. Other squads in a raid always can.
        private bool Spares(Entity attacker, Entity victim)
        {
            if (session == null || guest || session.FriendlyFire) return false;
            ulong by = PlayerOf(attacker), to = PlayerOf(victim);
            return by != 0 && to != 0 && by != to && session.SameSquad(by, to);
        }

        private void BindRaid()
        {
            if (raidBound || session == null) return;
            raidBound = true;
            session.RaiderLeft += OnRaiderLeft;
            session.RaidHostile = Hostile;
            RaidMode.IsPlayer = entity => session != null && PlayerOf(entity) != 0;
            RaidBots.Preys = RaidPreys;
            VoiceBank.Refresh();
            LagLog.Step("list of voices");
            BotVoice.Start();
            LagLog.Step("voice start");
            BotVoice.Spoken = SoundRelay.Speak;
            RaidBots.Share = item => { if (item) shared?.Register(item, true); };
            RaidBots.InHand = item => shared != null && shared.CurrentHolder(item, clock.ElapsedMilliseconds) != 0;
            squad.SameSide = null;
        }

        private void LeaveRaid()
        {
            if (!raidBound) return;
            raidBound = hostOut = hostExtracted = handing = hostLeaves = false;
            hostOutAt = 0;
            session.RaiderLeft -= OnRaiderLeft;
            session.RaidHostile = null;
            RaidMode.IsPlayer = null;
            RaidBots.Share = null;
            RaidBots.InHand = null;
            RaidBots.Preys = null;
            BotVoice.Spoken = null;
            BotVoice.Stop();
            standing.Clear();
            grudges.Clear();
            raidHurt.Clear();
            if (raidNote) Destroy(raidNote.transform.parent.gameObject);
            raidNote = null;
        }

        // Host: a player hurt another one.
        private void Grudge(ulong victim, Entity attacker)
        {
            if (guest || session == null) return;
            ulong by = PlayerOf(attacker);
            if (by == 0) foreach (var bots in AllBots) bots.Mark(attacker, SquadNumber(victim));
            if (by == 0 || !session.Raid || session.SameSquad(by, victim)) return;
            grudges[(by, session.SquadOf(victim))] = clock.ElapsedMilliseconds + MarkMs;
        }

        private bool Hostile(ulong viewer, ulong other) =>
            grudges.TryGetValue((other, session.SquadOf(viewer)), out long until) && clock.ElapsedMilliseconds < until;

        private Color32 TagColor(ulong id)
        {
            if (!session.Raid || session.Teammate(id)) return NameTag.Squad;
            bool marked = guest ? (session.MarkOf(id) & PoseSession.RaidMark.Hostile) != 0 : Hostile(session.LocalId, id);
            return marked ? NameTag.Marked : NameTag.Enemy;
        }

        private bool GotOut(ulong id) => session.Raid && (session.MarkOf(id) & PoseSession.RaidMark.Extracted) != 0;

        private void OnRaiderLeft(ulong id)
        {
            Debug.Log($"[Raid] Player {id} got out.");
            if (id != session.LocalId) return;
            hostOut = hostExtracted = true;
            session.MarkOwn(PoseSession.RaidMark.Extracted);
            StopGrind();
            KeepHands();
            local.Retire();
            Forget(id);
        }

        // Host, every frame. True once the raid is over.
        private bool TickRaid(long now)
        {
            if (guest || !session.Raid || !session.Playing) return false;
            squad.SameSide = session.SameSquad;
            foreach (var pair in targets)
                if (pair.Value.Member.Phase == Life.Out && !session.Released(pair.Key) && session.ReleaseRaider(pair.Key, false, now))
                    Debug.Log($"[Raid] Player {pair.Key} is dead.");
            if (session.Server && !hostOut)
            {
                hostOut = hostExtracted = true;
                session.MarkOwn(PoseSession.RaidMark.Extracted);
            }
            Boast(session.LocalId, local.Phase);
            foreach (var pair in targets) Boast(pair.Key, pair.Value.Member.Phase);
            if (!hostOut && local.Phase == Life.Out)
            {
                hostOut = true;
                session.MarkOwn(PoseSession.RaidMark.Dead);
                Debug.Log("[Raid] The host is dead and waits for the others.");
            }
            if (HandOver(now)) return false;
            // A player who lost the connection may come back while others still play.
            // Alone, the body would keep the raid open forever.
            if (!hostOut || session.StillInRaid.Any(id => !session.Parked(id)) || session.ReleasesPending(now)) return false;
            if (session.StillInRaid.Any() && ServerWaits(now)) return false;
            Debug.Log("[Raid] Everybody has left.");
            return session.EndRaid(now, hostExtracted);
        }

        // A bot who hurt somebody a moment ago has brought them down.
        private readonly HashSet<ulong> standing = new HashSet<ulong>();
        private void Boast(ulong id, Life phase)
        {
            if (phase == Life.Standing) { standing.Add(id); return; }
            if (!standing.Remove(id)) return;
            foreach (var bots in AllBots) bots.Boast(SquadNumber(id));
        }

        private void MendRaider(Squad.Member member, long now)
        {
            if (!raidHurt.TryGetValue(member, out var last) || member.Health < last.Health - .01f) last.At = now;
            last.Health = member.Health;
            raidHurt[member] = last;
            Mend(member, now - last.At >= RaidHealAfterMs ? RaidHealPercent : 0, RaidHealUpTo);
        }

        // Where players are who can still see something.
        private IEnumerable<RaidBots.Prey> RaidPreys()
        {
            if (!hostExtracted && player && player.Head && local.Phase == Life.Standing)
                yield return new RaidBots.Prey { Eye = player.Head.position, Look = player.Head.forward, Body = player.AIEntity, Id = session.LocalId, Hurt = local.Health < local.Maximum * .4f, Weak = local.Health < local.Maximum * .6f || !player.LeftInteractionHand.IsHoldingSomething && !player.RightInteractionHand.IsHoldingSomething };
            foreach (var pair in targets)
                if (!session.Released(pair.Key) && pair.Value.Member.Phase == Life.Standing && session.Tracks.TryGetValue(pair.Key, out var track))
                {
                    var head = track.Latest.Head;
                    yield return new RaidBots.Prey { Eye = pair.Value.HeadPosition, Look = new Quaternion(head.Qx, head.Qy, head.Qz, head.Qw) * Vector3.forward, Body = pair.Value.Id, Id = pair.Key, Hurt = pair.Value.Member.Health < pair.Value.Member.Maximum * .4f, Weak = pair.Value.Member.Health < pair.Value.Member.Maximum * .6f };
                }
        }

        private IEnumerable<Vector3> RaidEyes()
        {
            if (!hostExtracted && player && player.Head) yield return player.Head.position;
            foreach (var pair in targets)
                if (!session.Released(pair.Key)) yield return pair.Value.HeadPosition;
        }

        // Everybody sees it coming: the host starts a level, or changes friendly fire.
        private TextMeshProUGUI countNote;
        private void ShowCount(long now)
        {
            string text = "";
            if (session != null)
            {
                int level = session.LevelIn(now), fire = session.FireIn(now);
                if (level > 0) text = $"{(guest || campaign == null ? "The level" : campaign.CountedFor)} starts in {level}";
                if (fire > 0) text += (text == "" ? "" : "\n") + $"Friendly fire turns {(session.FireNext ? "on" : "off")} in {fire}";
            }
            if (text == "") text = MoveNote();
            ShowNote(ref countNote, text, .2f, "Co-op countdown");
        }

        private TextMeshProUGUI raidNote;
        private void ShowRaidNote()
        {
            string text = "";
            if (session.Raid && session.Playing && (guest || !session.Server))
            {
                if (raidExit != 0 && grind.On) text = $"Leaving in {Mathf.CeilToInt(grind.Left)}\nYou keep what you wear and hold.";
                else if (hostOut) text = (hostExtracted ? "You got out." : "You are dead.") + (hostLeaves ? "\nBack to the Hub in a moment." : "\nYour PC runs the raid until everyone else is out." +
                    (plan == null ? "" : "\nTo go now, leave the room on your wrist menu. The others then have to load again."));
                else if (session.ExitAlarm.State == 1) text = $"The last exit opens in {(session.ExitAlarm.Remaining + 999) / 1000}";
            }
            ShowNote(ref raidNote, text, .32f, "Co-op raid note");
        }

        // A line that follows the eyes.
        private void ShowNote(ref TextMeshProUGUI note, string text, float up, string name)
        {
            if (text == "") { if (note && note.enabled) note.enabled = false; return; }
            var head = Singleton<Player>.I ? Singleton<Player>.I.Head : null;
            if (!head) return;
            if (!note)
            {
                var board = new GameObject(name, typeof(RectTransform), typeof(Canvas));
                board.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
                board.transform.localScale = Vector3.one * .0011f;
                note = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
                note.rectTransform.SetParent(board.transform, false);
                note.rectTransform.sizeDelta = new Vector2(620, 120);
                note.alignment = TextAlignmentOptions.Center;
                note.fontSize = 34;
            }
            note.enabled = true;
            if (note.text != text) note.text = text;
            var place = note.transform.parent;
            var ahead = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
            if (ahead == Vector3.zero) return;
            place.position = Vector3.Lerp(place.position, head.position + ahead * 1.3f + Vector3.up * up, (place.position - head.position).sqrMagnitude > 9 ? 1 : 1 - Mathf.Exp(-6 * Time.unscaledDeltaTime));
            place.rotation = Quaternion.LookRotation(place.position - head.position);
        }
    }
}
