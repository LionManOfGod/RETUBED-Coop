using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The game never saves a grenade with its pin out. A hand-over has to keep the
    // pins, the lever, the cap and the time that is left. A cracked fuel cell stays cracked.
    internal static class Charge
    {
        // The game counts a tech grenade down in a coroutine nobody can read.
        private sealed class Countdown : MonoBehaviour { internal float Ends; }

        // The game rolls the fuse time in Start, after the item was restored.
        private sealed class Fuse : MonoBehaviour
        {
            internal float Timer, Impact;
            private void LateUpdate()
            {
                if (TryGetComponent<HandGrenade>(out var grenade))
                {
                    var fields = Traverse.Create(grenade);
                    fields.Field("timerFuzeTimer").SetValue(Timer);
                    fields.Field("impactFuzeTimer").SetValue(Impact);
                }
                Destroy(this);
            }
        }

        private static T Get<T>(object owner, string name) => Traverse.Create(owner).Field<T>(name).Value;
        private static void Set(object owner, string name, object value) => Traverse.Create(owner).Field(name).SetValue(value);

        // Patched onto TechGrenade.Activate.
        internal static void Started(TechGrenade __instance)
        {
            if (!__instance.Activated || __instance.TryGetComponent<Countdown>(out _)) return;
            __instance.gameObject.AddComponent<Countdown>().Ends = Time.time + Get<float>(__instance, "countdownDuration");
        }

        // It will go off by itself, or may as soon as it is let go.
        internal static bool Live(GameObject item) =>
            item.TryGetComponent<TechGrenade>(out var tech) ? tech.Activated :
            item.TryGetComponent<HandGrenade>(out var grenade) && grenade.PinPulled();

        internal static bool Explosive(GameObject item) => item.TryGetComponent<TechGrenade>(out _) || item.TryGetComponent<HandGrenade>(out _);

        internal static byte[] Save(GameObject item)
        {
            if (item.TryGetComponent<TechGrenade>(out var tech))
            {
                if (!tech.Activated) return Array.Empty<byte>();
                float left = item.TryGetComponent<Countdown>(out var timer) ? timer.Ends - Time.time : 1;
                return Pack(2, 0, Mathf.Max(.05f, left));
            }
            if (item.GetComponentInChildren<SimpleDestructible>(true) is { } cell && cell) return Pack(3, 0, Get<float>(cell, "health"));
            if (!item.TryGetComponent<HandGrenade>(out var grenade)) return Array.Empty<byte>();
            var cap = Get<HandGrenade.ThreadedCap>(grenade, "cap");
            float turns = Get<bool>(grenade, "hasCap") ? Get<float>(cap, "posTurns") : 0;
            int flags = (Get<HandGrenade.Pin>(grenade, "safetyPin").Pulled ? 1 : 0) | (Get<HandGrenade.Pin>(grenade, "spoonPin").Pulled ? 2 : 0) |
                (Get<bool>(grenade, "spoonDetached") ? 4 : 0) | (cap.Detached ? 8 : 0) |
                (Get<bool>(grenade, "ribbonPinDetached") ? 16 : 0) | (Get<bool>(grenade, "fuzeEngaged") ? 32 : 0);
            return flags == 0 && turns == 0 ? Array.Empty<byte>() :
                Pack(1, (byte)flags, Get<float>(grenade, "timerFuzeTimer"), Get<float>(grenade, "impactFuzeTimer"), turns);
        }

        private static byte[] Pack(byte kind, byte flags, params float[] values)
        {
            var data = new List<byte> { kind, flags };
            foreach (float value in values) data.AddRange(BitConverter.GetBytes(value));
            return data.ToArray();
        }

        internal static void Load(GameObject item, byte[] data)
        {
            if (data.Length == 6 && data[0] == 2 && item.TryGetComponent<TechGrenade>(out var tech))
            {
                Set(tech, "countdownDuration", Mathf.Clamp(BitConverter.ToSingle(data, 2), .05f, 10));
                Set(tech, "activateSound", default(FMODUnity.EventReference));
                tech.Activate();
                return;
            }
            if (data.Length == 6 && data[0] == 3 && item.GetComponentInChildren<SimpleDestructible>(true) is { } cell && cell)
            {
                float left = BitConverter.ToSingle(data, 2);
                if (left < Get<float>(cell, "health")) Set(cell, "health", left);
                return;
            }
            if (data.Length != 14 || data[0] != 1 || !item.TryGetComponent<HandGrenade>(out var grenade)) return;
            int flags = data[1];
            if ((flags & 1) != 0) Pull(Get<HandGrenade.Pin>(grenade, "safetyPin"));
            if ((flags & 2) != 0) Pull(Get<HandGrenade.Pin>(grenade, "spoonPin"));
            if ((flags & 4) != 0)
            {
                Set(grenade, "spoonDetached", true);
                Hide(Get<Transform>(grenade, "spoonTransform"));
            }
            float turns = BitConverter.ToSingle(data, 10);
            var cap = Get<HandGrenade.ThreadedCap>(grenade, "cap");
            if ((flags & 8) != 0)
            {
                Set(cap, "detached", true);
                if (cap.GrabPoint) cap.GrabPoint.enabled = false;
                Hide(Get<GameObject>(cap, "objectAttached")?.transform);
            }
            else if (turns != 0 && Get<Transform>(cap, "transform") is { } thread && thread)
            {
                var axis = Get<Vector3>(cap, "axis");
                Set(cap, "posTurns", turns);
                thread.localPosition = Get<Vector3>(cap, "startPos") + axis * (turns * Get<float>(cap, "millimetersPerTurn") * .001f);
                thread.localRotation = Get<Quaternion>(cap, "startRot") * Quaternion.Euler(axis * (turns * 360));
            }
            if ((flags & 16) != 0)
            {
                Set(grenade, "ribbonPinDetached", true);
                Hide(Get<GameObject>(grenade, "ribbonPinObjectAttached")?.transform);
            }
            if ((flags & 32) == 0) return;
            Set(grenade, "fuzeEngaged", true);
            // A burning grenade cannot be stored. The game does the same.
            if (item.TryGetComponent<Storable>(out var stored)) Object.Destroy(stored);
            var fuse = item.AddComponent<Fuse>();
            fuse.Timer = Mathf.Max(0, BitConverter.ToSingle(data, 2));
            fuse.Impact = Mathf.Max(0, BitConverter.ToSingle(data, 6));
        }

        private static void Pull(HandGrenade.Pin pin)
        {
            Set(pin, "_posNrm", 1f);
            Set(pin, "_pulled", true);
            if (pin.GrabPoint) pin.GrabPoint.enabled = false;
            Hide(Get<GameObject>(pin, "objectUnpulled")?.transform);
        }

        internal static void TrialPull(HandGrenade grenade)
        {
            foreach (var (has, pin) in new[] { ("hasSafetyPin", "safetyPin"), ("hasSpoonPin", "spoonPin") })
                if (Get<bool>(grenade, has)) Pull(Get<HandGrenade.Pin>(grenade, pin));
        }

        private static void Hide(Transform part) { if (part) part.gameObject.SetActive(false); }

        internal static void Explode(GameObject item, DamageSource source)
        {
            if (item.TryGetComponent<TechGrenade>(out var tech)) { tech.SetDamageSource(source); tech.Explode(); return; }
            var grenade = item.GetComponent<HandGrenade>();
            // The blast itself is only loaded in Start.
            AccessTools.Method(typeof(HandGrenade), "Start").Invoke(grenade, null);
            grenade.SetDamageSource(source);
            AccessTools.Method(typeof(HandGrenade), "Explode").Invoke(grenade, null);
        }
    }
}
