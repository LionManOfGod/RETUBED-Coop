using FMOD.Studio;
using FMODUnity;
using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // The Berserker's footsteps: the game's own step, deeper and louder, with a second one far below it, and heard from further away.
    internal static class HeavySteps
    {
        internal const float Range = 45, Volume = 4;
        // Faster than this he is in the air.
        internal const float Flies = 15;
        internal static int Steps;
        internal static float Took;
        private static readonly AccessTools.FieldRef<SosigBody, EventReference> soundOf = AccessTools.FieldRefAccess<SosigBody, EventReference>("footstepSound");
        private static EventReference step;

        internal static void Start(Harmony patch) => patch.Patch(AccessTools.Method(typeof(SosigBody), "TickFootsteps"),
            prefix: new HarmonyMethod(typeof(HeavySteps), nameof(Before)), postfix: new HarmonyMethod(typeof(HeavySteps), nameof(After)));

        // His body keeps count of its steps and plays nothing itself.
        internal static void Give(SosigBody body)
        {
            ref var sound = ref soundOf(body);
            if (!sound.IsNull) step = sound;
            // One who is made like the Stalker has none. Then it is anybody else's.
            else if (step.IsNull) foreach (var other in Resources.FindObjectsOfTypeAll<SosigBody>()) if (other && !soundOf(other).IsNull) { step = soundOf(other); break; }
            Debug.Log($"[Bots] The Berserker's heavy steps: own={!sound.IsNull} found={!step.IsNull}.");
            sound = default;
            body.gameObject.AddComponent<Tread>();
        }

        private sealed class Tread : MonoBehaviour { }

        private static void Before(float ___bobTick, out float __state) => __state = ___bobTick;
        private static void After(SosigBody __instance, float ___bobTick, float __state)
        {
            if (___bobTick >= __state || !__instance.TryGetComponent<Tread>(out _)) return;
            var hips = __instance.links[0];
            if (hips && !(hips.rigidbody && hips.rigidbody.velocity.sqrMagnitude > Flies * Flies)) Play(step, hips.transform.position);
        }

        internal static void Play(EventReference sound, Vector3 at)
        {
            var player = Singleton<Player>.I;
            var all = Singleton<global::Audio>.I;
            if (sound.IsNull || !all || !player || !player.Head || (player.Head.position - at).sqrMagnitude > Range * Range) return;
            Steps++;
            all.PlaySound(sound, new Low(.65f) { WorldPos = at });
            all.PlaySound(sound, new Low(.4f) { WorldPos = at });
        }

        private sealed class Low : SoundParams
        {
            private readonly float pitch;
            internal Low(float deep)
            {
                pitch = deep;
                OcclusionGroup = AudioOcclusionGroup.Near;
                OcclusionInterval = 0;
                ExtraParameters = new[] { ("Intensity", 1f), ("Pitch", -2f) };
            }
            public override void Apply(EventInstance evt)
            {
                base.Apply(evt);
                evt.setPitch(pitch);
                evt.setVolume(Volume);
                evt.setProperty(EVENT_PROPERTY.MAXIMUM_DISTANCE, Range);
                evt.getVolume(out Took);
            }
        }
    }
}
