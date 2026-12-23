using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using Footlong.FirearmModules;
using Footlong.PortCompat;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Each real discharge permits one replacement during the following feed.
    // A manual slide pull, a loose magazine and an empty gun receive nothing.
    internal sealed class InfiniteAmmo : IDisposable
    {
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.ammo");
        private readonly Player player;
        private static InfiniteAmmo current;
        private readonly Dictionary<SelfLoadingFirearm,Shot> shots = new Dictionary<SelfLoadingFirearm,Shot>();

        private struct Shot
        {
            internal object Holder;
            internal Magazine Magazine;
            internal RoundData Top;
            internal int Count;
            internal float Time;
        }

        public InfiniteAmmo(Player player)
        {
            this.player = player;
            patch.Patch(AccessTools.Method(typeof(CyclicBolt.Breech),nameof(CyclicBolt.Breech.LoadRoundFromMagazine)),
                prefix:new HarmonyMethod(typeof(InfiniteAmmo),nameof(BeforeFeed)),
                postfix:new HarmonyMethod(typeof(InfiniteAmmo),nameof(AfterFeed)));
            current = this;
            PortGameEvents.Shot += Discharged;
        }

        private object Beneficiary(SelfLoadingFirearm gun)
        {
            var remote = SharedTriggers.Holder(gun);
            if (remote != null) return remote.Active && remote.InfiniteAmmo ? remote : null;
            if (!player || !player.StatusEffects.HasEffect(CommonStatusEffects.InfiniteAmmo)) return null;
            return HeldGunView.Held(player.LeftInteractionHand) == gun ||
                HeldGunView.Held(player.RightInteractionHand) == gun ? player : null;
        }

        private void Discharged(Vector3 position, UnityEngine.Object source)
        {
            if (!(source is SelfLoadingFirearm gun)) return;
            shots.Remove(gun);
            object holder = Beneficiary(gun);
            if (holder == null || gun.GetBarrels().Length != 1) return;
            var magazine = gun.GetMagazineWell(0)?.CurrentMagazine;
            if (!magazine || magazine.RoundCount() == 0) return;
            var top = magazine.RoundHolder.GetRound(0);
            if (top == null || top.fired || !top.def) return;
            shots[gun] = new Shot { Holder=holder, Magazine=magazine, Top=top,
                Count=magazine.RoundCount(), Time=Time.time };
        }

        private static void BeforeFeed(CyclicBolt.Breech __instance, Magazine magazine, int index, out Shot __state)
        {
            __state = default;
            if (current == null || !(__instance.firearm is SelfLoadingFirearm gun) ||
                !current.shots.TryGetValue(gun,out var shot)) return;
            current.shots.Remove(gun);
            if (index != 0 || !magazine || shot.Magazine != magazine || Time.time - shot.Time > .5f ||
                !ReferenceEquals(shot.Holder,current.Beneficiary(gun)) ||
                magazine.RoundCount() != shot.Count || magazine.RoundHolder.GetRound(0) != shot.Top) return;
            __state = shot;
        }

        private static void AfterFeed(bool __result, Shot __state)
        {
            if (!__result || !__state.Magazine || __state.Magazine.RoundCount() != __state.Count-1) return;
            // A distinct round keeps the chamber's fired flag out of the magazine.
            __state.Magazine.RoundHolder.TryLoadRound(new RoundData(__state.Top.def),0);
        }

        public void Dispose()
        {
            PortGameEvents.Shot -= Discharged;
            current = null;
            shots.Clear();
            patch.UnpatchSelf();
        }
    }
}
