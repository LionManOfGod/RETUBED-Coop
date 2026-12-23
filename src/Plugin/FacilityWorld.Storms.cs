using Footlong;
using HarmonyLib;
using UnityEngine;
using Volume = UnityEngine.Rendering.Volume;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Storm timing is random on each computer. Guests stop their own rolls and
    // follow the host's current strength.
    internal sealed partial class FacilityWorld
    {
        private const string ClockKey = "retubed.coop.timestorm";
        private static AccessTools.FieldRef<GravityStormWeather,T> Heavy<T>(string name) => AccessTools.FieldRefAccess<GravityStormWeather,T>(name);
        private static AccessTools.FieldRef<TimeStormWeather,T> Clock<T>(string name) => AccessTools.FieldRefAccess<TimeStormWeather,T>(name);
        private static readonly AccessTools.FieldRef<GravityStormWeather,float> pull = Heavy<float>("currentGravityMul");
        private static readonly AccessTools.FieldRef<GravityStormWeather,Volume> heavyLook = Heavy<Volume>("increasePFX"), lightLook = Heavy<Volume>("decreasePFX");
        private static readonly AccessTools.FieldRef<GravityStormWeather,ParticleSystem> heavyDust = Heavy<ParticleSystem>("increaseParticles"),
            lightDust = Heavy<ParticleSystem>("decreaseParticles");
        private static readonly AccessTools.FieldRef<TimeStormWeather,Volume> slowLook = Clock<Volume>("slowdownVFX"), fastLook = Clock<Volume>("speedupVFX");
        private static readonly AccessTools.FieldRef<TimeStormWeather,bool> slowsWalking = Clock<bool>("affectLocomotion");

        private GravityStormWeather gravity;
        private TimeStormWeather clock;
        private long nextWeather;
        private float hostGravity = 1, hostGravityLook, hostClock = 1, hostClockLook, shownClock;

        private void FindStorms()
        {
            if (now < nextWeather) return;
            nextWeather = now + 2000;
            if (!gravity) gravity = Object.FindFirstObjectByType<GravityStormWeather>();
            if (!clock) clock = Object.FindFirstObjectByType<TimeStormWeather>();
        }

        private static float Weight(Volume volume) => volume ? Mathf.Clamp01(volume.weight) : 0;

        private void CaptureStorms()
        {
            FindStorms();
            state.Gravity = gravity ? Mathf.Clamp(pull(gravity),0,10) : 1;
            state.GravityLook = gravity ? Mathf.Clamp(Weight(heavyLook(gravity))-Weight(lightLook(gravity)),-1,1) : 0;
            state.Clock = clock ? Mathf.Clamp(SharedItems.HostTimescale("timestorm"),.1f,4) : 1;
            state.ClockLook = clock ? Mathf.Clamp(Weight(slowLook(clock))-Weight(fastLook(clock)),-1,1) : 0;
        }

        private void ReceiveStorms(WorldSnapshot latest)
        {
            FindStorms();
            hostGravity = latest.Gravity;
            hostGravityLook = latest.GravityLook;
            hostClock = latest.Clock;
            hostClockLook = latest.ClockLook;
            if (gravity)
            {
                gravity.StopAllCoroutines();
                Emit(heavyDust(gravity),hostGravityLook > .01f);
                Emit(lightDust(gravity),hostGravityLook < -.01f);
            }
            if (!clock) return;
            clock.StopAllCoroutines();
            SharedItems.Mirror(1,"timestorm",true);
            // Each sample outlasts the next few packets, then eases out if they stop.
            if (hostClock != 1 || shownClock != 1) SharedItems.Mirror(hostClock,ClockKey,slowsWalking(clock));
            shownClock = hostClock;
        }

        private static void Emit(ParticleSystem system, bool on)
        {
            if (!system) return;
            var emission = system.emission;
            emission.enabled = on;
        }

        private static void Blend(Volume volume, float weight)
        {
            if (volume) volume.weight = Mathf.MoveTowards(volume.weight,Mathf.Max(0,weight),Time.unscaledDeltaTime*4);
        }

        private void UpdateStorms()
        {
            if (!received || mismatched) return;
            if (gravity)
            {
                pull(gravity) = Mathf.MoveTowards(pull(gravity),hostGravity,Time.unscaledDeltaTime*8);
                Blend(heavyLook(gravity),hostGravityLook);
                Blend(lightLook(gravity),-hostGravityLook);
            }
            if (!clock) return;
            Blend(slowLook(clock),hostClockLook);
            Blend(fastLook(clock),-hostClockLook);
        }

        private void StopStorms()
        {
            if (guest && clock) SharedItems.Mirror(1,ClockKey,true);
        }
    }
}
