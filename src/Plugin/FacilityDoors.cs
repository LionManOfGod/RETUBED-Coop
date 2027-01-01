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
            // Guest: what its own press should bring, until the host says so.
            public bool Ahead;
            public long AheadTill;
        }

        private readonly Entry[] entries;
        private readonly byte[] flags;
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.doors");
        private static FacilityDoors active;
        private DoorControlButton remoteButton;
        private PoseSession session;
        private Dictionary<ulong, RemoteTarget> targets;
        private bool guest, trial, received, opened, done, closed, lockSeen, denied;
        private long now, nextSend, started, openedAt, lockedAt;
        private int selected = -1, selectedControl;
        private DoorControlButton trialButton;
        private DoorControlButton secondButton;
        private int secondCalls, neighborCalls, rejectedControl;
        private long controlRejectedAt;
        private static readonly System.Reflection.FieldInfo collider =
            AccessTools.Field(typeof(DoorControlButton), "buttonCol");

        internal static Vector3 Position(DoorControlButton button)
        {
            var col = collider.GetValue(button) as Collider;
            return col ? col.bounds.center : button.transform.position;
        }

        private static string ControlKey(DoorControlButton button, bool tieBreak = false)
        {
            // Index the static transform once, independently of physics and collider state.
            // Keep sibling indices local to the door's branch, excluding scene root order.
            var t = button.transform;
            var p = Vector3Int.RoundToInt(t.position * 100);
            var f = Vector3Int.RoundToInt(t.forward * 100);
            string key = FormattableString.Invariant($"{(int)button.action}:{p.x},{p.y},{p.z}:{f.x},{f.y},{f.z}");
            if (!tieBreak) return key;
            string path = "";
            for (var node = t; node && !button.door.transform.IsChildOf(node); node = node.parent)
            {
                int sibling = node.parent ? node.GetSiblingIndex() : 0;
                path = FormattableString.Invariant($"/{node.name}[{sibling}]") + path;
            }
            int component = Array.IndexOf(t.GetComponents<DoorControlButton>(), button);
            return FormattableString.Invariant($"{key}:{path}#{component}");
        }

        // Animated doors, such as those of the train, never stand quite still. Quarter
        // metres and eighth turns are the same in every game, hundredths are not.
        private static (int, int, int, int) Spot(Transform t) => (Mathf.RoundToInt(t.position.x * 4), Mathf.RoundToInt(t.position.y * 4),
            Mathf.RoundToInt(t.position.z * 4), Mathf.RoundToInt(t.eulerAngles.y / 45) & 7);
        private static void AddSpot(Action<int> add, Transform t)
        {
            var (x, y, z, turn) = Spot(t);
            add(x); add(y); add(z); add(turn);
        }

        internal DoorPieces Pieces { get; private set; }
        internal int Count => entries.Length;
        internal Door At(int index) => entries[index].Door;
        public FacilityDoors(Action<int> add)
        {
            IndexLocks(add);
            IndexReaders(add);
            var controls = Object.FindObjectsByType<DoorControlButton>(FindObjectsSortMode.None);
            entries = Object.FindObjectsByType<Door>(FindObjectsSortMode.None)
                .OrderBy(d => Spot(d.transform)).ThenBy(d => d.name, StringComparer.Ordinal)
                .ThenBy(d => d.transform.position.x).ThenBy(d => d.transform.position.y).ThenBy(d => d.transform.position.z)
                .Select(d => new Entry { Door = d }).ToArray();
            if (entries.Length > PoseSession.MaxDoors)
                throw new InvalidOperationException("Too many facility doors.");
            flags = new byte[entries.Length];
            add(entries.Length);
            foreach (var entry in entries)
            {
                // Only ambiguous controls need a hierarchy tie-break. Scene
                // decorations can otherwise change unrelated sibling indices.
                var candidates = controls.Where(b => b.door == entry.Door && b.action <= ActionType.Toggle).ToArray();
                var buttons = candidates.GroupBy(b => ControlKey(b),StringComparer.Ordinal)
                    .SelectMany(group => group.Select(b => new { Button = b, Key = candidates.Length == 1 ?
                        ((int)b.action).ToString(System.Globalization.CultureInfo.InvariantCulture) :
                        group.Count() == 1 ? group.Key : ControlKey(b,true) }))
                    .OrderBy(b => b.Key, StringComparer.Ordinal).ToArray();
                if (buttons.Length > 256 || buttons.Select(b => b.Key).Distinct().Count() != buttons.Length)
                    throw new InvalidOperationException("Cannot uniquely address facility door controls.");
                entry.Buttons = buttons.Select(b => b.Button).ToArray();
                var t = entry.Door.transform;
                AddSpot(add, t);
                add(entry.Buttons.Length);
                foreach (var button in buttons)
                {
                    add(button.Key.Length);
                    foreach (char c in button.Key) add(c);
                }
            }
            Debug.Log($"[Campaign] Doors={entries.Length} controls={entries.Sum(e => e.Buttons.Length)} multi={entries.Count(e => e.Buttons.Length > 1)}");
        }

        private int hooked;
        // One part for each call. False once all of them are there.
        internal bool Ready(bool asGuest)
        {
            switch (hooked++)
            {
                case 0: Hush.Start(patch, asGuest); return true;
                case 1: if (!asGuest) GrenadeSense.Start(patch); return true;
                case 2: if (!asGuest) TwinGuns.Start(patch); return true;
                case 3: if (!asGuest) Mercy.Start(patch); return true;
                default: hooked = 4; return false;
            }
        }

        internal DoorPieces ReleasePieces()
        {
            var retained = Pieces;
            Pieces = null;
            return retained;
        }

        internal void RestorePieces(DoorPieces retained)
        {
            if (retained == null) return;
            if (entries.Length != retained.All.Length || !entries.Select(e => e.Door).SequenceEqual(retained.All.Select(e => e.Door)))
                throw new InvalidOperationException("Door order changed during takeover.");
            Pieces = retained;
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
            if (trial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TWO_BUTTONS") == "1")
                AddTrialControl();
            active = this;
            DoorSmash.Spared = RaidMode.Alarmed;
            DoorDamage.Start(false);
            if (Pieces != null) Pieces.SwitchSession(network, isGuest);
            else Pieces = new DoorPieces(entries.Select(e => e.Door).ToArray(), network, isGuest, !isGuest && (network.Raid || LevelExtras.Doors.Value), PresencePlugin.DoorForced);
            for (int i = 0; i < entries.Length; i++) Pieces.All[i].Controls = entries[i].Buttons;
            FindCaptive();
            patch.Patch(AccessTools.Method(typeof(DoorControlButton), nameof(DoorControlButton.Press)),
                prefix: new HarmonyMethod(typeof(FacilityDoors), nameof(Press)));
            while (Ready(guest)) { }
            if (guest) session.DoorsReceived += Apply;
            else session.DoorPressed += Handle;
        }

        private void AddTrialControl()
        {
            // Install only after the real layout has been agreed. Never clone the
            // original object's colliders, renderers, events or scene scripts.
            int index = Array.FindIndex(entries, e => e.Door && e.Door.CanLock && !e.Door.IsLocked &&
                e.Door.IsFullyClosed && e.Buttons.Length == 1 && e.Buttons[0].action == ActionType.Open &&
                e.Buttons[0].isActiveAndEnabled && !e.Buttons[0].Locked);
            if (index < 0) throw new InvalidOperationException("Two-button trial requires an unlocked Open button.");
            var entry = entries[index];
            var original = entry.Buttons[0];
            var obj = new GameObject("Coop trial toggle");
            obj.transform.position = Position(original) + Vector3.right * .3f;
            secondButton = obj.AddComponent<DoorControlButton>();
            secondButton.door = entry.Door;
            secondButton.action = ActionType.Toggle;
            secondButton.onPress = new UnityEngine.Events.UnityEvent();
            secondButton.onPress.AddListener(() => secondCalls++);
            var type = typeof(DoorControlButton);
            var renderers = AccessTools.Field(type, "renderers");
            renderers.SetValue(secondButton, Array.CreateInstance(renderers.FieldType.GetElementType(), 0));
            var sound = AccessTools.Field(type, "pressSound");
            sound.SetValue(secondButton, sound.GetValue(original));
            AccessTools.Field(type, "soundTransform").SetValue(secondButton, obj.transform);
            entry.Buttons = new[] { original, secondButton }.OrderBy(b => ControlKey(b), StringComparer.Ordinal).ToArray();
            Debug.Log($"[Campaign] Two-button fixture door={index} neighbor=0 control=1");
        }

        private static bool Press(DoorControlButton __instance)
        {
            var doors = active;
            if (!DoorPieces.MayPress(__instance)) return false;
            if (doors != null && doors.secondButton && __instance != doors.secondButton &&
                __instance.door == doors.secondButton.door) doors.neighborCalls++;
            bool calls = RaidMode.Alarmed(__instance.door);
            if (doors == null || doors.remoteButton == __instance || __instance.Locked && !calls || !__instance.door) return true;
            if (calls && !doors.guest && doors.session.CanInteract(doors.session.LocalId)) RaidMode.Touched(__instance.door);
            for (int i = 0; i < doors.entries.Length; i++)
            {
                var entry = doors.entries[i];
                if (entry.Door != __instance.door) continue;
                if (!doors.guest) return doors.session.CanInteract(doors.session.LocalId);
                int ordinal = Array.IndexOf(entry.Buttons, __instance);
                if (ordinal >= 0 && doors.session.PressDoor(i, doors.now, ordinal)) { ShowPress(__instance); doors.GoAhead(entry, __instance); }
                return false;
            }
            return true;
        }

        // The door moves at once under the guest's own hand. The host still decides: without its yes the door goes back.
        private void GoAhead(Entry entry, DoorControlButton button)
        {
            var door = entry.Door;
            if (trial || door.IsLocked || DoorSmash.Is(door) || DoorPieces.Moved(door) || !button.handOnly) return;
            entry.Ahead = button.action == ActionType.Open || button.action == ActionType.Toggle && door.IsNotOpen;
            entry.AheadTill = now + 700;
            door.SetOpen(entry.Ahead);
        }

        private static Vector3 Point(TrackedPose p) => new Vector3(p.X, p.Y, p.Z);

        private void Handle(ulong player, int address, PoseFrame pose)
        {
            int index = address & 0xffff, ordinal = address >> 16;
            if (index >= entries.Length || !targets.TryGetValue(player, out var target) || !target.Active) return;
            var entry = entries[index];
            if (!entry.Door || !entry.Door.isActiveAndEnabled || (uint)ordinal >= entry.Buttons.Length) return;
            if (entry.Door.IsLocked)
            {
                if (Vector3.Distance(Position(entry.Buttons[ordinal]), Point(pose.Head)) <= 2.5f) RaidMode.Touched(entry.Door);
                if (trial && selected == index && selectedControl == ordinal && closed && lockSeen) denied = true;
                return;
            }
            var button = entry.Buttons[ordinal];
            if (!button || !DoorPieces.MayPress(button)) return;
            if (secondButton)
            {
                var neighbor = entry.Buttons[0];
                if (button != secondButton || neighbor.Locked || !neighbor.isActiveAndEnabled ||
                    Vector3.Distance(Position(neighbor), Point(pose.LeftHand)) >=
                    Vector3.Distance(Position(button), Point(pose.RightHand)))
                    throw new InvalidOperationException("Expected the other hand closer to an eligible neighbor.");
            }
            if (!button || button.door != entry.Door || button.action > ActionType.Toggle ||
                !button.isActiveAndEnabled) return;
            if (button.Locked)
            {
                if (secondButton && opened)
                {
                    rejectedControl++;
                    controlRejectedAt = now;
                }
                return;
            }
            var point = Position(button);
            // Without a hand on it, the guest hit the button with a shot or a thrown item.
            // The host's copy of that shot can hit it too, and one press must stay one.
            bool thrown = !button.handOnly && !trial;
            if (thrown && (bool)pressDelay(button)) return;
            if (thrown) pressDelay(button).Set(.5f);
            else if (Vector3.Distance(point, Point(pose.Head)) > 1.8f ||
                Mathf.Min(Vector3.Distance(point, Point(pose.LeftHand)),
                    Vector3.Distance(point, Point(pose.RightHand))) > .45f) return;
            if (trial && releasePending && done)
                ObserveReleasePress(player,index,ordinal);
            else if (trial)
            {
                selected = index;
                selectedControl = ordinal;
                Debug.Log($"[Campaign] Host accepted guest door press {selected} control={ordinal} action={button.action}");
            }
            remoteButton = button;
            try { button.Press(); }
            finally { remoteButton = null; }
        }

        private void Apply(byte[] packet, int offset, int count, CaptiveSnapshot snapshot)
        {
            if (count != entries.Length) return;
            if (coldReplay) ObserveColdSnapshot(packet,offset,snapshot);
            if (OfficeRelease) ObserveOfficeSnapshot(snapshot);
            confirmed |= mixedRescue ? DelayMixedRelease(snapshot.Freed) : snapshot.Freed;
            leaving |= snapshot.Leaving & confirmed;
            bool first = !received;
            received = true;
            for (int i = 0; i < entries.Length; i++)
            {
                var door = entries[i].Door;
                if (!door) continue;
                byte value = flags[i] = packet[offset + i];
                bool locked = (value & 2) != 0;
                if (door.CanLock && locked != door.IsLocked) door.SetLocked(locked);
                Hush.Set(door, (value & 4) != 0);
                if ((value & 8) != 0 && !DoorSmash.Is(door)) DoorSmash.Break(door, DoorSmash.Through(door) * ((value & 16) != 0 ? 1 : -1), !first);
                bool open = (value & 1) != 0;
                if (entries[i].AheadTill > now && !locked && open != entries[i].Ahead) continue;
                entries[i].AheadTill = 0;
                door.SetOpen(open);
            }
        }

        private bool Turned()
        {
            for (int i = 0; i < entries.Length; i++) if (entries[i].Door && entries[i].Door.IsNotOpen == ((flags[i] & 1) != 0)) return true;
            return false;
        }

        public void Update(long time)
        {
            now = time;
            if (session == null) return;
            Pieces?.Tick(time);
            if (guest && confirmed != 0) CaptiveState();
            // A door that opens or shuts is news for now, not for the next turn.
            if (!guest && (now >= nextSend || now >= nextSend - 70 && Turned()))
            {
                nextSend = now + 100;
                Hush.Tick();
                GrenadeSense.Tick();
                for (int i = 0; i < entries.Length; i++)
                {
                    var door = entries[i].Door;
                    if (door) flags[i] = (byte)((door.IsNotOpen ? 0 : 1) | (door.IsLocked ? 2 : 0) | (Hush.Is(door) ? 4 : 0) | (DoorSmash.Is(door) && !DoorPieces.Passable(door) ? DoorSmash.Along(door) ? 24 : 8 : 0));
                }
                session.PublishDoors(flags, CaptureLocks(), CaptiveState());
                PublishReaders();
                if (coldCloseStarted != 0 && !coldClosed) ObserveColdClosure();
            }
            if (!trial || session.Tracks.Count == 0) return;
            if (done && releasePending) { CheckRelease(); return; }
            if (done) { if (testPayment) CheckPayment(); else CheckCards(); return; }
            if (started == 0) started = now;
            if (now - started > 20000) throw new TimeoutException("Facility door trial stalled at " + selected);
            if (guest && selected < 0 && received)
            {
                // Exercise the upper address byte when the map has a suitable control.
                for (int i = 0; i < entries.Length; i++)
                {
                    var entry = entries[i];
                    if (secondButton && entry.Door != secondButton.door) continue;
                    if (!entry.Door || !entry.Door.CanLock || !entry.Door.IsFullyClosed || flags[i] != 0) continue;
                    int ordinal = Array.FindLastIndex(entry.Buttons, b => b && !b.Locked &&
                        b.isActiveAndEnabled && b.action != ActionType.Close);
                    if (ordinal < 0 || (selected >= 0 && ordinal == 0 &&
                        entries[selected].Buttons.Length >= entry.Buttons.Length)) continue;
                    selected = i;
                    selectedControl = ordinal;
                    trialButton = entry.Buttons[ordinal];
                    if (ordinal > 0) break;
                }
                if (trialButton)
                    Debug.Log($"[Campaign] Guest selected door {selected} control={selectedControl} action={trialButton.action} controls={entries[selected].Buttons.Length}");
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
                if (!guest && now - openedAt > 900)
                {
                    if (secondButton && !secondButton.Locked) secondButton.Locked = true;
                    test.Close();
                }
                if (!test.IsFullyClosed || (flags[selected] & 1) != 0) return;
                Debug.Log("[Campaign] PASS guest open and host close door=" + selected);
                closed = true;
                if (secondButton && guest) secondButton.Press();
                if (!secondButton && !guest) test.Lock();
            }
            if (!test.IsFullyClosed || (flags[selected] & 1) != 0)
                throw new InvalidOperationException("Door reopened during lock check.");
            if (secondButton && !guest && !lockSeen && !test.IsLocked &&
                rejectedControl != 0 && now - controlRejectedAt > 650)
            {
                secondButton.Locked = false;
                test.Lock();
            }
            if (test.IsLocked && (flags[selected] & 2) != 0)
            {
                if (!lockSeen) { lockSeen = true; lockedAt = now; }
                // Send a direct request to exercise the host's check even though
                // the native guest button itself refuses input while locked.
                if (guest && !denied && now - lockedAt > 250) denied = session.PressDoor(selected, now, selectedControl);
                if (!guest && denied && now - lockedAt > 700) test.Unlock();
            }
            if (lockSeen && denied && !test.IsLocked && (flags[selected] & 2) == 0)
            {
                if (secondButton)
                {
                    if (neighborCalls != 0 || secondCalls != (guest ? 0 : 1) || rejectedControl != (guest ? 0 : 1))
                        throw new InvalidOperationException("Unexpected two-button invocation counts.");
                    if (!guest)
                        Debug.Log($"[Campaign] PASS exact control door={selected} control={selectedControl} calls={secondCalls} neighbor={neighborCalls} rejected={rejectedControl}");
                }
                Debug.Log("[Campaign] PASS locked press rejected and unlocked door=" + selected);
                done = true;
            }
        }

        public bool Verified => done && !testPayment && !testCards && !releasePending;

        public PoseFrame Reach(PoseFrame frame)
        {
            if (done && guest && releasePending) return ReleasePose(frame);
            if (done && guest && testPayment) return PayPose(frame);
            if (done && guest && testCards) return CardPose(frame);
            if (!trial || !guest || selected < 0 || done) return frame;
            var buttons = entries[selected].Buttons;
            var p = Position(buttons[selectedControl]);
            var hand = new TrackedPose(p.x, p.y, p.z, 0, 0, 0, 1);
            var head = new TrackedPose(p.x, p.y + .45f, p.z + .4f, 0, 0, 0, 1);
            // If both buttons are within reach, put the other hand closer to the
            // unrequested one. Routing by nearest hand would pick the wrong control.
            for (int i = 0; i < buttons.Length; i++)
            {
                if (i == selectedControl || !buttons[i] || buttons[i].Locked || !buttons[i].isActiveAndEnabled) continue;
                var other = Position(buttons[i]);
                if (Vector3.Distance(other, p) > 1f) continue;
                var left = new TrackedPose(other.x, other.y, other.z, 0, 0, 0, 1);
                var right = new TrackedPose(p.x, p.y + .05f, p.z, 0, 0, 0, 1);
                return new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, left, right);
            }
            return new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, hand, hand);
        }

        public void Dispose()
        {
            if (secondButton) Object.Destroy(secondButton.gameObject);
            // Nobody came in, but parts of it may be there already.
            if (session == null) { patch.UnpatchSelf(); return; }
            Pieces?.Dispose();
            session.DoorPressed -= Handle;
            session.DoorsReceived -= Apply;
            if (active == this) active = null;
            if (parkedControl) parkedControl.handOnly = originalHandOnly;
            if (coldReplay && releaseDoor) releaseDoor.OnStateChanged -= ObserveColdOpening;
            RestoreCaptiveTalk();
            StopRelease();
            StopReaders();
            StopLocks();
            patch.UnpatchSelf();
            Hush.Clear();
            session = null;
        }
    }
}
