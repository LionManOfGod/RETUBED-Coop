using System;
using Footlong;
using Footlong.Damage;
using HarmonyLib;
using Unity.Entities;

namespace RetubedCoop
{
    // The host counts everybody's damage, so the host's setting is the one that applies.
    internal sealed class FriendlyFire : IDisposable
    {
        // Whether the first one's hits leave the second one unhurt.
        internal static Func<Entity, Entity, bool> Spares;
        internal static int Spared;
        // Who hurt whom last.
        internal static readonly System.Collections.Generic.Dictionary<Entity, Entity> Last = new System.Collections.Generic.Dictionary<Entity, Entity>();
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.friendlyfire");

        internal FriendlyFire(Func<Entity, Entity, bool> spares)
        {
            Spares = spares;
            patch.Patch(AccessTools.Method(typeof(Player), nameof(Player.Damage), new[] { typeof(DamageSummary), typeof(bool), typeof(bool), typeof(bool), typeof(bool) }),
                prefix: new HarmonyMethod(typeof(FriendlyFire), nameof(BeforeDamage)));
        }

        internal static bool Stops(Entity attacker, Entity victim)
        {
            if (Spares?.Invoke(attacker, victim) != true) { Last[victim] = attacker; return false; }
            Spared++;
            return true;
        }

        private static bool BeforeDamage(Player __instance, DamageSummary __0) => !Stops(__0.source.entity, __instance.AIEntity);

        public void Dispose()
        {
            Spares = null;
            Last.Clear();
            patch.UnpatchSelf();
        }
    }
}
