using System;
using System.Collections;
using System.Linq;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // A raid with three: the host and one guest are a squad, the other guest is their enemy. The enemy dies and
        // goes home alone, the squad leaves one after the other, and all three meet in the Hub again.
        private void UpdateTrioRaidTrial(long now)
        {
            if (soundFault != null) throw new InvalidOperationException("Trio trial: " + soundFault);
            if (trioStarted) return;
            if (!session.CampaignSeed.HasValue)
            {
                if (guest || !session.PartyReady || !session.HasPage || session.Tracks.Count != 2) { trioAt = 0; return; }
                if (trioAt == 0) { trioAt = now + 14000; Config.SaveOnConfigSet = false; friendlyFire.Value = false; raidBots.Value = false; }
                if (now < trioAt) return;
                trioAt = now + 90000;
                RaidNeed(campaign.LaunchRaid(PoseSession.RaidSquads.Pairs, 5), "it did not start");
                return;
            }
            if (!session.Playing || session.Tracks.Count != 2) return;
            // Nobody presses anything on the Hub's screen from here on: the mod brings them together by itself.
            trioStarted = homeLeft = true;
            StartCoroutine(Guarded(Nested(TrioRaid())));
        }

        private bool InHub => session != null && !session.CampaignSeed.HasValue && session.HasPage;

        private IEnumerator TrioRaid()
        {
            Tell("here", session.LocalId.ToString());
            foreach (string role in new[] { "host", "guest", "third-guest" }) yield return Await(role, "here", 150);
            yield return Rest(8);
            ulong host = Other("host"), one = Other("guest"), two = Other("third-guest");
            var others = session.Tracks.Keys.ToArray();
            var mates = others.Where(session.Teammate).ToArray();
            var foes = others.Except(mates).ToArray();
            foreach (ulong id in others) Debug.Log($"[Trio] {id} squad={session.SquadOf(id)} away={(At(session.Tracks[id].Latest.Head) - player.Head.position).magnitude:F0} m");
            RaidNeed(session.Raid && (mates.Length == 1 ? foes.Length == 1 : mates.Length == 0 && foes.Length == 2), $"{mates.Length} friends and {foes.Length} enemies");
            RaidNeed(mates.All(m => (At(session.Tracks[m].Latest.Head) - player.Head.position).magnitude < 15), "the friend starts far away");
            RaidNeed(foes.All(f => (At(session.Tracks[f].Latest.Head) - player.Head.position).magnitude > 25), "an enemy starts close by");
            RaidNeed(mates.All(m => TagColor(m).Equals(NameTag.Squad)) && foes.All(f => !TagColor(f).Equals(NameTag.Squad)), "a tag has the wrong color");
            RaidPass($"entered the raid with {mates.Length} friends and {foes.Length} enemies");
            Tell("alone", mates.Length == 0 ? "yes" : "no");
            foreach (string role in new[] { "host", "guest", "third-guest" }) yield return Await(role, "alone");
            ulong lonely = Said("guest", "alone") == "yes" ? one : Said("third-guest", "alone") == "yes" ? two : host;
            RaidNeed(lonely != host, "the host is alone");
            ulong friend = lonely == one ? two : one;
            string lonelyRole = lonely == one ? "guest" : "third-guest", friendRole = lonely == one ? "third-guest" : "guest";
            if (session.LocalId == host) yield return RaidLeader(lonely, friend, lonelyRole, friendRole);
            else if (session.LocalId == lonely) yield return RaidEnemy();
            else yield return RaidFriend(lonely, lonelyRole);
            yield return Until(() => InHub && session.Tracks.Count == 2, "not all three are in the Hub again", 150);
            RaidPass("meets both others in the Hub again");
            Tell("home");
            foreach (string role in new[] { "host", "guest", "third-guest" }) yield return Await(role, "home", 120);
            yield return Rest(guest ? 1 : 5);
            FinishAloneTrial();
        }

        private IEnumerator RaidLeader(ulong lonely, ulong friend, string lonelyRole, string friendRole)
        {
            float full = targets[friend].Health;
            targets[friend].RecordHit(player.AIEntity, 5);
            RaidNeed(targets[friend].Health == full, "a friend was hurt");
            targets[friend].RecordHit(targets[lonely].Id, 5);
            RaidNeed(targets[friend].Health < full, "an enemy did no harm");
            RaidPass("lets the enemy hurt the friend, but nobody their own squad");
            yield return Await(friendRole, "sees red");
            targets[lonely].RecordHit(targets[friend].Id, targets[lonely].Member.Maximum * 2);
            yield return Until(() => (session.MarkOf(lonely) & PoseSession.RaidMark.Dead) != 0, "the enemy is not marked dead", 60);
            yield return Await(lonelyRole, "went home", 150);
            yield return Await(friendRole, "sees the end");
            RaidNeed(session.Playing && !session.Returning && session.Raid, "the raid ended for everybody");
            RaidPass("plays on after the enemy went home");
            Tell("go");
            yield return Until(() => (session.MarkOf(friend) & PoseSession.RaidMark.Extracted) != 0, "the friend never got out", 120);
            RaidNeed(session.Playing && !session.Returning, "the raid ended with the friend");
            RaidPass("sees the friend get out and stays");
            StandAt(campaign.Raid.TrialExit(false));
            yield return Rest(6);
            Pull(campaign.Raid.TrialExit(false));
        }

        private IEnumerator RaidEnemy()
        {
            yield return Until(() => session != null && !session.CampaignSeed.HasValue, "it is not back in the Hub", 150);
            RaidPass("died and is in the Hub while the others play");
            yield return Until(() => session != null && hop == null && InHub && gathered && !guest, "did not open the Hub for the others", 60);
            RaidPass("opened the Hub for the others");
            // Longer than the shops' own patience.
            yield return Rest(35);
            RaidNeed(session != null && session.Tracks.Count == 0, "it no longer waits for the raid");
            RaidPass("still waits for the others after 35 s");
            Tell("went home");
        }

        private IEnumerator RaidFriend(ulong lonely, string lonelyRole)
        {
            yield return Until(() => TagColor(lonely).Equals(NameTag.Marked), "the one who hurt this squad is not red", 30);
            RaidPass("sees in red who hurt it");
            Tell("sees red");
            yield return Until(() => (session.MarkOf(lonely) & PoseSession.RaidMark.Dead) != 0, "it does not know that the enemy is dead", 60);
            yield return Await(lonelyRole, "went home", 150);
            yield return Rest(2);
            RaidNeed(session.Playing && session.Raid, "the raid ended");
            RaidPass("plays on after the enemy went home");
            Tell("sees the end");
            yield return Await("host", "go");
            StandAt(campaign.Raid.TrialExit(false));
            yield return Rest(6);
            Pull(campaign.Raid.TrialExit(false));
            yield return Until(() => session != null && !session.CampaignSeed.HasValue, "it is not back in the Hub", 150);
            RaidPass("got out before the host");
        }
    }
}
