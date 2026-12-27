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
            BotVoice.Start();
            BotVoice.Spoken = SoundRelay.Speak;
            RaidBots.Share = item => { if (item) shared?.Register(item, true); };
            squad.SameSide = null;
        }

        private void LeaveRaid()
        {
            if (!raidBound) return;
            raidBound = hostOut = hostExtracted = false;
            session.RaiderLeft -= OnRaiderLeft;
            session.RaidHostile = null;
            RaidMode.IsPlayer = null;
            RaidBots.Share = null;
            RaidBots.Preys = null;
            BotVoice.Spoken = null;
            BotVoice.Stop();
            standing.Clear();
            foreach (var tag in botTags.Values) tag.Dispose();
            botTags.Clear();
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

        private readonly Dictionary<RaidBots.Bot, BotTag> botTags = new Dictionary<RaidBots.Bot, BotTag>();
        internal int BotTagsShown;
        private void ShowBotTags()
        {
            BotTagsShown = 0;
            var viewer = Singleton<Player>.I;
            if (session != null && !session.Playing || !viewer || !viewer.Head) return;
            var eye = viewer.Head.position;
            int own = SquadNumber(session?.LocalId ?? 0);
            if (guest && session != null)
            {
                if (enemies == null) return;
                foreach (var view in enemies.Bots)
                {
                    view.ShowTag(eye, (view.BotLook >> (8 + own) & 1) != 0 ? NameTag.Marked : NameTag.Enemy);
                    if (view.Tagged) BotTagsShown++;
                }
                return;
            }
            foreach (var bot in AllBots.SelectMany(b => b.Members))
            {
                botTags.TryGetValue(bot, out var tag);
                if (!bot.Alive || !bot.Body.isActiveAndEnabled || (bot.Body.transform.position - eye).sqrMagnitude > NameTag.Readable * NameTag.Readable) { tag?.Hide(); continue; }
                if (tag == null) botTags[bot] = tag = new BotTag();
                var body = bot.Body.body;
                var head = body.links[3].transform;
                tag.Show(head, body.skeleton, () => body.GetComponentsInChildren<SosigSkinner>(true)[0].Renderer, 1, () => body.wearing.Where(w => w && w.hardAttaches != null)
                    .SelectMany(w => w.hardAttaches).Where(p => p.attachObject && (int)p.link == 3).SelectMany(p => p.attachObject.GetComponentsInChildren<Renderer>()),
                    bot.Name, eye, (bot.Look >> (8 + own) & 1) != 0 ? NameTag.Marked : NameTag.Enemy);
                if (tag.Shown) BotTagsShown++;
            }
        }

        private bool GotOut(ulong id) => session.Raid && (session.MarkOf(id) & PoseSession.RaidMark.Extracted) != 0;

        private void OnRaiderLeft(ulong id)
        {
            Debug.Log($"[Raid] Player {id} got out.");
            if (id != session.LocalId) return;
            hostOut = hostExtracted = true;
            session.MarkOwn(PoseSession.RaidMark.Extracted);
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
                yield return new RaidBots.Prey { Eye = player.Head.position, Look = player.Head.forward, Id = session.LocalId, Hurt = local.Health < local.Maximum * .4f, Weak = local.Health < local.Maximum * .6f || !player.LeftInteractionHand.IsHoldingSomething && !player.RightInteractionHand.IsHoldingSomething };
            foreach (var pair in targets)
                if (!session.Released(pair.Key) && pair.Value.Member.Phase == Life.Standing && session.Tracks.TryGetValue(pair.Key, out var track))
                {
                    var head = track.Latest.Head;
                    yield return new RaidBots.Prey { Eye = pair.Value.HeadPosition, Look = new Quaternion(head.Qx, head.Qy, head.Qz, head.Qw) * Vector3.forward, Id = pair.Key, Hurt = pair.Value.Member.Health < pair.Value.Member.Maximum * .4f, Weak = pair.Value.Member.Health < pair.Value.Member.Maximum * .6f };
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
            ShowNote(ref countNote, text, .2f, "Co-op countdown");
        }

        private TextMeshProUGUI raidNote;
        private void ShowRaidNote()
        {
            string text = "";
            if (session.Raid && session.Playing && (guest || !session.Server))
            {
                if (hostOut) text = (hostExtracted ? "You got out." : "You are dead.") + "\nThe raid ends when everyone else has left.";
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
