using System;
using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Each player comes out of the respawner in the other game, walks a circle, then talks
    // from further and further away.
    internal sealed partial class GunTrial
    {
        private readonly bool walks = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUNS") == "walk";
        internal static Action<ulong> TrialArrive;
        private const float CircleSpeed = 3, CircleRadius = 1.5f;
        private static readonly float[] Aways = { 0, 10, 30, 60 };
        private long walkAt, walkLog;
        private int shotsTaken, heardFar, quiet, frames, choppy;
        private float farPeak, peak, lowBounce, highBounce, headSlip, nearVolume, farVolume = 1;
        private float[] output;

        private PoseFrame Stroll(PoseFrame frame, long now)
        {
            if (walkAt == 0) return frame;
            float t = (now - walkAt) / 1000f;
            Vector3 shift = default;
            if (t > 6 && t < 12)
            {
                float turn = (t - 6) * CircleSpeed / CircleRadius;
                shift = new Vector3(Mathf.Cos(turn) - 1, 0, Mathf.Sin(turn)) * CircleRadius;
            }
            else if (t > 13 && t < 25) shift = Vector3.right * Aways[(int)((t - 13) / 3)];
            // A desktop head rests near the floor. This one stands.
            if (lift == 0) lift = Mathf.Max(0, Outlet().position.y - .25f - frame.Head.Y);
            shift.y = lift;
            TrackedPose Move(TrackedPose p) => new TrackedPose(p.X + shift.x, p.Y + shift.y, p.Z + shift.z, p.Qx, p.Qy, p.Qz, p.Qw);
            return new PoseFrame(frame.Sequence, frame.TimeMilliseconds, Move(frame.Head), Move(frame.LeftHand), Move(frame.RightHand));
        }

        private float lift;
        private Transform Outlet()
        {
            var machine = SosigExtruder.All.Where(m => m).OrderBy(m => (m.transform.position - player.Head.position).sqrMagnitude).First();
            return (Transform)AccessTools.Field(typeof(SosigExtruder), "extruderPosition").GetValue(machine);
        }

        private bool CheckWalk(long now)
        {
            var voice = ProximityVoice.Current;
            var view = View();
            if (view == null) return false;
            ulong other = session.Tracks.Keys.First();
            if (walkAt == 0)
            {
                walkAt = now;
                int sample = 0;
                voice.TrialSource = (pcm, at) =>
                {
                    for (int i = 0; i < pcm.Length; i++, sample++) pcm[i] = .25f * Mathf.Sin(2 * Mathf.PI * 2500 * sample / VoicePacket.Rate);
                    return true;
                };
                AudioListener.volume = .002f;
                output = new float[1024];
                if (!Object.FindFirstObjectByType<AudioListener>()) player.Head.gameObject.AddComponent<AudioListener>();
                PlayerView.Steps = EnemyView.Steps = 0;
                TrialArrive(other);
                return false;
            }
            float t = (now - walkAt) / 1000f;
            var place = Outlet();
            var picture = place.position + Vector3.down * .9f;
            var eye = picture + Vector3.ProjectOnPlane(place.forward, Vector3.up).normalized * 2.4f + Vector3.up * .3f;
            void Shoot(string name)
            {
                var focus = new GameObject("Trial focus").transform;
                focus.position = picture;
                StashPanel.Capture(eye, focus, name);
                Object.Destroy(focus.gameObject);
            }
            float[] moments = { .15f, .45f, .75f };
            if (view.Emerging && shotsTaken < 3 && view.Squeezed > moments[shotsTaken]) Shoot($"arrive-{++shotsTaken}.png");
            if (!view.Emerging && shotsTaken == 3 && t > 4) { shotsTaken++; Shoot("arrive-4.png"); }
            if (t > 6.5f && t < 12)
            {
                lowBounce = Mathf.Min(lowBounce, view.Bounce.y);
                highBounce = Mathf.Max(highBounce, view.Bounce.y);
                headSlip = Mathf.Max(headSlip, view.HeadSlip);
            }
            AudioListener.GetOutputData(output, 0);
            float power = output.Sum(x => x * x);
            // The other ear.
            AudioListener.GetOutputData(output, 1);
            float level = Mathf.Sqrt(Mathf.Max(power, output.Sum(x => x * x)) / output.Length) / AudioListener.volume;
            // Too quiet to hear, but above the level at which Unity stops mixing a sound.
            AudioListener.volume = .002f / Mathf.Max(.01f, voice.TrialVolume(other));
            peak = Mathf.Max(peak, level);
            frames++;
            if (level < .01f) quiet++;
            if (now - walkLog >= 1000)
            {
                walkLog = now;
                var head = session.Tracks[other].Latest.Head;
                var at = new Vector3(head.X, head.Y, head.Z);
                float away = Vector3.Distance(at, player.Head.position);
                Debug.Log($"[Walk] t={t:F0} away={away:F1} speech={voice.Level(other):F3} volume={voice.TrialVolume(other):F3} muffle={voice.TrialMuffle(other):F2} output={peak:F4} quiet={quiet}/{frames} skips={voice.TrialSkips(other)} speed={view.Drift:F2} steps={PlayerView.Steps} enemySteps={EnemyView.Steps}");
                if (t > 2 && away < 5 && quiet * 10 > frames) choppy++;
                if (away > 25) farPeak = peak;
                peak = quiet = frames = 0;
                if (t < 6) nearVolume = Mathf.Max(nearVolume, voice.TrialVolume(other));
                if (away > 25 && voice.Level(other) > .02f) { heardFar++; farVolume = Mathf.Min(farVolume, voice.TrialVolume(other)); }
            }
            if (t < 26) return false;
            foreach (float r in new[] { 2f, 5, 10, 20 })
                Debug.Log($"[Walk] muffling at {r} m: " + string.Join(" ", Enumerable.Range(0, 8).Select(i => ProximityVoice.Muffling(
                    player.Head.position + Quaternion.Euler(0, i * 45, 0) * Vector3.forward * r).ToString("F2"))));
            AudioListener.volume = 0;
            string sum = $"pictures={shotsTaken} enemySteps={EnemyView.Steps} steps={PlayerView.Steps} bounce={lowBounce:F3}..{highBounce:F3} head={headSlip:F4} near={nearVolume:F2} far={farVolume:F3} heardFar={heardFar} farPeak={farPeak:F4} choppy={choppy}";
            // Only the guest walks.
            if (shotsTaken < 4 || nearVolume < .3f || choppy > 1 || (EnemyView.Steps > 0) != guest || !guest && (PlayerView.Steps < 5 || highBounce - lowBounce < .01f || headSlip > .001f || heardFar < 3 || farPeak < .00002f || farPeak > .01f || farVolume <= 0 || farVolume > .08f))
                throw new InvalidOperationException("Walk trial " + sum);
            Debug.Log("[Walk] PASS " + sum);
            return true;
        }
    }
}
