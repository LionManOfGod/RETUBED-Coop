using System.Collections.Generic;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Course = Footlong.PracticalShootingChallenge;

namespace RetubedCoop
{
    internal sealed partial class RangeScores
    {
        private readonly Dictionary<uint,Course> courses = new Dictionary<uint,Course>();
        private Course course;
        private PracticalChallengeHandPanel panel;

        private int PanelFlags()
        {
            if (!panel) return 0;
            return (panel.gameObject.activeSelf ? 1 : 0) |
                (panel.startPage && panel.startPage.activeSelf ? 2 : 0) |
                (panel.timerPage && panel.timerPage.activeSelf ? 4 : 0) |
                (panel.endPage && panel.endPage.activeSelf ? 8 : 0);
        }

        private float PanelProgress() => panel && panel.leftTimerImage ? panel.leftTimerImage.fillAmount : 0;

        private void ApplyPanel(int flags, float progress)
        {
            if (!panel) return;
            void ShowPage(GameObject obj, int bit)
            {
                bool visible = (flags & bit) != 0;
                if (obj && obj.activeSelf != visible) obj.SetActive(visible);
            }
            // The physical entrance barrier is a child of this object.
            ShowPage(panel.gameObject,1);
            ShowPage(panel.startPage,2);
            ShowPage(panel.timerPage,4);
            ShowPage(panel.endPage,8);
            if (panel.leftTimerImage) panel.leftTimerImage.fillAmount = progress;
            if (panel.rightTimerImage) panel.rightTimerImage.fillAmount = progress;
        }
        private ComplexTarget[] paper;
        private PopTarget[] steel;
        private BreakableProp[] plates;
        private readonly List<Transform> spinners = new List<Transform>();
        private int StageTargets => paper.Length + steel.Length + spinners.Count + plates.Length;
        private uint[] glows;
        private uint courseId, coursePhase;
        private readonly Stack<System.Action> restoreCourse = new Stack<System.Action>();

        private void BindCourses()
        {
            foreach (var c in Object.FindObjectsByType<Course>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (c.challengeDefinition) courses[CourseId(c)] = c;
            foreach (var method in new[] { "Setup", "StartChallenge", "EndChallenge", "DisableChallenge" })
                hooks.Patch(AccessTools.Method(typeof(Course), method),
                    prefix: new HarmonyMethod(typeof(RangeScores), nameof(HostCourse)));
            hooks.Patch(AccessTools.Method(typeof(Course), "StartChallenge"),
                postfix: new HarmonyMethod(typeof(RangeScores), nameof(StartedCourse)));
            hooks.Patch(AccessTools.Method(typeof(Course), "Setup"),
                postfix: new HarmonyMethod(typeof(RangeScores), nameof(Prepared)));
            hooks.Patch(AccessTools.Method(typeof(Course), "DisableChallenge"),
                postfix: new HarmonyMethod(typeof(RangeScores), nameof(Disabled)));
            hooks.Patch(AccessTools.Method(typeof(BreakableProp), "Reset"),
                postfix: new HarmonyMethod(typeof(RangeScores), nameof(ResetPlate)));
            // Projectile dispatch uses the explicit interface method. Blocking Break
            // alone would leave damage from the guest's local projectile in health.
            var allowDamage = new HarmonyMethod(typeof(RangeScores), nameof(AllowBreak));
            foreach (var method in new[] { "OnHit", "TakeDamage", "Break" })
                hooks.Patch(AccessTools.Method(typeof(BreakableProp), method), prefix: allowDamage);
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(BreakableProp)))
                if (method.Name.EndsWith(".OnHit", System.StringComparison.Ordinal) ||
                    method.Name.EndsWith(".BluntHit", System.StringComparison.Ordinal))
                    hooks.Patch(method, prefix: allowDamage);
            hooks.Patch(AccessTools.Method(typeof(PopTarget), "OnHit"),
                prefix: new HarmonyMethod(typeof(RangeScores), nameof(SteelHit)));
            hooks.Patch(AccessTools.Method(typeof(PracticalChallengeHandPanel), "Update"),
                prefix: new HarmonyMethod(typeof(RangeScores), nameof(HostCourse)));
            // The solo reset enumerates and destroys every firearm and magazine in the scene.
            hooks.Patch(AccessTools.Method(typeof(Course), "ResetPlayerKit"),
                prefix: new HarmonyMethod(typeof(RangeScores), nameof(SoloKit)));
            hooks.Patch(AccessTools.Method(typeof(Course), "GiveKit"),
                prefix: new HarmonyMethod(typeof(RangeScores), nameof(IssueKit)));
        }

        private static bool HostCourse() => active == null || !active.guest;
        // Native Hide mode restores mass and visibility but leaves depleted health.
        private static void ResetPlate(BreakableProp __instance, ref float ___health, float ___maxHealth)
        {
            if (active != null && __instance.GetComponentInParent<Course>()) ___health = ___maxHealth;
        }

