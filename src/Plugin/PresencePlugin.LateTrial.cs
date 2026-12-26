using System;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // The host sets out alone. A guest joins on the second level, with a knife from
        // the Hub, and both go on to the third.
        private int lateStep, lateStage;
        private bool lateWound;
        private long lateAt;
        private bool LateTrial => ownTrial == "late-host" || ownTrial == "late-guest";
        internal static bool LateHands;
        private const string LateKnife = "M3TrenchKnife";

        private int LatePress(long now)
        {
            if (EpicTrial && ownTrial == "late-host") return EpicPress(now);
            if (session != null || discovery != null || pendingLevel != null) return -1;
            if (ownTrial == "late-host") return ownStep == 0 ? HubStation.Host : -1;
            var actor = Singleton<Player>.I;
            if (now < 100000 || ownStep == 5 || !actor) return -1;
            LateHands = true;
            AvatarSource.PrepareDesktopHands(actor);
            var hand = actor.RightInteractionHand;
            hand.doNotDrop.Set(1);
            if (!hand.HoldingInteractable)
            {
                var def = ContentLoadManager.GetAssetsOfType<ItemDef>().First(d => d && d.name == LateKnife);
                hand.ForceGrab(Items.SpawnItem(def, hand.ControllerRefTransform().position, Quaternion.identity).GetComponent<Interactable>());
                ownAt = now + 1000;
            }
            if (now < ownAt) return -1;
            if (EpicTrial) return EpicPress(now);
            ownAt = now + 150;
            return TrialJoin[ownKey++ % TrialJoin.Length];
        }

        private void UpdateLateTrial(long now)
        {
            if (lateStep == 9) return;
            if (!guest)
            {
                if (lateStep == 0)
                {
                    if (!session.PartyReady || !session.HasPage) { lateAt = 0; return; }
                    if (session.Tracks.Count != 0) throw new InvalidOperationException("The guest came too early.");
                    if (lateAt == 0) lateAt = now + 14000;
                    if (now < lateAt) return;
                    campaign.StartOwnTrial();
                    lateStep = 1;
                    return;
                }
                if (!session.Playing) return;
                if (session.StageNumber == 0) { if (session.Tracks.Count == 0) campaign.AdvanceRestartTrial(); return; }
                if (session.StageNumber == 1)
                {
                    if (lateStep == 1 && !lateWound && session.Tracks.Count == 0)
                    {
                        // Wounds from before the guest comes.
                        var one = Singleton<AIManager>.I.sosigs.FirstOrDefault(s => s && !s.Dead && s.isActiveAndEnabled && s.team != AIManager.Team.Friendly && s.body && s.body.links.Length == EnemySnapshot.LinkCount);
                        if (one) { lateWound = true; ShootInTrial(one.body.links[2], -one.body.links[2].transform.forward); Debug.Log($"[Wounds] Shot {one.name} before the guest came, passed on {WoundRelay.Sent}."); }
                    }
                    if (session.Tracks.Count == 0) { lateAt = now + 12000; return; }
                    if (lateStep == 1) { Debug.Log($"[OwnTrial] PASS late-host let a new player into level 2. {RoomText()}"); lateStep = 2; }
                    if (now >= lateAt) campaign.AdvanceRestartTrial();
                    return;
                }
                if (session.Tracks.Count == 0) { lateAt = now + 5000; return; }
                if (now < lateAt) return;
                Debug.Log("[OwnTrial] PASS late-host went on with the new player.");
            }
            else
            {
                if (!session.Playing || session.Tracks.Count == 0) { lateAt = now + 3000; return; }
                if (now < lateAt) return;
                // Enemies are few on some maps and arrive one by one.
                if (lateStep == 0 && enemies.Count == 0 && now < lateAt + 40000) return;
                if (lateStep == 0)
                {
                    var held = player.RightInteractionHand.HoldingInteractable;
                    float away = SosigExtruder.All.Where(m => m).Min(m => (m.transform.position - player.Head.position).magnitude);
                    Debug.Log($"[OwnTrial] late-guest stage={session.StageNumber} holds={held} machine={away:F1} m enemies={enemies.Count} health={player.CurrentHealth}/{player.MaxHealth} wallet={session.LocalBalance}");
                    if (session.StageNumber == 0) throw new InvalidOperationException("The guest came in on the first level.");
                    if (!held || !held.name.Contains(LateKnife)) throw new InvalidOperationException("The Hub knife did not come along.");
                    if (away > 8 || enemies.Count == 0) throw new InvalidOperationException("The guest is not in the running level.");
                    Debug.Log("[OwnTrial] PASS late-guest is in the running level with its own gear.");
                    lateStage = session.StageNumber;
                    lateStep = 1;
                    return;
                }
                if (session.StageNumber == lateStage) return;
                if (lateStep == 1 && EnemyReplication.OldWounds == 0) throw new InvalidOperationException("The wounds from before did not come.");
                Debug.Log("[OwnTrial] PASS late-guest went on to the next level.");
                if (lateStep == 1) { lateStep = 2; lateAt = now + 4000; return; }
            }
            lateStep = 9;
            FinishAloneTrial();
        }
    }
}
