using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FMODUnity;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // The ammo terminal that fills magazines from a block of metal. The host's machine is
    // the real one and guests work it from afar. A magazine in a guest's hand exists only
    // in that guest's game, so it is filled there and the host takes the metal off.
    internal sealed partial class Handovers
    {
        private const byte TerminalAsk = 221, TerminalState = 222;
        private const int AskSize = HeaderSize + 25, StateSize = HeaderSize + 27, MaxText = 200;
        private const byte FillLever = 1, SpawnLever = 2, Occupied = 1;
        internal static bool TrialTerminal;
        internal static byte TrialLevers;
        internal static int Pulled, Filled, Dispensed, Charged;
        // Guest: pulls that flashed and sounded here before the host answered, and how long the last answer took.
        internal static int Guessed, GuessWait;

        private sealed class Asker
        {
            internal uint Epoch, Seq;
            internal byte Levers, FillAt, SpawnAt;
            internal int Knob, Spent;
            internal long At, NextSend, Again;
            internal byte[] Last;
        }
        private sealed class Terminal
        {
            internal TippyTerminal Machine;
            internal uint Id, Seq, HeardSeq;
            internal byte Fills, Spawns;
            // Host: what each guest does at it.
            internal readonly Dictionary<ulong, Asker> Guests = new Dictionary<ulong, Asker>();
            // Guest: this player's part, and what the host last said.
            internal readonly uint Epoch = (uint)Guid.NewGuid().GetHashCode() | 1;
            internal byte Levers, Flags;
            // Somebody else moves these two here, and where the host last had them.
            internal bool FillMoved, SpawnMoved;
            internal byte FillAt, SpawnAt;
            internal int Knob, Spent, Acked, Metal;
            internal bool Known, Mirror;
            internal string Text = "";
            internal long NextAsk, Again;
            internal byte[] Last;
            internal long FillGuess, SpawnGuess;
        }
        private readonly Dictionary<TippyTerminal, Terminal> terminals = new Dictionary<TippyTerminal, Terminal>();
        internal TippyTerminal AnyTerminal => terminals.Keys.FirstOrDefault(t => t);
        internal int TrialMetal(TippyTerminal machine) => metalLeft(machine);
        internal string TrialText(TippyTerminal machine) => terminals.TryGetValue(machine, out var t) ? t.Text : "";

        private static readonly AccessTools.FieldRef<TippyTerminal, List<VirtualRigidbody>> inBay = AccessTools.FieldRefAccess<TippyTerminal, List<VirtualRigidbody>>("bodiesInSensor");
        private static readonly AccessTools.FieldRef<TippyTerminal, VendoObjectSensor> sensorOf = AccessTools.FieldRefAccess<TippyTerminal, VendoObjectSensor>("_objectSensor");
        private static readonly AccessTools.FieldRef<TippyTerminal, float> reachOf = AccessTools.FieldRefAccess<TippyTerminal, float>("_activationDistance");
        private static readonly AccessTools.FieldRef<TippyTerminal, bool> inRange = AccessTools.FieldRefAccess<TippyTerminal, bool>("inRange");
        private static readonly AccessTools.FieldRef<TippyTerminal, bool> filling = AccessTools.FieldRefAccess<TippyTerminal, bool>("isFillingContainer");
        private static readonly AccessTools.FieldRef<TippyTerminal, bool> fillWasDown = AccessTools.FieldRefAccess<TippyTerminal, bool>("oldFillLeverDown");
        private static readonly AccessTools.FieldRef<TippyTerminal, bool> spawnWasDown = AccessTools.FieldRefAccess<TippyTerminal, bool>("oldSpawnLeverDown");
        private static readonly AccessTools.FieldRef<TippyTerminal, bool> metalMoves = AccessTools.FieldRefAccess<TippyTerminal, bool>("metalAnimating");
        private static readonly AccessTools.FieldRef<TippyTerminal, int> metalLeft = AccessTools.FieldRefAccess<TippyTerminal, int>("metalRemaining");
        private static readonly AccessTools.FieldRef<TippyTerminal, float> fillFlash = AccessTools.FieldRefAccess<TippyTerminal, float>("fillFlash");
        private static readonly AccessTools.FieldRef<TippyTerminal, float> spawnFlash = AccessTools.FieldRefAccess<TippyTerminal, float>("spawnFlash");
        private static readonly AccessTools.FieldRef<TippyTerminal, EventReference> fillSound = AccessTools.FieldRefAccess<TippyTerminal, EventReference>("fillContainerSound");
        private static readonly AccessTools.FieldRef<TippyTerminal, EventReference> spawnSound = AccessTools.FieldRefAccess<TippyTerminal, EventReference>("spawnRoundSound");
        private static readonly AccessTools.FieldRef<TippyTerminal, LeverAphysical> fillLever = AccessTools.FieldRefAccess<TippyTerminal, LeverAphysical>("_leverFillContainer");
        private static readonly AccessTools.FieldRef<TippyTerminal, LeverAphysical> spawnLever = AccessTools.FieldRefAccess<TippyTerminal, LeverAphysical>("_leverSpawnRound");
        private static readonly AccessTools.FieldRef<TippyTerminal, TMPro.TMP_Text> screen = AccessTools.FieldRefAccess<TippyTerminal, TMPro.TMP_Text>("_txtStatusMessage");
        private static readonly System.Reflection.FieldInfo selected = AccessTools.Field(typeof(TippyTerminal), "selectedLoadable");
        private static readonly System.Reflection.FieldInfo selectedObject = AccessTools.Field(selected.FieldType, "gameObject");
        private static readonly object someLoadable = Activator.CreateInstance(selected.FieldType, true);
        private static readonly Action<LeverAphysical, bool> setLever = (Action<LeverAphysical, bool>)
            AccessTools.PropertySetter(typeof(LeverAphysical), nameof(LeverAphysical.activated)).CreateDelegate(typeof(Action<LeverAphysical, bool>));
        private static Action<TippyTerminal> Step(string name) => AccessTools.MethodDelegate<Action<TippyTerminal>>(AccessTools.Method(typeof(TippyTerminal), name));
        private static readonly Action<TippyTerminal> showEffects = Step("UpdateVFX"), interact = Step("UpdateInteraction"), findLoadable = Step("UpdateLoadable"),
            loadRound = Step("LoadRoundInSelectedLoadable"), writeScreen = Step("UpdateUi"), knobUp = Step("RoundSelectorKnobIncrement"), knobDown = Step("RoundSelectorKnobDecrement");

        // Something in the bay that another player took is gone at once. The game's own
        // list still has it until the next look and trips over it.
        private static void ForgetGone(TippyTerminal machine)
        {
            var bodies = inBay(machine);
            for (int i = bodies.Count - 1; i >= 0; i--) if (!bodies[i]) bodies.RemoveAt(i);
            var held = selected.GetValue(machine);
            if (held == null || (GameObject)selectedObject.GetValue(held)) return;
            selected.SetValue(machine, null);
            filling(machine) = false;
            writeScreen(machine);
        }

        private static void BeforeTerminalPhysics(TippyTerminal __instance) => ForgetGone(__instance);

        private static bool BeforeTerminal(TippyTerminal __instance)
        {
            ForgetGone(__instance);
            // In the Hub everybody fills their own things.
            if (active == null || active.hub || !active.guest && active.session.Tracks.Count == 0) return true;
            active.Run(__instance);
            return false;
        }

        private static void BeforeDispense(ref List<GameObject> __state)
        {
            __state = unboxed;
            unboxed = new List<GameObject>();
        }

        // A round that the machine puts out belongs to everybody.
        private static void AfterDispense(List<GameObject> __state)
        {
            var made = unboxed;
            unboxed = __state;
            if (active == null || active.hub || made == null) return;
            foreach (var part in made)
            {
                if (!part || !part.TryGetComponent<Interactable>(out var item)) continue;
                if (!active.guest) active.shared.Register(item, true);
                else if (!active.mine.ContainsKey(item)) active.mine.Add(item, new Mine());
            }
        }

        private static void AfterKnobUp(TippyTerminal __instance) => Turned(__instance, 1);
        private static void AfterKnobDown(TippyTerminal __instance) => Turned(__instance, -1);
        private static void Turned(TippyTerminal machine, int step)
        {
            if (active != null && active.guest && active.terminals.TryGetValue(machine, out var t) && t.Mirror) t.Knob += step;
        }

        private static uint TerminalId(TippyTerminal machine)
        {
            if (TrialTerminal) return 1;
            var p = machine.transform.position;
            uint id = 2166136261;
            for (int i = 0; i < 3; i++) id = unchecked((id ^ (uint)Mathf.RoundToInt(p[i] * 100)) * 16777619);
            return id;
        }

        private static bool Within(TippyTerminal machine, Vector3 head, float extra = 0) =>
            (head - machine.transform.position).sqrMagnitude < (reachOf(machine) + extra) * (reachOf(machine) + extra);

        private void Run(TippyTerminal machine)
        {
            if (!terminals.TryGetValue(machine, out var t)) terminals.Add(machine, t = new Terminal { Machine = machine, Id = TerminalId(machine) });
            long now = (long)(Time.unscaledTimeAsDouble * 1000);
            bool near = Within(machine, player.Head.position);
            if (!guest) foreach (var track in session.Tracks.Values) near |= track.Latest.Head.IsValid && Within(machine, At(track.Latest.Head));
            inRange(machine) = near;
            var sensor = sensorOf(machine);
            if (sensor.enabled != near) sensor.enabled = near;
            if (guest) RunHere(t, near, now);
            else RunShared(t, near, now);
        }

        // Another player's pull moves the lever here too, unless somebody here has hold of it.
        private static void Follow(LeverAphysical lever, byte to, ref bool moved)
        {
            var handle = lever.lever;
            if (!handle || !handle.Interactable) return;
            if (handle.Interactable.IsBeingHeld) { moved = false; return; }
            float target = to / 255f;
            if (target < .03f && !moved) return;
            moved = target >= .03f || handle.position > .01f;
            handle.position = Mathf.MoveTowards(handle.position, target, Time.deltaTime * 9);
            handle.velocity = 0;
        }

        private static byte Where(LeverAphysical lever, bool moved) =>
            moved || !lever.lever ? (byte)0 : (byte)Mathf.RoundToInt(255 * Mathf.Clamp01(lever.lever.position));

        internal (float Fill, float Spawn) TrialHandles(TippyTerminal machine) => (fillLever(machine).lever.position, spawnLever(machine).lever.position);
        internal void TrialHaul(TippyTerminal machine, float to) { fillLever(machine).lever.position = to; fillLever(machine).lever.velocity = 0; }

        // Host.
        private void RunShared(Terminal t, bool near, long now)
        {
            var machine = t.Machine;
            byte fillTo = 0, spawnTo = 0;
            foreach (var asker in t.Guests.Values)
            {
                if (now - asker.At >= 1500) continue;
                fillTo = System.Math.Max(fillTo, asker.FillAt);
                spawnTo = System.Math.Max(spawnTo, asker.SpawnAt);
            }
            Follow(fillLever(machine), fillTo, ref t.FillMoved);
            Follow(spawnLever(machine), spawnTo, ref t.SpawnMoved);
            showEffects(machine);
            if (near)
            {
                byte levers = 0;
                foreach (var asker in t.Guests.Values) if (now - asker.At < 1500) levers |= asker.Levers;
                int metal = metalLeft(machine);
                Interact(t, levers);
                if (metalLeft(machine) != metal) { t.Spawns++; Dispensed++; }
                findLoadable(machine);
                if (filling(machine) && selected.GetValue(machine) != null)
                {
                    metal = metalLeft(machine);
                    loadRound(machine);
                    if (metalLeft(machine) != metal) { t.Fills++; Filled++; }
                }
            }
            foreach (var (id, track) in session.Tracks)
            {
                if (!track.Latest.Head.IsValid || !Within(machine, At(track.Latest.Head), 4)) continue;
                if (!t.Guests.TryGetValue(id, out var asker)) t.Guests.Add(id, asker = new Asker());
                // Levers of others that only move can wait. Metal, rounds and the screen cannot.
                if (now < asker.NextSend - 70) continue;
                var data = Tell(t, asker);
                if (now < asker.NextSend && asker.Last != null && data.Length == asker.Last.Length &&
                    data.AsSpan(HeaderSize + 8, 15).SequenceEqual(asker.Last.AsSpan(HeaderSize + 8, 15)) &&
                    data.AsSpan(StateSize).SequenceEqual(asker.Last.AsSpan(StateSize))) continue;
                if (asker.Last != null && now < asker.Again && data.AsSpan(HeaderSize + 8).SequenceEqual(asker.Last.AsSpan(HeaderSize + 8))) continue;
                BitConverter.GetBytes(++t.Seq).CopyTo(data, HeaderSize + 4);
                asker.Last = data;
                asker.NextSend = now + 100;
                asker.Again = now + 2000;
                errands.Enqueue((id, data));
            }
        }

        // The other player's pull counts as one at this machine.
        private static void Interact(Terminal t, byte levers)
        {
            var machine = t.Machine;
            LeverAphysical fill = fillLever(machine), spawn = spawnLever(machine);
            bool fillDown = fill.activated, spawnDown = spawn.activated;
            try
            {
                // A lever that only follows another player counts through that player alone.
                setLever(fill, fillDown && !t.FillMoved || (levers & FillLever) != 0);
                setLever(spawn, spawnDown && !t.SpawnMoved || (levers & SpawnLever) != 0);
                interact(machine);
            }
            finally
            {
                setLever(fill, fillDown);
                setLever(spawn, spawnDown);
            }
        }

        private static byte[] Tell(Terminal t, Asker asker)
        {
            var words = Encoding.UTF8.GetBytes(screen(t.Machine).text ?? "");
            if (words.Length > MaxText) words = Array.Empty<byte>();
            var data = new byte[StateSize + words.Length];
            data[PoseSize] = TerminalState;
            BitConverter.GetBytes(t.Id).CopyTo(data, HeaderSize);
            BitConverter.GetBytes(metalLeft(t.Machine)).CopyTo(data, HeaderSize + 8);
            BitConverter.GetBytes(asker.Epoch).CopyTo(data, HeaderSize + 12);
            BitConverter.GetBytes(asker.Spent).CopyTo(data, HeaderSize + 16);
            data[HeaderSize + 20] = selected.GetValue(t.Machine) != null ? Occupied : (byte)0;
            data[HeaderSize + 21] = t.Fills;
            data[HeaderSize + 22] = t.Spawns;
            // Where everybody but this guest has the levers.
            byte fill = Where(fillLever(t.Machine), t.FillMoved), spawn = Where(spawnLever(t.Machine), t.SpawnMoved);
            long now = (long)(Time.unscaledTimeAsDouble * 1000);
            foreach (var other in t.Guests.Values)
            {
                if (other == asker || now - other.At >= 1500) continue;
                fill = System.Math.Max(fill, other.FillAt);
                spawn = System.Math.Max(spawn, other.SpawnAt);
            }
            data[HeaderSize + 23] = fill;
            data[HeaderSize + 24] = spawn;
            words.CopyTo(data, StateSize);
            return data;
        }

        // Host: a guest pulled, turned or used up something.
        private void WorkTerminal(ulong from, byte[] data)
        {
            uint id = BitConverter.ToUInt32(data, HeaderSize), epoch = BitConverter.ToUInt32(data, HeaderSize + 4), seq = BitConverter.ToUInt32(data, HeaderSize + 8);
            var t = terminals.Values.FirstOrDefault(x => x.Id == id && x.Machine);
            if (t == null || !session.Tracks.TryGetValue(from, out var track)) return;
            if (!t.Guests.TryGetValue(from, out var asker)) t.Guests.Add(from, asker = new Asker());
            // A guest who came back counts from zero again.
            if (asker.Epoch != epoch) { asker.Epoch = epoch; asker.Seq = 0; asker.Knob = asker.Spent = 0; }
            if (seq <= asker.Seq) return;
            asker.Seq = seq;
            asker.At = (long)(Time.unscaledTimeAsDouble * 1000);
            int knob = BitConverter.ToInt32(data, HeaderSize + 13), spent = BitConverter.ToInt32(data, HeaderSize + 17);
            int used = Mathf.Clamp(spent - asker.Spent, 0, metalLeft(t.Machine));
            asker.Spent = Mathf.Max(asker.Spent, spent);
            if (used > 0)
            {
                metalLeft(t.Machine) -= used;
                metalMoves(t.Machine) = true;
                Charged += used;
                ShowFill(t.Machine);
                writeScreen(t.Machine);
            }
            bool near = track.Latest.Head.IsValid && Within(t.Machine, At(track.Latest.Head), 1);
            asker.Levers = near ? data[HeaderSize + 12] : (byte)0;
            asker.FillAt = near ? data[HeaderSize + 21] : (byte)0;
            asker.SpawnAt = near ? data[HeaderSize + 22] : (byte)0;
            int turns = Mathf.Clamp(knob - asker.Knob, -20, 20);
            asker.Knob = knob;
            for (int i = 0; near && i < Mathf.Abs(turns); i++) (turns > 0 ? knobUp : knobDown)(t.Machine);
        }

        private static void ShowFill(TippyTerminal machine)
        {
            fillFlash(machine) = 1;
            Singleton<global::Audio>.I.PlaySound(fillSound(machine), sensorOf(machine).transform.position);
        }

        private static void ShowSpawn(TippyTerminal machine)
        {
            spawnFlash(machine) = 1;
            Singleton<global::Audio>.I.PlaySound(spawnSound(machine), machine.transform.position);
        }

        // The host's answer to a pull that flashed and sounded here already.
        private static bool ShownBefore(ref long guess)
        {
            long waited = (long)(Time.unscaledTimeAsDouble * 1000) - guess;
            bool mine = guess != 0 && waited < 1200;
            guess = 0;
            if (mine) GuessWait = (int)waited;
            return mine;
        }

        // Guest: only what is in this player's hands is filled here.
        private static bool InHand(VirtualRigidbody body)
        {
            var item = body ? body.interactable : null;
            return item && (item.Root.IsBeingHeld || item.IsBeingHeldCompound);
        }

        private void RunHere(Terminal t, bool near, long now)
        {
            var machine = t.Machine;
            if (t.Known)
            {
                int left = Mathf.Max(0, t.Metal - (t.Spent - t.Acked));
                if (metalLeft(machine) != left) { metalLeft(machine) = left; metalMoves(machine) = true; }
            }
            Follow(fillLever(machine), t.FillAt, ref t.FillMoved);
            Follow(spawnLever(machine), t.SpawnAt, ref t.SpawnMoved);
            byte levers = 0;
            t.Mirror = false;
            if (near)
            {
                var bodies = inBay(machine);
                var all = bodies.ToArray();
                bodies.RemoveAll(b => !InHand(b));
                try
                {
                    bool fill = fillLever(machine).activated && !t.FillMoved || (TrialLevers & FillLever) != 0,
                        spawn = spawnLever(machine).activated && !t.SpawnMoved || (TrialLevers & SpawnLever) != 0;
                    if (bodies.Count != 0 || selected.GetValue(machine) != null)
                    {
                        int before = metalLeft(machine);
                        if (selected.GetValue(machine) != null) Interact(t, TrialLevers);
                        findLoadable(machine);
                        if (filling(machine) && selected.GetValue(machine) != null) loadRound(machine);
                        t.Spent += Mathf.Max(0, before - metalLeft(machine));
                    }
                    t.Mirror = selected.GetValue(machine) == null;
                    if (t.Mirror)
                    {
                        levers = (byte)((fill ? FillLever : 0) | (spawn ? SpawnLever : 0));
                        // The machine answers this player's pull at once. What comes out still comes from the host.
                        if (t.Known && (t.Flags & Occupied) != 0 && metalLeft(machine) > 0)
                        {
                            if (fill && !fillWasDown(machine)) { ShowFill(machine); t.FillGuess = now; Guessed++; }
                            if (spawn && !spawnWasDown(machine)) { ShowSpawn(machine); t.SpawnGuess = now; Guessed++; }
                        }
                        fillWasDown(machine) = fill;
                        spawnWasDown(machine) = spawn;
                        if (t.Known && screen(machine).text != t.Text) screen(machine).text = t.Text;
                    }
                }
                finally
                {
                    bodies.Clear();
                    bodies.AddRange(all);
                }
            }
            // The bay glows for the host's magazine as for one of this player's.
            bool glow = t.Mirror && (t.Flags & Occupied) != 0;
            if (glow) selected.SetValue(machine, someLoadable);
            try { showEffects(machine); }
            finally { if (glow) selected.SetValue(machine, null); }

            byte fillAt = (TrialLevers & FillLever) != 0 ? (byte)255 : Where(fillLever(machine), t.FillMoved);
            byte spawnAt = (TrialLevers & SpawnLever) != 0 ? (byte)255 : Where(spawnLever(machine), t.SpawnMoved);
            bool changed = t.Last == null ? near : t.Last[HeaderSize + 12] != levers || t.Last[HeaderSize + 21] != fillAt || t.Last[HeaderSize + 22] != spawnAt ||
                BitConverter.ToInt32(t.Last, HeaderSize + 13) != t.Knob || BitConverter.ToInt32(t.Last, HeaderSize + 17) != t.Spent;
            // A pull or a turn goes out at once.
            bool urgent = t.Last != null && (t.Last[HeaderSize + 12] != levers || BitConverter.ToInt32(t.Last, HeaderSize + 13) != t.Knob);
            if (now < t.NextAsk && !urgent || !changed && (levers == 0 && fillAt == 0 && spawnAt == 0 || now < t.Again)) return;
            if (levers != 0 && levers != t.Levers) Pulled++;
            t.Levers = levers;
            var data = new byte[AskSize];
            data[PoseSize] = TerminalAsk;
            BitConverter.GetBytes(t.Id).CopyTo(data, HeaderSize);
            BitConverter.GetBytes(t.Epoch).CopyTo(data, HeaderSize + 4);
            BitConverter.GetBytes(++t.Seq).CopyTo(data, HeaderSize + 8);
            data[HeaderSize + 12] = levers;
            BitConverter.GetBytes(t.Knob).CopyTo(data, HeaderSize + 13);
            BitConverter.GetBytes(t.Spent).CopyTo(data, HeaderSize + 17);
            data[HeaderSize + 21] = fillAt;
            data[HeaderSize + 22] = spawnAt;
            t.Last = data;
            t.NextAsk = now + 60;
            t.Again = now + 400;
            receipts.Enqueue((Guid.NewGuid(), data));
        }

        // Guest: how the host's machine stands.
        private void HearTerminal(byte[] data)
        {
            uint id = BitConverter.ToUInt32(data, HeaderSize), seq = BitConverter.ToUInt32(data, HeaderSize + 4);
            var t = terminals.Values.FirstOrDefault(x => x.Id == id && x.Machine);
            if (t == null || t.Known && seq <= t.HeardSeq) return;
            t.HeardSeq = seq;
            t.Metal = BitConverter.ToInt32(data, HeaderSize + 8);
            t.Acked = BitConverter.ToUInt32(data, HeaderSize + 12) == t.Epoch ? BitConverter.ToInt32(data, HeaderSize + 16) : 0;
            t.Flags = data[HeaderSize + 20];
            t.FillAt = data[HeaderSize + 23];
            t.SpawnAt = data[HeaderSize + 24];
            t.Text = Encoding.UTF8.GetString(data, StateSize, data.Length - StateSize);
            if (t.Known && t.Fills != data[HeaderSize + 21] && !ShownBefore(ref t.FillGuess)) ShowFill(t.Machine);
            if (t.Known && t.Spawns != data[HeaderSize + 22] && !ShownBefore(ref t.SpawnGuess)) ShowSpawn(t.Machine);
            t.Fills = data[HeaderSize + 21];
            t.Spawns = data[HeaderSize + 22];
            t.Known = true;
        }
    }
}
