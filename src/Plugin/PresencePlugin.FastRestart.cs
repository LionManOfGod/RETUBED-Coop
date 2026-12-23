using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Footlong;
using HarmonyLib;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private Harmony startupTrial;

        private void PrepareColdReturn()
        {
            if (!ColdReturnTrial || RejoinTrial != "read" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_HOST") != "127.0.0.1" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SHORT_SLIDES") != "1") return;

            var load = AccessTools.Method(typeof(StartupLoadingScreen),"LoadingSequence");
            var state = load?.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType
                ?? throw new InvalidOperationException("Unknown startup sequence.");
            startupTrial = new Harmony("lionmanofgod.coop.trial.startup");
            startupTrial.Patch(AccessTools.Method(state,"MoveNext"),
                transpiler: new HarmonyMethod(typeof(PresencePlugin),nameof(ShortenStartupWaits)));
            Logger.LogInfo("[Rejoin] Shortened four startup waits for the replacement guest.");
        }

        // Only shorten the presentation timers. Preserve platform readiness,
        // content loading, scene transitions, time scale and all network clocks.
        private static IEnumerable<CodeInstruction> ShortenStartupWaits(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int count = 0;
            for (int i = 4; i < code.Count; i++)
            {
                if (code[i].opcode != OpCodes.Call || code[i].operand is not MethodInfo method ||
                    method.DeclaringType != typeof(UnityEngine.Awaitable) || method.Name != "WaitForSecondsAsync") continue;
                var duration = code[i-4];
                if (count >= 4 || duration.opcode != OpCodes.Ldc_R4 || !Equals(duration.operand,count == 3 ? 1f : 2f))
                    throw new InvalidOperationException("Unexpected startup delay.");
                duration.operand = .1f;
                count++;
            }
            if (count != 4) throw new InvalidOperationException("Unexpected startup timer count.");
            return code;
        }
    }
}
