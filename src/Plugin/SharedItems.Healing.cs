using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using Footlong.Damage;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed class NativeHealing : IDisposable
    {
        private static Player owner;
        private static Squad.Member member;
        private readonly Harmony patch = new Harmony("org.retubed.coop.healing");

        public NativeHealing(Player player, Squad.Member local)
        {
            owner = player;
            member = local;
            patch.Patch(AccessTools.Method(typeof(Player), nameof(Player.Heal)),
                prefix: new HarmonyMethod(typeof(NativeHealing), nameof(Before)),
                postfix: new HarmonyMethod(typeof(NativeHealing), nameof(After)));
        }

        private static void Before(Player __instance, out float __state) => __state = __instance.CurrentHealth;
        private static void After(Player __instance, float __state)
        {
            if (__instance == owner) member.Heal(__instance.CurrentHealth - __state);
        }

        public void Dispose()
        {
            patch.UnpatchSelf();
            owner = null;
            member = null;
        }
    }

    internal sealed partial class SharedItems
    {
        // Only HealingStatusEffect is admitted. All damage still enters through the squad.
        private sealed class Patient : IEntityHealth
        {
            private readonly Squad.Member member;
            internal readonly StatusEffectCollection Effects;
            public Patient(Squad.Member member)
            {
                this.member = member;
                Effects = new StatusEffectCollection(this);
            }
            public IStatusEffectCollection StatusEffects => Effects;
            public float CurrentHealth => member.Health;
            public float MaxHealth => member.Maximum;
            public float CurrentMustard => 0;
            public float MaxMustard => 0;
            public void Heal(float amount) => member.Heal(amount);
            public void Damage(DamageSummary hit) => throw new NotSupportedException();
            public void Kill(DamageSummary hit) => throw new NotSupportedException();
            public void Bleed(float amount, DamageSummary hit) => throw new NotSupportedException();
        }

        private static readonly System.Reflection.FieldInfo effect = AccessTools.Field(typeof(PowerupCapsule),"statusEffect"),
            behavior = AccessTools.Field(typeof(PowerupCapsule),"statusEffectBehavior"),
            magnitude = AccessTools.Field(typeof(PowerupCapsule),"statusEffectMagnitude"),
            duration = AccessTools.Field(typeof(PowerupCapsule),"statusEffectDuration");
        private readonly Dictionary<Squad.Member,Patient> patients = new Dictionary<Squad.Member,Patient>();
        private readonly List<Interactable> consumed = new List<Interactable>();

        public void TickHealing()
        {
            foreach (var pair in patients)
            {
                if (!pair.Key.Connected || pair.Key.Phase != Life.Standing) pair.Value.Effects.Clear();
                else pair.Value.Effects.Update();
            }
        }

        private bool TryHeal(Interactable item, Body body, long now)
        {
            var lease = body.Lease;
            if (!session.Playing || session.Sandbox || !body.Driven || lease.Stored ||
                !targets.TryGetValue(lease.Owner,out var target) || !target.Active ||
                !session.Tracks.TryGetValue(lease.Owner,out var track)) return false;
            long age = now - track.ReceivedAt;
            if (age < 0 || age > 150 || CurrentHolder(item,now) != lease.Owner)
            {
                body.Crush?.Reset();
                return false;
            }
            var pose = track.Latest;
            if (body.Crush == null || body.CrushEpoch != lease.Epoch || body.CrushHand != lease.Hand)
            {
                body.Crush = new TriggerLatch();
                body.CrushEpoch = lease.Epoch;
                body.CrushHand = lease.Hand;
            }
            var grip = lease.Hand == Side.Left ? pose.LeftGrip : pose.RightGrip;
            bool squeeze = body.Crush.Read(grip.Trigger,age) > .8f;
            var mouth = Position(pose.Head) + Rotation(pose.Head) * player.Head.InverseTransformPoint(player.Mouth.position);
            if (!squeeze && (item.transform.position-mouth).sqrMagnitude >= .01f) return false;
            var capsule = body.Capsule;
            Type type = (SerializableType<StatusEffect>)behavior.GetValue(capsule);
            if (type != typeof(HealingStatusEffect) ||
                !((ExternalReference<StatusEffectDef>)effect.GetValue(capsule)).TryGetAsset(out var def)) return false;
            float seconds = (float)duration.GetValue(capsule);
            float amount = (float)magnitude.GetValue(capsule);
            var scaling = Singleton<DifficultyManager>.I.GetCurrentDifficulty().powerupDuration;
            if (scaling == DifficultyManager.PowerupDuration.Shorter) seconds *= .5f;
            if (scaling == DifficultyManager.PowerupDuration.Longer) seconds *= 1.5f;
            if (!(seconds > 0 && amount > 0)) return false;
            if (!patients.TryGetValue(target.Member,out var patient))
                patients.Add(target.Member,patient = new Patient(target.Member));
            patient.Effects.AddEffect(def,type,seconds,amount);
            consumed.Add(item);
            Debug.Log($"[Healing] Guest used capsule id={lease.Id} seconds={seconds} amount={amount} trigger={squeeze}");
            return true;
        }
    }
}
