using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace RetubedCoop
{
    // The stars that circle the head of a dazed enemy, over a downed player. All of them when
    // the player goes down, and fewer with every blow that helps to wake them.
    internal sealed class Stars
    {
        internal const int Most = 6;
        private GameObject shown;
        private ParticleSystem system;
        private ParticleSystem.Particle[] each;
        private int count = -1;
        internal int Count => shown ? count : 0;
        internal int Drawn => system ? system.particleCount : 0;
        internal Transform Place => shown ? shown.transform : null;

        internal static int For(uint progress) => progress >= Squad.WakeFull ? 0 : Mathf.CeilToInt(Most * (1 - progress / (float)Squad.WakeFull));

        internal void Show(TrackedPose head, int wanted)
        {
            if (!shown && !Create()) return;
            shown.transform.position = new Vector3(head.X, head.Y + .42f, head.Z);
            shown.transform.rotation = Quaternion.identity;
            if (wanted == count) return;
            bool fewer = count >= 0 && wanted < count;
            count = wanted;
            var emission = system.emission;
            var burst = emission.GetBurst(0);
            burst.count = wanted;
            emission.SetBurst(0, burst);
            if (!fewer) { system.Clear(); system.Play(); return; }
            // The ones that are left keep circling.
            int now = system.GetParticles(each);
            system.SetParticles(each, Mathf.Min(now, wanted));
        }

        private bool Create()
        {
            var model = Enemy.Body ? Enemy.Body.links[3].GetComponentsInChildren<ParticleSystem>(true).FirstOrDefault(s => s.name.Contains("concussed")) : null;
            if (!model || model.emission.burstCount == 0) return false;
            shown = new GameObject("Co-op stars");
            var copy = Object.Instantiate(model.gameObject, shown.transform);
            copy.transform.localPosition = Vector3.zero;
            copy.transform.localScale = model.transform.lossyScale;
            system = copy.GetComponent<ParticleSystem>();
            each = new ParticleSystem.Particle[64];
            copy.SetActive(true);
            count = -1;
            return true;
        }

        internal void Dispose()
        {
            if (shown) Object.Destroy(shown);
            shown = null;
            count = -1;
        }
    }
}
