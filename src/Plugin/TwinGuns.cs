using Footlong;
using Footlong.AI;
using FMODUnity;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // One gun in each hand. The game aims with both hands but only ever fires one of them,
    // and it would put one away to reload. Here both fire, and both are reloaded together.
    internal sealed class TwinGuns : MonoBehaviour
    {
        private RaidBots.Bot bot;
        private readonly SosigHoldable[] guns = new SosigHoldable[2];
        private readonly int[] last = new int[2];
        private readonly float[] fired = new float[2], mine = new float[2];
        private float readyAt;
        internal static int Together, Reloads, Single;
        internal bool Reloading => readyAt > 0;

        internal static void Start(Harmony patch)
        {
            Together = Reloads = Single = 0;
            RaidBots.StartBreakers(patch);
            HeavySteps.Start(patch);
            patch.Patch(AccessTools.Method(AccessTools.TypeByName("Footlong.AI.SosigBehaviorCombat"), "UpdateGunInHand"), prefix: new HarmonyMethod(typeof(TwinGuns), nameof(MayShoot)));
        }

        private static bool MayShoot(SosigGun gun) =>
            !(gun && gun.Holdable && gun.Holdable.heldBy?.hands is { } hands && hands && hands.TryGetComponent<TwinGuns>(out var twins) && twins.Reloading);

        internal static bool Busy(SosigHands hands) => hands.TryGetComponent<TwinGuns>(out var twins) && twins.Reloading;

        internal static void Give(RaidBots.Bot bot)
        {
            var hands = bot.Body.hands;
            if (!hands.TryGetComponent<TwinGuns>(out var twins)) twins = hands.gameObject.AddComponent<TwinGuns>();
            twins.bot = bot;
        }

        private void LateUpdate()
        {
            if (bot == null || !bot.Alive) return;
            var hands = bot.Body.hands;
            float now = Time.timeSinceLevelLoad;
            guns[0] = hands.DominantHand.Holding;
            guns[1] = hands.NonDominantHand.Holding;
            if (Reloading)
            {
                if (now < readyAt) return;
                readyAt = 0;
                foreach (var held in guns) if (held && held.Gun) held.Gun.Reload();
                Reloads++;
            }
            bool both = guns[0] && guns[0].Gun && guns[1] && guns[1].Gun;
            // With one gun left he is like anybody else.
            if (!both) { last[0] = last[1] = 0; return; }
            if (guns[0].Gun.RoundsLeft < 2 || guns[1].Gun.RoundsLeft < 2) { Reload(now); return; }
            for (int i = 0; i < 2; i++)
            {
                int left = guns[i].Gun.RoundsLeft;
                if (left < last[i] && now > mine[i]) { fired[i] = now; Single++; }
                last[i] = left;
            }
            int first = fired[0] >= fired[1] ? 0 : 1, other = 1 - first;
            guns[other].heldBy.Posture = guns[first].heldBy.Posture;
            var gun = guns[other].Gun;
            if (now > fired[first] + guns[first].Gun.fullAutoFireTime * 1.6f || fired[first] == 0 || now < mine[other] + gun.fullAutoFireTime) return;
            if (Vector3.Angle(gun.Muzzle.forward, guns[first].Gun.Muzzle.forward) > 14) return;
            mine[other] = now;
            gun.TryToFire();
            last[other] = gun.RoundsLeft;
            Together++;
        }

        private void Reload(float now)
        {
            float takes = 0;
            foreach (var held in guns) takes = Mathf.Max(takes, held.Gun.reloadDuration);
            // Two big magazines.
            takes = Mathf.Max(takes, 1) * 1.7f;
            readyAt = now + takes;
            foreach (var held in guns) held.heldBy.ReloadAnim(takes, false);
            if (!guns[0].Gun.reloadSound.IsNull) Singleton<global::Audio>.I.PlaySound(guns[0].Gun.reloadSound, new SoundParams { Transform = transform, OcclusionGroup = AudioOcclusionGroup.Near });
            BotVoice.Say(bot, "reload");
        }
    }
}
