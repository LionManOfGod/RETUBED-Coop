using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;
using ActionType = Footlong.DoorControlButton.DoorAction;

namespace RetubedCoop
{
    internal sealed partial class FacilityDoors : IDisposable
    {
        private sealed class Entry
        {
            public Door Door;
            public DoorControlButton[] Buttons;
        }

        private readonly Entry[] entries;
        private readonly byte[] flags;
        private readonly Harmony patch = new Harmony("org.retubed.coop.doors");
        private static FacilityDoors active;
        private DoorControlButton remoteButton;
        private PoseSession session;
        private Dictionary<ulong, RemoteTarget> targets;
        private bool guest, trial, received, opened, done, closed, lockSeen, denied;
        private long now, nextSend, started, openedAt, lockedAt;
        private int selected = -1;
        private DoorControlButton trialButton;
        private static readonly System.Reflection.FieldInfo collider =
            AccessTools.Field(typeof(DoorControlButton), "buttonCol");

        private static Vector3 Position(DoorControlButton button)
        {
            var col = collider.GetValue(button) as Collider;
            return col ? col.bounds.center : button.transform.position;
        }

        public FacilityDoors(Action<int> add)
        {
            IndexLocks(add);
            IndexReaders(add);
            var controls = Object.FindObjectsByType<DoorControlButton>(FindObjectsSortMode.None);
            entries = Object.FindObjectsByType<Door>(FindObjectsSortMode.None)
                .OrderBy(d => d.transform.position.x).ThenBy(d => d.transform.position.y)
                .ThenBy(d => d.transform.position.z).ThenBy(d => d.transform.eulerAngles.y)
                .Select(d => new Entry { Door = d, Buttons = controls.Where(b => b.door == d &&
                    b.action <= ActionType.Toggle).ToArray() }).ToArray();
            if (entries.Length > PoseSession.MaxDoors)
                throw new InvalidOperationException("Too many facility doors.");
            flags = new byte[entries.Length];
            add(entries.Length);
            foreach (var entry in entries)
            {
                var t = entry.Door.transform;
                add(Mathf.RoundToInt(t.position.x * 100));
                add(Mathf.RoundToInt(t.position.y * 100));
                add(Mathf.RoundToInt(t.position.z * 100));
                add(Mathf.RoundToInt(t.eulerAngles.y));
                add(entry.Buttons.Length);
            }
            Debug.Log($"[Campaign] Doors={entries.Length} controls={entries.Sum(e => e.Buttons.Length)}");
        }

        public void Start(PoseSession network, bool isGuest, bool smoke, Dictionary<ulong, RemoteTarget> peers, SharedItems items)
        {
            session = network;
            targets = peers;
            guest = isGuest;
            trial = smoke;
            shared = items;
            StartReaders();
            testCards = trial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_CARD") == "1";
            if (testCards) PrepareCards();
            StartLocks(items);
            active = this;
            patch.Patch(AccessTools.Method(typeof(DoorControlButton), nameof(DoorControlButton.Press)),
                prefix: new HarmonyMethod(typeof(FacilityDoors), nameof(Press)));
            if (guest) session.DoorsReceived += Apply;
            else session.DoorPressed += Handle;
        }

        private static bool Press(DoorControlButton __instance)
        {
            var doors = active;
            if (doors == null || doors.remoteButton == __instance || __instance.Locked || !__instance.door) return true;
            for (int i = 0; i < doors.entries.Length; i++)
            {
                var entry = doors.entries[i];
                if (entry.Door != __instance.door) continue;
                if (!doors.guest) return doors.session.CanInteract(doors.session.LocalId);
                if (Array.IndexOf(entry.Buttons, __instance) >= 0)
                    doors.session.PressDoor(i, doors.now);
                return false;
            }
            return true;
        }

        private static Vector3 Point(TrackedPose p) => new Vector3(p.X, p.Y, p.Z);

        private void Handle(ulong player, int index, PoseFrame pose)
        {
            if (index >= entries.Length || !targets.TryGetValue(player, out var target) || !target.Active) return;
            var entry = entries[index];
            if (!entry.Door || !entry.Door.isActiveAndEnabled) return;
            if (entry.Door.IsLocked)
            {
                if (trial && selected == index && closed && lockSeen) denied = true;
                return;
            }
            DoorControlButton nearest = null;
            float best = .45f;
            foreach (var button in entry.Buttons)
            {
                if (!button || button.Locked || !button.isActiveAndEnabled) continue;
                var point = Position(button);
                if (Vector3.Distance(point, Point(pose.Head)) > 1.8f) continue;
                float distance = Mathf.Min(Vector3.Distance(point, Point(pose.LeftHand)),
                    Vector3.Distance(point, Point(pose.RightHand)));
                if (distance > best) continue;
                best = distance;
                nearest = button;
            }
            if (!nearest) return;
            if (trial)
            {
                selected = index;
                Debug.Log("[Campaign] Host accepted guest door press " + selected);
            }
            remoteButton = nearest;
            try { nearest.Press(); }
            finally { remoteButton = null; }
        }

