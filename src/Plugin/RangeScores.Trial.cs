using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class RangeScores
    {
        private bool fixture;
        private int step = -1;
        private long changedAt;

        // Exercise the native cards with known scores without invoking solo submission.
        public bool CheckTrial(long now)
        {
            if (step == 4) return true;
            if (!manager || !manager.scoreCard) throw new System.Exception("Missing native scorecard.");
            var card = manager.scoreCard;
            if (step == -1)
            {
                if (!guest && changedAt == 0)
                {
                    var scene = manager.challengeSceneRunner;
                    scene.StartChallenge();
                    scene.AddScore(37);
                    changedAt = now;
                }
                if (state.Phase != RangePhase.Running || state.Points != 37 || state.Time <= 0) return false;
                if (!guest && now - changedAt < 1200) return false;
                if (!guest) manager.challengeSceneRunner.Reset();
                Debug.Log("[Sandbox] PASS running challenge clock and points");
                step = 0;
            }
            if (step == 0)
            {
                if (!guest)
                {
                    if (!Failed()) throw new System.Exception("Host cannot fail challenge.");
                    card.ShowFailedCard();
                }
                if (state.Phase != RangePhase.Failed) return false;
                if (!card.failedCard.activeSelf || card.dismissedCard) throw new System.Exception("Failure card missing.");
                card.DismissCard();
                changedAt = now;
                step++;
                return false;
            }
            if (step == 1)
            {
                if (now - changedAt < (guest ? 600 : 1200)) return false;
                if (!card.dismissedCard || card.gameObject.activeSelf) throw new System.Exception("Repeated result reopened card.");
                if (!guest) Result(80, 12.5f, 92, 50, 75, 90, false);
                step++;
            }
            if (step == 2)
            {
                if (state.Phase != RangePhase.Completed) return false;
                if (card.scoreText.text != "80" || card.totalScoreText.text != "92" ||
                    card.timeText.text != 12.5f.ToString("F2") || card.ipscCard.activeSelf)
                    throw new System.Exception("Standard score mismatch.");
                card.DismissCard();
                changedAt = now;
                step++;
                return false;
            }
            if (!guest && state.Phase != RangePhase.Practical && now - changedAt > 1200)
            {
                // Exercise the game's final time and hit-factor conversion with the solo path intercepted.
                var complete = AccessTools.Method(typeof(Challenge_Manager), "CompleteChallenge");
                if (active != this || !Harmony.GetPatchInfo(complete).Owners.Contains(hooks.Id))
                    throw new System.Exception("Missing co-op completion hook.");
                var scene = manager.challengeSceneRunner;
                var previous = manager.CurrentChallengeDefinition;
                var priorScene = scene.challengeDefinition;
                var priorId = manager.currentID;
                var def = ScriptableObject.CreateInstance<ChallengeDefinition>();
                def.isIpsec = true;
                def.bronzeScore = 1000;
                def.silverScore = 2500;
                def.goldScore = 3500;
                try
                {
                    fixture = true;
                    manager.CurrentChallengeDefinition = scene.challengeDefinition = def;
                    scene.CompleteChallenge(2.5f, 4f, 10);
                }
                finally
                {
                    fixture = false;
                    manager.CurrentChallengeDefinition = previous;
                    manager.currentID = priorId;
                    scene.challengeDefinition = priorScene;
                    Object.Destroy(def);
                }
                card.ShowIPSCInfo(10, 2.5f, 4, 1, 2, 0, 0, 100, 0, 0, 1, 0, 0, 0, 15, 5, 5, 4, 2);
            }
            if (state.Phase != RangePhase.Practical) return false;
            if (!card.ipscCard.activeSelf || card.totalScoreText.text != "4000" ||
                card.shotsfiredText.text != "Shots Fired: 4" || card.penaltiesText.text != "5 pts" ||
                card.apointsText.text != "2 = 10 pts" || card.hfText.text != 4f.ToString("F4"))
                throw new System.Exception("Practical score mismatch.");
            card.DismissCard();
            Debug.Log("[Sandbox] PASS failure, dismissal, standard and practical scores");
            step++;
            return true;
        }
    }
}
