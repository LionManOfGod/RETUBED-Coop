using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RetubedCoop
{
    // Harmony drops the jump at the end of a try or catch block and goes on with the next line
    // instead. Where the game jumps elsewhere, a rewritten method then runs wrong: since v200609
    // a melee hit started over for ever and froze the game. Empty steps after the jump keep it.
    // Every method that is rewritten and has such a jump needs this. ModDev/coop-tools/traps lists them.
    internal static class Jumps
    {
        internal static void Keep(Harmony patch, MethodBase method) =>
            patch.Patch(method, transpiler: new HarmonyMethod(typeof(Jumps), nameof(Hold)) { priority = Priority.Last });

        private static IEnumerable<CodeInstruction> Hold(IEnumerable<CodeInstruction> code)
        {
            var list = code.ToList();
            for (int i = 0; i < list.Count; i++)
            {
                var op = list[i];
                bool jump = op.opcode == OpCodes.Leave || op.opcode == OpCodes.Leave_S;
                if (!jump || op.blocks.Count == 0 && (i + 1 == list.Count || list[i + 1].blocks.Count == 0)) { yield return op; continue; }
                var ends = op.blocks.Where(b => b.blockType == ExceptionBlockType.EndExceptionBlock).ToList();
                var starts = op.blocks.Except(ends).ToList();
                op.blocks.Clear();
                if (starts.Count != 0)
                {
                    var first = new CodeInstruction(OpCodes.Nop);
                    first.blocks.AddRange(starts);
                    yield return first.MoveLabelsFrom(op);
                }
                yield return op;
                yield return new CodeInstruction(OpCodes.Nop);
                if (ends.Count == 0) continue;
                var step = new CodeInstruction(OpCodes.Nop);
                step.blocks.AddRange(ends);
                yield return step;
            }
        }
    }
}