        private void Apply(byte[] packet, int offset, int count)
        {
            if (count != entries.Length) return;
            received = true;
            for (int i = 0; i < entries.Length; i++)
            {
                var door = entries[i].Door;
                if (!door) continue;
                byte value = flags[i] = packet[offset + i];
                bool locked = (value & 2) != 0;
                if (door.CanLock && locked != door.IsLocked) door.SetLocked(locked);
                door.SetOpen((value & 1) != 0);
            }
        }

        public void Update(long time)
        {
            now = time;
            if (session == null) return;
            if (!guest && now >= nextSend)
            {
                nextSend = now + 100;
                for (int i = 0; i < entries.Length; i++)
                {
                    var door = entries[i].Door;
                    if (door) flags[i] = (byte)((door.IsNotOpen ? 0 : 1) | (door.IsLocked ? 2 : 0));
                }
                session.PublishDoors(flags, CaptureLocks());
                PublishReaders();
            }
            if (!trial || session.Tracks.Count == 0) return;
            if (done) { if (testPayment) CheckPayment(); else CheckCards(); return; }
            if (started == 0) started = now;
            if (now - started > 20000) throw new TimeoutException("Facility door trial stalled at " + selected);
            if (guest && selected < 0 && received)
            {
                for (int i = 0; i < entries.Length; i++)
                {
                    var entry = entries[i];
                    if (!entry.Door || !entry.Door.CanLock || !entry.Door.IsFullyClosed || flags[i] != 0 || entry.Buttons.Length != 1) continue;
                    var b = entry.Buttons[0];
                    if (b.Locked || !b.isActiveAndEnabled || b.action == ActionType.Close) continue;
                    selected = i;
                    trialButton = b;
                    Debug.Log("[Campaign] Guest selected door " + selected);
                    break;
                }
            }
            if (selected < 0) return;
            var test = entries[selected].Door;
            if (trialButton && now - started > 650)
            {
                trialButton.Press();
                trialButton = null;
            }
            if (!opened && test.IsFullyOpen && (flags[selected] & 1) != 0)
            {
                opened = true;
                openedAt = now;
                Debug.Log("[Campaign] Door fully open " + selected);
            }
            if (!opened) return;
            if (!closed)
            {
                if (!guest && now - openedAt > 900) test.Close();
                if (!test.IsFullyClosed || (flags[selected] & 1) != 0) return;
                Debug.Log("[Campaign] PASS guest open and host close door=" + selected);
                closed = true;
                if (!guest) test.Lock();
            }
            if (!test.IsFullyClosed || (flags[selected] & 1) != 0)
                throw new InvalidOperationException("Door reopened during lock check.");
            if (test.IsLocked && (flags[selected] & 2) != 0)
            {
                if (!lockSeen) { lockSeen = true; lockedAt = now; }
                // Send a direct request to exercise the host's check even though
                // the native guest button itself refuses input while locked.
                if (guest && !denied && now - lockedAt > 250) denied = session.PressDoor(selected, now);
                if (!guest && denied && now - lockedAt > 700) test.Unlock();
            }
            if (lockSeen && denied && !test.IsLocked && (flags[selected] & 2) == 0)
            {
                Debug.Log("[Campaign] PASS locked press rejected and unlocked door=" + selected);
                done = true;
            }
        }

        public bool Verified => done && !testPayment && !testCards;

        public PoseFrame Reach(PoseFrame frame)
        {
            if (done && guest && testPayment) return PayPose(frame);
            if (done && guest && testCards) return CardPose(frame);
            if (!trial || !guest || selected < 0 || done) return frame;
            var p = Position(entries[selected].Buttons[0]);
            var hand = new TrackedPose(p.x, p.y, p.z, 0, 0, 0, 1);
            var head = new TrackedPose(p.x, p.y + .45f, p.z + .4f, 0, 0, 0, 1);
            return new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, hand, hand);
        }

        public void Dispose()
        {
            if (session == null) return;
            session.DoorPressed -= Handle;
            session.DoorsReceived -= Apply;
            if (active == this) active = null;
            StopReaders();
            StopLocks();
            patch.UnpatchSelf();
            session = null;
        }
    }
}
