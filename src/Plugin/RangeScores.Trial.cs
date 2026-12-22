using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class RangeScores
    {
        private bool fixture;
        private uint testedBay;
        private uint expectedRevision = 1;
        private long landedAt;
        private bool TravelTrial(long now, bool returning)
        {
            if (testedBay == 0)
            {
                if (Arriving()) return false;
                foreach (var bay in manager.bays)
                {
                    if (!bay || !bay.PlayerSpawnPoint || !manager.playerStartPoint ||
                        Vector3.Distance(bay.PlayerSpawnPoint.position, manager.playerStartPoint.position) < 4f) continue;
                    testedBay = (uint)bay.bayType + 1;
                    break;
                }
                if (testedBay == 0) throw new System.Exception("No distinct challenge bay in scene.");
            }
            uint target = returning ? 0u : testedBay;
            var anchor = Destination(target);
            var player = Singleton<Player>.I;
            if (!guest && session.BayRevision != expectedRevision)
            {
                uint previousGeneration = ShotGeneration;
                player.Teleport(anchor);
                if (previousGeneration == ShotGeneration)
                    throw new System.Exception("Bay teleport retained queued shots");
                if (session.Bay != target || session.BayRevision == 0)
                    throw new System.Exception("Native teleport was not published.");
            }
            if (session.BayRevision != expectedRevision || session.Bay != target || (guest && arrived != session.BayRevision))
                return false;
            var delta = player.Head.position - anchor.position;
            float distance = new Vector2(delta.x, delta.z).magnitude;
            if (distance > 2.5f || Mathf.Abs(delta.y) > 3 || (guest && distance < .5f))
            {
                if (now - lastCheck > 1500)
                {
                    Debug.Log($"[Sandbox] Waiting bay={target} head={player.Head.position} motor={player.transform.position} anchor={anchor.position} d={distance}");
                    lastCheck = now;
                }
                return false;
            }
            if (landedAt == 0) landedAt = now;
            if (now - landedAt < (guest ? 350 : 1300)) return false;
            landedAt = 0;
            Debug.Log($"[Sandbox] PASS {(returning ? "lobby return" : "bay arrival")} bay={target} offset={distance:F2}");
            expectedRevision++;
            return true;
        }

        private long lastCheck;
        private bool inBay, returned;
        private int step = -1;
        private long changedAt;

        // The regular trial resets and immediately fails the challenge. Let the
        // normal publisher and guest UI observe the reset before the next start.
        private uint previousScoreRevision;
        private int resetStep;
        private bool CheckScoreReset(long now)
        {
            var scene = manager.challengeSceneRunner;
            bool idle = resetStep == 1;
            int points = resetStep == 3 ? 11 : 0;
            uint revision = previousScoreRevision + (idle ? 1u : 2u);
            if (state.Revision != revision || state.Phase != (idle ? RangePhase.Idle : RangePhase.Running) ||
                state.Points != points || (!idle && state.Time <= 0)) return false;
            var expected = new RangeScore {
                Revision = revision, Phase = state.Phase, Points = points, Time = idle ? 0 : state.Time
            };
            if (!state.Equals(expected) || manager.scoreCard.gameObject.activeSelf)
                throw new System.Exception("Range reset retained prior score or result card.");
            if (guest)
            {
                if ((manager.scoreText && manager.scoreText.text != points.ToString()) ||
                    (idle && manager.timerText && manager.timerText.text != 0f.ToString("F2")))
                    throw new System.Exception("Guest range display did not follow the reset.");
            }
            else
            {
                if (scene.IsRunning == idle || scene.score != points || (idle && scene.totalTime != 0))
                    throw new System.Exception("Native challenge did not reset.");
                if (now - changedAt < 1200) return false;
                if (idle) scene.StartChallenge();
                else if (resetStep == 2) scene.AddScore(11);
                else scene.Reset();
            }
            changedAt = now;
            if (++resetStep <= 3) return false;
            resetStep = 0;
            Debug.Log($"[Sandbox] PASS score reset 37 idle=0 running=0 next=11 revisions={previousScoreRevision}/{previousScoreRevision+1}/{revision}");
            return true;
        }

        // Exercise the native cards with known scores without invoking solo submission.
        public bool CheckTrial(long now)
        {
            if (!manager || !manager.scoreCard) throw new System.Exception("Missing native scorecard.");
            if (step == 4)
            {
                if (!returned)
                {
                    if (!TravelTrial(now, true)) return false;
                    returned = true;
                    if (!guest) Change(RangePhase.Idle);
                }
                // Both peers must be back before the guest begins the shared pickup.
                return state.Phase == RangePhase.Idle;
            }
            if (!inBay)
            {
                if (!TravelTrial(now, false)) return false;
                if (expectedRevision == 2)
                {
                    // Move away locally, then require a new teleport to the same bay.
                    var lobby = manager.playerStartPoint;
                    Singleton<Player>.I.Teleport(lobby.position, lobby.forward);
                    return false;
                }
                Debug.Log("[Sandbox] PASS same bay restart");
                Debug.Log("[Sandbox] Practical courses=" + courses.Count);
                inBay = true;
            }
            if (!HitTrial(now) || !CourseTrial(now) || !SpinnerTrial(now) || !LayoutTrial(now)) return false;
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
                if (System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SCORE_RESET") == "1" &&
                    System.Environment.GetEnvironmentVariable("RETUBED_COOP_RANGE") == "small")
                {
                    previousScoreRevision = state.Revision;
                    resetStep = 1;
                    changedAt = now;
                }
                step = 0;
            }
            if (resetStep > 0 && step == 0 && !CheckScoreReset(now)) return false;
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
            return false;
        }
    }
}
