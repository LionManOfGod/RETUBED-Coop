using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Footlong;
using Footlong.AI;
using Footlong.Ballistics;
using Footlong.Content;
using HarmonyLib;
using Unity.Entities;

namespace RetubedCoop
{
    // Keep each native multiplier (including the separate Sosig link and
    // calculator checks). Resolve the source at impact, even after a handoff.
    internal sealed class GuestQuadDamage : IDisposable
    {
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.quad");
        private static Dictionary<ulong, RemoteTarget> targets;

        public GuestQuadDamage(Dictionary<ulong, RemoteTarget> players)
        {
            targets = players;
            try
            {
                var hook = new HarmonyMethod(typeof(GuestQuadDamage),nameof(Route));
                patch.Patch(AccessTools.Method(typeof(DamageCalculator),"CalculateBallisticDamage",new[]{typeof(HitSummary)}),transpiler:hook);
                patch.Patch(AccessTools.Method(typeof(DamageCalculator),"CalculateBallisticDamageWithShell"),transpiler:hook);
                patch.Patch(AccessTools.Method(typeof(DamageCalculator),"CalculateBallisticSosigDamage"),transpiler:hook);
                patch.Patch(AccessTools.Method(typeof(SosigLink),"TakeHitDamage"),transpiler:hook);
            }
            catch { Dispose(); throw; }
        }

        private static bool Shooter(Entity source, Entity host, out bool boosted)
        {
            boosted = false;
            if (source == host) return true;
            if (targets != null)
                foreach (var target in targets.Values)
                    if (source == target.Id)
                        return boosted = target.Active && target.QuadDamage;
            return false;
        }

        private static IEnumerable<CodeInstruction> Route(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var boost = generator.DeclareLocal(typeof(bool));
            var host = AccessTools.PropertyGetter(typeof(Player),nameof(Player.AIEntity));
            var equal = AccessTools.Method(typeof(Entity),"op_Equality");
            var quad = AccessTools.PropertyGetter(typeof(CommonStatusEffects),nameof(CommonStatusEffects.QuadDamage));
            var check = AccessTools.Method(typeof(IStatusEffectCollection),nameof(IStatusEffectCollection.HasEffect));
            int step = 0;
            foreach (var op in instructions)
            {
                if (step == 1 && op.Calls(equal))
                {
                    yield return new CodeInstruction(OpCodes.Ldloca,boost).MoveLabelsFrom(op);
                    yield return CodeInstruction.Call(typeof(GuestQuadDamage),nameof(Shooter));
                    step = 2;
                    continue;
                }
                yield return op;
                if (step == 0 && op.Calls(host)) step = 1;
                else if (step == 2 && op.Calls(quad)) step = 3;
                else if (step == 3 && op.Calls(check))
                {
                    yield return new CodeInstruction(OpCodes.Ldloc,boost);
                    yield return new CodeInstruction(OpCodes.Or);
                    step = 4;
                }
            }
            if (step != 4) throw new InvalidOperationException("Unrecognized Quad Damage check.");
        }

        public void Dispose()
        {
            targets = null;
            patch.UnpatchSelf();
        }
    }
}
