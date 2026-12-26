using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Presentation only. The particles here stand in when the real explosion is not loaded.
    internal sealed partial class BlastDisplay : IDisposable
    {
        private sealed class Burst
        {
            internal ParticleSystem Sparks;
            internal AudioSource Sound;
            internal float Started;
            internal BlastKind Kind;
        }

        private readonly PoseSession session;
        private readonly List<Burst> pool = new List<Burst>(12);
        private readonly Material[] colors = new Material[8];
        private readonly Material template;
        private readonly Transform listener;
        private AudioClip clip;

        internal BlastDisplay(PoseSession session, Transform head, Material template)
        {
            this.session = session;
            this.template = template;
            listener = head;
            session.BlastReceived += Show;
            LoadEffects();
        }

        private static AudioClip Boom()
        {
            const int rate = 24000;
            var samples = new float[rate];
            var noise = new System.Random(87);
            float low = 0;
            for (int i=0; i<samples.Length; i++)
            {
                float t = (float)i/rate;
                float n = (float)noise.NextDouble()*2-1;
                low += .12f*(n-low);
                samples[i] = .3f*n*Mathf.Exp(-55*t) + .6f*low*Mathf.Exp(-5*t) +
                    .26f*Mathf.Sin(2*Mathf.PI*(95*t-38*t*t))*Mathf.Exp(-9*t);
            }
            var sound = AudioClip.Create("Co-op distant blast",rate,1,rate,false);
            if (sound) sound.SetData(samples,0);
            return sound;
        }

        private Material Tint(BlastKind kind)
        {
            int index = (int)kind;
            if (colors[index]) return colors[index];
            Color tint = kind switch
            {
                BlastKind.Cryo => new Color(.25f,.85f,1),
                BlastKind.Volt => new Color(.2f,.4f,1),
                BlastKind.Gravity => new Color(.75f,.2f,1),
                BlastKind.Cleanse => new Color(.2f,1,.55f),
                BlastKind.Stun => Color.white,
                BlastKind.Chaff => Color.gray,
                _ => new Color(1,.42f,.08f)
            };
            var material = new Material(template);
            material.SetColor("_BaseColor",tint*1.6f);
            return colors[index] = material;
        }

        private Burst Create()
        {
            var obj = new GameObject("Co-op blast");
            var sparks = obj.AddComponent<ParticleSystem>();
            sparks.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = sparks.main;
            main.loop = false;
            main.playOnAwake = false;
            main.maxParticles = 48;
            main.gravityModifier = .65f;
            var emission = sparks.emission;
            emission.enabled = false;
            var shape = sparks.shape;
            shape.enabled = false;
            var size = sparks.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1,AnimationCurve.EaseInOut(0,1,1,0));
            var renderer = obj.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            var sound = obj.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            sound.spatialBlend = 1;
            sound.dopplerLevel = 0;
            sound.minDistance = 3;
            sound.maxDistance = 65;
            sound.rolloffMode = AudioRolloffMode.Linear;
            sound.volume = .55f * GameSound.Volume(false);
            var burst = new Burst { Sparks = sparks, Sound = sound };
            pool.Add(burst);
            return burst;
        }

        internal static float Reach = 65;
        private void Show(BlastKind kind, uint prefab, float x, float y, float z)
        {
            var origin = new Vector3(x,y,z);
            if (!listener || (listener.position-origin).sqrMagnitude > Reach*Reach) return;
            if (ShowNative(prefab, origin)) return;
            StandIns++;
            float now = Time.unscaledTime;
            Burst burst = null;
            foreach (var prior in pool)
            {
                float age = now-prior.Started;
                if (age < .08f && (prior.Sparks.transform.position-origin).sqrMagnitude < .01f)
                {
                    if (prior.Kind == BlastKind.Force)
                    {
                        prior.Kind = kind;
                        prior.Sparks.GetComponent<ParticleSystemRenderer>().sharedMaterial = Tint(kind);
                    }
                    return;
                }
                if (age >= 1 && !prior.Sound.isPlaying) burst = prior;
            }
            if (burst == null && pool.Count >= 12) return;
            burst ??= Create();
            burst.Started = now;
            burst.Kind = kind;
            var sparks = burst.Sparks;
            sparks.transform.position = origin;
            var renderer = sparks.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = Tint(kind);
            sparks.Clear();
            sparks.Play();
            var random = new System.Random(unchecked((int)(now*1000)));
            var particle = new ParticleSystem.EmitParams { startLifetime = .12f, startSize = .65f, velocity = Vector3.zero };
            sparks.Emit(particle,1);
            for (int i=0; i<36; i++)
            {
                float yDir = (float)random.NextDouble()*2-1;
                float angle = (float)random.NextDouble()*2*Mathf.PI;
                float r = Mathf.Sqrt(1-yDir*yDir);
                particle.velocity = new Vector3(r*Mathf.Cos(angle),yDir,r*Mathf.Sin(angle))*(2+(float)random.NextDouble()*5);
                particle.startLifetime = .18f+.55f*(float)random.NextDouble();
                particle.startSize = .035f+.085f*(float)random.NextDouble();
                sparks.Emit(particle,1);
            }
            if (!clip) clip = Boom();
            if (clip) burst.Sound.PlayOneShot(clip);
            if (RemoteHitbox.ArmorTrial && sparks.particleCount > 0 && renderer.mesh && renderer.sharedMaterial && clip)
                Debug.Log($"[Armor] PASS remote blast particles and spatial audio queued at {origin}.");
        }

        public void Dispose()
        {
            session.BlastReceived -= Show;
            ReleaseEffects();
            if (workshop) Object.Destroy(workshop);
            foreach (var burst in pool)
                if (burst.Sparks) Object.Destroy(burst.Sparks.gameObject);
            foreach (var material in colors) if (material) Object.Destroy(material);
            if (clip) Object.Destroy(clip);
        }
    }
}