        private static bool AllowBreak(BreakableProp __instance) =>
            active == null || !active.guest || !__instance.GetComponentInParent<Course>();
        private static bool SteelHit(PopTarget __instance) =>
            active == null || !active.guest || !active.course || __instance.GetComponentInParent<Course>() != active.course;
        private static bool SoloKit() => active == null;
        private static uint CourseId(Course c)
        {
            uint hash = 2166136261;
            foreach (char ch in c.challengeDefinition.name) hash = unchecked((hash ^ ch)*16777619);
            return hash;
        }

        private static void StartedCourse(Course __instance)
        {
            if (active != null && !active.guest && __instance.running && active.course == __instance)
                InvalidateShots();
        }

        private static void Prepared(Course __instance)
        {
            if (active != null && !active.guest) active.SelectCourse(__instance);
        }

        private static void Disabled(Course __instance)
        {
            if (active != null && !active.guest && active.course == __instance) active.ClearCourse();
        }

        private void ClearCourse()
        {
            // SelectCourse clears the previous setup even if the new course is identical.
            if (!guest) InvalidateShots();
            while (restoreCourse.Count > 0) restoreCourse.Pop()();
            course = null;
            panel = null;
            courseId = coursePhase = 0;
            courseKit = 0;
        }

        private void Remember(Transform t)
        {
            bool wasActive = t.gameObject.activeSelf;
            restoreCourse.Push(() => { if (t) t.gameObject.SetActive(wasActive); });
            var p = t.localPosition;
            var q = t.localRotation;
            var scale = t.localScale;
            restoreCourse.Push(() => { if (t) { t.SetLocalPositionAndRotation(p,q); t.localScale = scale; } });
        }

        private void SelectCourse(Course c)
        {
            ClearCourse();
            course = c;
            panel = c.GetComponentInChildren<PracticalChallengeHandPanel>(true);
            courseId = CourseId(c);
            nextTargets = 0;
            paper = c.GetComponentsInChildren<ComplexTarget>(true);
            steel = c.GetComponentsInChildren<PopTarget>(true);
            plates = c.GetComponentsInChildren<BreakableProp>(true);
            spinners.Clear();
            foreach (var plate in plates)
            {
                var joint = plate.GetComponent<Joint>();
                var hub = joint && joint.connectedBody ? joint.connectedBody : plate.transform.parent.GetComponent<Rigidbody>();
                if (hub && !spinners.Contains(hub.transform)) spinners.Add(hub.transform);
            }
            if (!guest) return;
            foreach (var hub in spinners) Freeze(hub);
            foreach (var plate in plates) Freeze(plate.transform);
            glows = new uint[paper.Length];
            if (c.doorLaser)
            {
                var laser = c.doorLaser;
                var original = laser.ActiveType;
                restoreCourse.Push(() => { if (laser) laser.SetActiveGrid(original); });
            }
            if (panel)
            {
                var flags = PanelFlags();
                var progress = PanelProgress();
                restoreCourse.Push(() => ApplyPanel(flags,progress));
            }
            foreach (var obj in c.gosToEnable) Toggle(obj, true);
            foreach (var obj in c.gosToDisableAfterStart) Toggle(obj, true);
            foreach (var p in paper)
            {
                Remember(p.transform);
                p.Reset();
                restoreCourse.Push(() => { if (p) p.Reset(); });
            }
            foreach (var s in steel)
            {
                var rb = s.GetComponent<Rigidbody>();
                bool kinematic = rb.isKinematic, enabled = s.enabled;
                rb.isKinematic = true;
                s.enabled = false;
                restoreCourse.Push(() => {
                    if (rb) rb.isKinematic = kinematic;
                    if (s) { s.scored = false; s.enabled = enabled; }
                });
                Remember(s.transform);
            }
        }

        private void Freeze(Transform t)
        {
            var body = t.GetComponent<Rigidbody>();
            if (body)
            {
                bool kinematic = body.isKinematic;
                body.isKinematic = true;
                restoreCourse.Push(() => { if (body) body.isKinematic = kinematic; });
            }
            Remember(t);
        }

        private void Toggle(GameObject obj, bool on)
        {
            if (!obj) return;
            bool old = obj.activeSelf;
            restoreCourse.Push(() => { if (obj) obj.SetActive(old); });
            obj.SetActive(on);
        }

        internal static bool InRange => active != null;

        internal static void GuestShot(Vector3 eye)
        {
            var r = active;
            if (r == null || r.guest || !r.course || !r.course.running || !r.manager.challengeSceneRunner.IsRunning) return;
            var c = r.course;
            bool outside = true;
            foreach (var bounds in (ChallengeBounds[])AccessTools.Field(typeof(Course),"bounds").GetValue(c))
                if (bounds && bounds.IsInside(eye)) { outside = false; break; }
            void Increment(string field)
            {
                var f = AccessTools.Field(typeof(Course),field);
                f.SetValue(c,(int)f.GetValue(c)+1);
            }
            Increment("shotsFired");
            if (outside) Increment("shotsOOB");
            AccessTools.Field(typeof(Course),"timeOfLastShot").SetValue(c,r.manager.challengeSceneRunner.totalTime);
        }
    }
}
