using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.FirearmModules;
using HarmonyLib;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Fires every fully automatic gun and measures the time between two shots.
        private sealed class Bench
        {
            internal BotGear.Arm Arm;
            internal GameObject Thing;
            internal SharedTriggers.Control Control;
            internal float Slowest, Peak;
            internal double First, Last;
            internal int Shots, Frames;
        }
        private static readonly List<Bench> benches = new List<Bench>();
        private Queue<BotGear.Arm> untested;
        private SharedTriggers benchTriggers;
        private long benchAt;
        private int benchStep;

        private static void Fired(FirearmBase __instance)
        {
            foreach (var bench in benches)
                if (bench.Control.Gun == __instance)
                {
                    bench.Last = Time.timeAsDouble;
                    if (bench.Shots++ == 0) bench.First = bench.Last;
                }
        }

        private void UpdateRateTrial(long now)
        {
            if (guest) return;
            if (untested == null)
            {
                untested = new Queue<BotGear.Arm>(BotGear.Arms);
                // The bolts move once per frame. This is what a headset gives them.
                Time.captureDeltaTime = 1f / 90;
                // One set of these hooks for the whole game.
                var own = AccessTools.Field(typeof(SharedItems), "triggers");
                benchTriggers = (SharedTriggers)own.GetValue(shared);
                if (benchTriggers == null) own.SetValue(shared, benchTriggers = new SharedTriggers());
                new Harmony("lionmanofgod.coop.rates").Patch(AccessTools.Method(typeof(FirearmBase), nameof(FirearmBase.Fire)), postfix: new HarmonyMethod(typeof(PresencePlugin), nameof(Fired)));
            }
            if (benchStep == 0)
            {
                if (untested.Count == 0) { Time.captureDeltaTime = 0; Debug.Log("[Bots] Rates done."); RaidPass("measured the guns"); FinishAloneTrial(); benchStep = 9; return; }
                for (int i = 0; i < 4 && untested.Count > 0; i++)
                {
                    var arm = untested.Dequeue();
                    var at = player.Head.position + new Vector3((i - 1.5f) * 1.5f, 1, 2);
                    var thing = Items.SpawnItem(arm.Gun, at, Quaternion.Euler(-90, 0, 0));
                    foreach (var body in thing.GetComponentsInChildren<Rigidbody>()) body.isKinematic = true;
                    var gun = thing.GetComponentInChildren<FirearmBase>();
                    var mag = Items.SpawnItem(arm.Mag, at, Quaternion.identity).GetComponent<Magazine>();
                    mag.LoadWithRound(arm.Round.Item, arm.Capacity);
                    bool seated = gun.GetMagazineWell(0).TryInsertMagazine(mag, 1, true);
                    gun.SetFiringMode(FireControlGroup.SelectorPositionType.FullAuto);
                    if (!seated) Debug.Log($"[Bots] rate {arm.Gun.name} magazine={seated}");
                    var control = benchTriggers.Start(gun, targets.Values.First());
                    benches.Add(new Bench { Arm = arm, Thing = thing, Control = control });
                }
                benchAt = (long)(Time.timeAsDouble * 1000);
                benchStep = 1;
                return;
            }
            if (benchStep != 1) return;
            now = (long)(Time.timeAsDouble * 1000);
            foreach (var bench in benches)
            {
                bench.Control.Received = Stopwatch.GetTimestamp();
                var bolt = ((SelfLoadingFirearm)bench.Control.Gun).GetCyclicBolt(0);
                if (now < benchAt + 900) bench.Control.Pressure = 0;
                else if (now < benchAt + 1100) bolt.MoveBoltTo(1, .02f);
                else if (now > benchAt + 1600) { bench.Control.Pressure = 1; bench.Frames++; }
            }
            if (now < benchAt + 5600) return;
            foreach (var bench in benches)
            {
                double ms = bench.Shots > 1 ? (bench.Last - bench.First) * 1000 / (bench.Shots - 1) : 0;
                Debug.Log(FormattableString.Invariant($"[Bots] rate {bench.Arm.Gun.name} {ms:F1} ms, shots={bench.Shots}/{bench.Arm.Capacity} speed={bench.Arm.Speed:F0} moa={bench.Arm.Moa:F1} mode={bench.Control.Gun.GetFiringMode()} fps={bench.Frames / 4f:F0} sound={!bench.Arm.Shot.IsNull}"));
                SharedTriggers.Stop(bench.Control);
                Object.Destroy(bench.Thing);
            }
            benches.Clear();
            benchStep = 0;
        }
    }
}
