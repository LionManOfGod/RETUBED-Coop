using System.Collections;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class RangeScores : System.IDisposable
    {
        internal static uint ShotGeneration => active?.session.SandboxGeneration ?? 0;
        private static void InvalidateShots()
        {
            if (active == null || active.guest) return;
            active.session.InvalidateSandboxShots();
            active.nextTargets = 0;
        }

        private static RangeScores active;
        private readonly Harmony hooks = new Harmony("lionmanofgod.coop.range.scores");
        private readonly PoseSession session;
        private readonly Challenge_Manager manager;
        private readonly bool guest;
        private RangeScore state;
        private long next;
        private bool presented;

        public RangeScores(PoseSession session, bool guest)
        {
            this.session = session;
            this.guest = guest;
            manager = Object.FindFirstObjectByType<Challenge_Manager>(FindObjectsInactive.Include);
            active = this;
            BindCourses();
            hooks.Patch(AccessTools.Method(typeof(Player), "Teleport", new[] { typeof(Transform), typeof(bool) }),
                postfix: new HarmonyMethod(typeof(RangeScores), nameof(Teleported)));
            hooks.Patch(AccessTools.Method(typeof(global::Challenge), "Reset"),
                prefix: new HarmonyMethod(typeof(RangeScores), nameof(RetireTargets)));
            var type = typeof(Challenge_Manager);
            hooks.Patch(AccessTools.Method(type, "CompleteChallenge"),
                prefix: new HarmonyMethod(typeof(RangeScores), nameof(Complete)));
            hooks.Patch(AccessTools.Method(type, "FailChallenge"),
                prefix: new HarmonyMethod(typeof(RangeScores), nameof(Failed)));
            hooks.Patch(AccessTools.Method(type, "StartChallenge", System.Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(RangeScores), nameof(Start)));
            hooks.Patch(AccessTools.Method(type, "RestartCurrentChallenge"),
                prefix: new HarmonyMethod(typeof(RangeScores), nameof(Start)));
            hooks.Patch(AccessTools.Method(type, "AbandonChallenge"),
                prefix: new HarmonyMethod(typeof(RangeScores), nameof(Abandon)));
            hooks.Patch(AccessTools.Method(typeof(ChallengeScoreCard), "ShowIPSCInfo"),
                postfix: new HarmonyMethod(typeof(RangeScores), nameof(Details)));
        }

        private static bool Start(Challenge_Manager __instance)
        {
            if (active == null) return true;
            if (active.guest) return false;
            var def = __instance.CurrentChallengeDefinition;
            if (!def || !SceneSettings.Current || def.sceneDef != SceneSettings.Current.SceneDef) return false;
            active.Change(RangePhase.Idle);
            return true;
        }

        private void Change(RangePhase phase)
        {
            if (!guest && phase != RangePhase.Running) InvalidateShots();
            state = new RangeScore { Revision = state.Revision + 1, Phase = phase };
            next = 0;
        }

        private static bool Abandon()
        {
            if (active == null) return true;
            if (active.guest) return false;
            active.Change(RangePhase.Idle);
            return true;
        }

        private static bool Failed()
        {
            if (active == null) return true;
            if (active.guest) return false;
            active.Change(RangePhase.Failed);
            return true;
        }

        // Avoid the native solo leaderboard, profile rewards and work orders.
        private static bool Complete(Challenge_Manager __instance, string __0, float __1, float __2, float __3)
        {
            var c = active;
            if (c == null) return true;
            if (c.guest) return false;
            var def = __instance.CurrentChallengeDefinition;
            if (!def) return false;
            if (c.fixture && c.movingTrial && def == c.trial) c.ReportMotion("host completion");
            __instance.currentID = __0;
            c.Result((int)__1, __2, (int)__3, def.bronzeScore, def.silverScore, def.goldScore, def.isIpsec);
            if (c.fixture) return false;
            var routine = AccessTools.Method(typeof(Challenge_Manager), "TeleportAfterScoreCardDismissal");
            __instance.StartCoroutine((IEnumerator)routine.Invoke(__instance, new object[] { __instance.playerStartPoint }));
            return false;
        }

        private void Result(int points, float time, int total, int bronze, int silver, int gold, bool practical)
        {
            Change(practical ? RangePhase.Practical : RangePhase.Completed);
            state.Points = points;
            state.Time = time;
            state.Total = total;
            state.Bronze = bronze;
            state.Silver = silver;
            state.Gold = gold;
            if (!state.Valid) { Change(RangePhase.Failed); manager.scoreCard.ShowFailedCard(); return; }
            Show();
        }

        private static void Details(ChallengeScoreCard __instance, object[] __args)
        {
            var c = active;
            if (c == null || c.guest || c.state.Phase != RangePhase.Practical ||
                __instance != c.manager.scoreCard) return;
            var s = c.state;
            s.Shots = (int)__args[2];
            s.Missed = (int)__args[3];
            s.AHits = (int)__args[4];
            s.CHits = (int)__args[5];
            s.DHits = (int)__args[6];
            s.APercent = (float)__args[7];
            s.CPercent = (float)__args[8];
            s.DPercent = (float)__args[9];
            s.Reactive = (int)__args[10];
            s.NoShoot = (int)__args[11];
            s.MissedTargets = (int)__args[12];
            s.Outside = (int)__args[13];
            s.HitPoints = (int)__args[14];
            s.Penalties = (int)__args[15];
            s.APoints = (int)__args[16];
            s.CPoints = (int)__args[17];
            s.DPoints = (int)__args[18];
            if (s.Valid) c.state = s;
        }

        private void Show()
        {
            var card = manager.scoreCard;
            var s = state;
            if (s.Phase == RangePhase.Failed) { card.ShowFailedCard(); return; }
            bool practical = s.Phase == RangePhase.Practical;
            card.ShowCompletedCard(s.Points, s.Time, s.Total, s.Bronze, s.Silver, s.Gold, 0, practical);
            if (guest && practical)
                card.ShowIPSCInfo(s.Points, s.Time, s.Shots, s.Missed, s.AHits, s.CHits, s.DHits,
                    s.APercent, s.CPercent, s.DPercent, s.Reactive, s.NoShoot, s.MissedTargets,
                    s.Outside, s.HitPoints, s.Penalties, s.APoints, s.CPoints, s.DPoints);
        }

        public void Update(long now)
        {
            if (!manager || !manager.scoreCard || !manager.challengeRunner)
            {
                // A small range can have no target runner. A reset must
                // still reach the guest so free shooting remains available.
                if (!guest && session.SandboxGeneration != 0 && now >= nextTargets)
                {
                    session.PublishTargets(session.Targets, 0);
                    nextTargets = now + 250;
                }
                if (!manager || !manager.scoreCard) return;
            }
            UpdateTargets(now);
            if (guest)
            {
                FollowHost(now);
                if (!session.LatestScore.HasValue) return;
                var score = session.LatestScore.Value;
                if (presented && score.Revision == state.Revision && score.Phase != RangePhase.Running) return;
                if (score.Phase == RangePhase.Idle || score.Phase == RangePhase.Running)
                {
                    if (presented && state.Phase >= RangePhase.Failed && manager.scoreCard.gameObject.activeSelf)
                        manager.scoreCard.DismissCard();
                    if (manager.timerText) manager.timerText.text = score.Time.ToString("F2");
                    if (manager.scoreText) manager.scoreText.text = score.Points.ToString();
                }
                state = score;
                presented = true;
                if (state.Phase >= RangePhase.Failed) Show();
                return;
            }
            if (now < next) return;
            var scene = manager.challengeSceneRunner;
            var targets = manager.challengeRunner;
            bool practical = scene && scene.IsRunning;
            if ((practical || (targets && targets.IsRunning && targets.challengeDefinition)) && state.Phase < RangePhase.Failed)
            {
                if (state.Phase != RangePhase.Running) Change(RangePhase.Running);
                state.Time = practical ? scene.totalTime :
                    Mathf.Max(0, targets.challengeDefinition.targetTime - targets.totalTime);
                state.Points = (int)(practical ? scene.score : targets.score);
            }
            else if (state.Phase == RangePhase.Running) Change(RangePhase.Idle);
            if (state.Revision == 0) return;
            session.PublishScore(state);
            next = now + (state.Phase == RangePhase.Running ? 100 : 400);
        }

        public void Dispose()
        {
            ClearCourse();
            foreach (var disc in discs) if (disc) Object.Destroy(disc.gameObject);
            if (moving) ViewFade.FadeToColor(default, .2f);
            if (active == this) active = null;
            hooks.UnpatchSelf();
        }
    }
}
