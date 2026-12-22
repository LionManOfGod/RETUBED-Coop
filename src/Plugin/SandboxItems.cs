using System.Collections.Generic;
using HarmonyLib;
using Footlong;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed class SandboxItems : System.IDisposable
    {
        private readonly SandboxSpawners devices;
        private readonly RangeScores scores;
        private SandboxHandback handback;
        public void Dispose()
        {
            try { handback?.Dispose(); }
            finally { scores.Dispose(); devices.Dispose(); }
        }
        private readonly SharedItems shared;
        private readonly bool guest;
        private readonly List<SpawnedItem> spawned;
        private long scanAt, granted;
        private uint pistol;
        private TrackedPose start;

        public SandboxItems(SharedItems shared, bool guest, bool trial, CombatItems items, Player player,
            PoseSession session, Dictionary<ulong, RemoteTarget> targets)
        {
            this.shared = shared;
            this.guest = guest;
            foreach (var root in Object.FindObjectsByType<SerializableObjectRoot>(FindObjectsSortMode.None))
                if (root) Bind(root.gameObject);
            if (!guest) spawned = (List<SpawnedItem>)AccessTools.Field(typeof(Items), "_spawnedObjects")
                .GetValue(Singleton<Items>.I);
            Debug.Log("[Sandbox] Initial shared objects=" + shared.Count);
            scores = new RangeScores(session, guest);
            devices = new SandboxSpawners(session, items, shared, guest, targets);
            if (trial && !guest)
                HandoffTrial.TravelPistol(items, player.Head.position + new Vector3(.6f, 0, .6f));
        }

        // Only loose physical roots. Child attachments and installed magazines travel with their gun.
        private void Bind(GameObject root)
        {
            if (!root || !root.activeInHierarchy || !root.TryGetComponent<Interactable>(out var item) ||
                !item.throwable || !item.virtualRigidbody || !item.Rigidbody || item.Rigidbody.isKinematic ||
                item.IsCompoundBody || item.IsBeingHeld || !item.Root || item.Root.IsBeingHeld ||
                (item.virtualRigidbody.parent && item.virtualRigidbody.parent.root != item.virtualRigidbody) ||
                (item.throwable.Storable && item.throwable.Storable.IsInStorage) ||
                item.GetComponentInParent<Player>() || item.GetComponentInParent<Sosig>()) return;
            if (guest) item.Root.gameObject.SetActive(false);
            else shared.Deploy(item);
        }

        public void Update(long now)
        {
            scores.Update(now);
            devices.Update(now);
            if (guest || now < scanAt) return;
            scanAt = now + 350;
            foreach (var entry in spawned) Bind(entry.Instance);
        }

        public PoseFrame Reach(PoseFrame frame, long now)
        {
            if (devices.TrialPose(frame, out var reach)) return reach;
            if (pistol == 0) return frame;
            float lift = granted == 0 ? 0 : .4f * Mathf.Clamp01((now - granted) / 600f);
            var head = new TrackedPose(start.X, start.Y + .65f, start.Z, 0, 0, 0, 1);
            var hand = new TrackedPose(start.X, start.Y + lift, start.Z, 0, 0, 0, 1);
            return shared.Request(new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, hand, hand), false, handback == null);
        }

        private bool passed, lifted;
        private long checkStart;
        public void Check(PoseSession session, long now)
        {
            if (passed) return;
            if (checkStart == 0) checkStart = now;
            if (now - checkStart > 85000)
                throw new System.TimeoutException($"Sandbox pickup failed items={shared.Count} pistol={pistol} granted={granted}");
            if (handback != null)
            {
                if (handback.Check(session,shared,now)) FinishTrial(session,now);
                return;
            }
            if (lifted)
            {
                if (scores.SharedShotTrial(shared, pistol, now)) FinishTrial(session, now);
                return;
            }
            // The shared-fire fixture can start a new round on the host
            // before the guest finishes checking the lifted pistol.
            if (granted == 0 && (!devices.CheckTrial(now) || !scores.CheckTrial(now))) return;
            foreach (var s in shared.States())
            {
                if (!HandoffTrial.Equipped(s) || (pistol != 0 && pistol != s.Id)) continue;
                if (guest && (!shared.HasMagazineView(s.Id) || !shared.HasAttachmentView(s.Id))) continue;
                if (granted == 0)
                {
                    pistol = s.Id;
                    start = s.Pose;
                    if (s.Owner == 0 || (guest ? s.Owner != session.LocalId : s.Owner == session.LocalId)) return;
                    granted = now;
                    Debug.Log("[Sandbox] Guest owns pistol " + pistol);
                }
                if (s.Owner == 0 || s.Pose.Y < start.Y + .22f || now - granted < (guest ? 1000 : 500)) return;
                Debug.Log("[Sandbox] PASS guest lifted equipped pistol " + pistol);
                lifted = true;
                if (System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HANDBACK") == "1" &&
                    System.Environment.GetEnvironmentVariable("RETUBED_COOP_RANGE") == "small")
                {
                    handback = new SandboxHandback(session,shared,s,guest);
                    return;
                }
                if (scores.SharedShotTrial(shared, pistol, now)) FinishTrial(session, now);
                return;
            }
        }

        private void FinishTrial(PoseSession session, long now)
        {
            passed = true;
            if (!guest) return;
            var wrist = Object.FindFirstObjectByType<WristMenuScenePage>(FindObjectsInactive.Include);
            if (wrist) wrist.Btn_ReturnToHub();
            else session.PullExit(now, true);
            Debug.Log("[Sandbox] Return requested via " + (wrist ? "wrist menu" : "session"));
        }
    }
}
