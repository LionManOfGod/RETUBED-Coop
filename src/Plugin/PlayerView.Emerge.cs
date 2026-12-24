using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace RetubedCoop
{
    // A player comes out of the respawner like the game's own characters: feet first, one
    // part after another, wobbling. Only the picture moves. The real player already stands
    // below the machine with a black screen, or has started to walk off.
    internal sealed partial class PlayerView
    {
        // From SosigExtruder: a part waits this far above the opening.
        private const float Inside = .3f, WobbleSpeed = 4, Wobble = 10, JoinSeconds = .35f;
        private Transform outlet;
        private float squeezeSeconds, squeezed, joined;
        private readonly HashSet<Renderer> veiled = new HashSet<Renderer>();
        internal bool Emerging => outlet;
        internal float Squeezed => squeezed;

        internal void Emerge(Transform from, float seconds)
        {
            outlet = from;
            squeezeSeconds = seconds;
            squeezed = joined = 0;
            // The body already stands there in this frame.
            Veil(skins);
        }

        private void ComeOut()
        {
            if (!Emerging) return;
            var head = markers[0].position;
            var place = outlet.position;
            var aside = new Vector3(place.x - head.x, 0, place.z - head.z);
            // Somebody who already walks away comes out faster.
            squeezed += Time.unscaledDeltaTime / squeezeSeconds * (1 + Mathf.Max(0, aside.magnitude - 1.5f));
            if (squeezed >= 1) joined += Time.unscaledDeltaTime / JoinSeconds;
            if (joined >= 1) { outlet = null; return; }
            float still = 1 - Mathf.SmoothStep(0, 1, joined), top = place.y + Inside;
            var up = Vector3.up * (Mathf.Max(0, top - bones[0].position.y) * (1 - Mathf.Clamp01(squeezed)));
            aside *= still;
            float Noise(float seed) => Wobble * still * (2 * Mathf.PerlinNoise1D(seed + Time.unscaledTime * WobbleSpeed) - 1);
            var tilt = Quaternion.Euler(Noise(0), 0, Noise(-50));
            var poses = bones.Select(b => (At: b.position + aside + up, Turn: tilt * b.rotation)).ToArray();
            root.position += aside + up;
            for (int i = 0; i < bones.Length; i++)
            {
                var at = poses[i].At;
                if (at.y > top && squeezed < 1) at = new Vector3(place.x, top, place.z);
                bones[i].SetPositionAndRotation(at, poses[i].Turn);
            }
        }

        // Hands and whatever they hold stay hidden until the body is out, and belts and
        // pouches until they are below the opening.
        private void Cover(HeldGunView[] hands, IEnumerable<Transform> held)
        {
            if (!Emerging) { if (veiled.Count > 0) Veil(null); return; }
            var hidden = new List<Renderer>();
            if (squeezed < 1)
            {
                void Hide(Transform t) { if (t) hidden.AddRange(t.GetComponentsInChildren<Renderer>(true)); }
                Hide(markers[1]);
                Hide(markers[2]);
                if (hands != null) foreach (var hand in hands) Hide(hand.Root);
                if (held != null) foreach (var item in held) Hide(item);
                for (int i = 0; i < root.childCount; i++)
                {
                    var child = root.GetChild(i);
                    if (child.position.y > outlet.position.y && System.Array.IndexOf(bones, child) < 0 &&
                        !(child.TryGetComponent<Renderer>(out var skin) && skins.Contains(skin))) Hide(child);
                }
            }
            Veil(hidden);
        }

        private void Veil(IEnumerable<Renderer> hidden)
        {
            foreach (var r in veiled) if (r) r.forceRenderingOff = false;
            veiled.Clear();
            if (hidden == null) return;
            foreach (var r in hidden) if (r && veiled.Add(r)) r.forceRenderingOff = true;
        }
    }
}
