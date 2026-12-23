using System;
using System.Collections.Generic;
using TimedEffect = RetubedCoop.PoseSession.TimedEffect;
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
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.healing");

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
        // Only healing ticks here. Other capsule effects are timers for the
        // host's combat logic and the holder's local status collection.
        private sealed class Patient : IEntityHealth
        {
            private readonly Squad.Member member;
            internal readonly StatusEffectCollection Effects;
            internal uint Cleanse;
            internal long NextSend;
            internal ulong Owner;
            internal TimedEffect Read(StatusEffectDef def) =>
                Effects.TryGetStatusEffect(def,out var state) ?
                    new TimedEffect(state.RemainingDuration,state.Magnitude) : default;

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
            cleanse = AccessTools.Field(typeof(PowerupCapsule),"isCleansePowerup"),
            behavior = AccessTools.Field(typeof(PowerupCapsule),"statusEffectBehavior"),
            magnitude = AccessTools.Field(typeof(PowerupCapsule),"statusEffectMagnitude"),
            duration = AccessTools.Field(typeof(PowerupCapsule),"statusEffectDuration");
        private readonly Dictionary<Squad.Member,Patient> patients = new Dictionary<Squad.Member,Patient>();
        private readonly List<Interactable> consumed = new List<Interactable>();

        private Patient PatientFor(Squad.Member member)
        {
            if (!patients.TryGetValue(member,out var patient))
                patients.Add(member,patient = new Patient(member));
            return patient;
        }

        internal StatusEffectCollection EffectsFor(Squad.Member member) => PatientFor(member).Effects;

        public void TickEffects(long now)
        {
            SyncSlowdown(now);
            foreach (var pair in patients)
            {
                var patient = pair.Value;
                if (!pair.Key.Connected || pair.Key.Phase != Life.Standing) patient.Effects.Clear();
                else patient.Effects.Update();
                if (!targets.TryGetValue(patient.Owner,out var target) || target.Member != pair.Key) continue;
                SyncEffects(patient,target,now);
            }
        }

        private void SyncEffects(Patient patient, RemoteTarget target, long now)
        {
            var ghost = patient.Read(CommonStatusEffects.Ghost);
            var shield = patient.Read(CommonStatusEffects.DamageResistance);
            var ammo = patient.Read(CommonStatusEffects.InfiniteAmmo);
            var quad = patient.Read(CommonStatusEffects.QuadDamage);
            var muscle = patient.Read(CommonStatusEffects.MuscleMeat);
            target.Muscle = muscle.Magnitude;
            target.QuadDamage = quad.Seconds > 0;
            target.InfiniteAmmo = ammo.Seconds > 0;
            target.Ghost = ghost.Seconds > 0;
            target.Resistance = shield.Magnitude;
            if (now < patient.NextSend) return;
            session.PublishEffects(patient.Owner,patient.Cleanse,ghost,shield,patient.Read(CommonStatusEffects.LowGravity),ammo,quad,muscle);
            patient.NextSend = now + 150;
        }

        private bool TryUseCapsule(Interactable item, Body body, long now)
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
            if (!Swallow(body.Capsule,items[body.Content].name,lease.Owner,target,lease.Id,now)) return false;
            consumed.Add(item);
            return true;
        }

        // A guest crushed a real one in their own game.
        internal bool UseCapsule(ulong owner, uint content, long now)
        {
            if (!session.Playing || session.Sandbox || !targets.TryGetValue(owner,out var target) || !target.Active ||
                !items.TryGetValue(content,out var def)) return false;
            var asset = def.Prefab.GetHandle();
            try
            {
                if (!asset.Object || !asset.Object.TryGetComponent<PowerupCapsule>(out var capsule) ||
                    !Swallow(capsule,def.name,owner,target,++nextId,now)) return false;
                OrderCredit.TrackGuest(owner,EventTracker.EventType.UsePowerup,capsule,def);
                return true;
            }
            finally { asset.Release(); }
        }

        private bool Swallow(PowerupCapsule capsule, string name, ulong owner, RemoteTarget target, uint id, long now)
        {
            bool clear = (bool)cleanse.GetValue(capsule);
            var key = (ExternalReference<StatusEffectDef>)effect.GetValue(capsule);
            StatusEffectDef def = null;
            Type type = (SerializableType<StatusEffect>)behavior.GetValue(capsule);
            bool slow = !clear && type == typeof(SlowmoStatusEffect);
            if (!clear && (!key.TryGetAsset(out def) || !def ||
                (!slow && def != CommonStatusEffects.MuscleMeat && def != CommonStatusEffects.Healing && def != CommonStatusEffects.Ghost &&
                 def != CommonStatusEffects.DamageResistance && def != CommonStatusEffects.InfiniteAmmo &&
                 def != CommonStatusEffects.QuadDamage && def != CommonStatusEffects.LowGravity))) return false;
            bool healing = !clear && def == CommonStatusEffects.Healing;
            if (healing && type != typeof(HealingStatusEffect)) return false;
            float seconds = (float)duration.GetValue(capsule);
            float amount = (float)magnitude.GetValue(capsule);
            var scaling = Singleton<DifficultyManager>.I.GetCurrentDifficulty().powerupDuration;
            if (scaling == DifficultyManager.PowerupDuration.Shorter) seconds *= .5f;
            if (scaling == DifficultyManager.PowerupDuration.Longer) seconds *= 1.5f;
            if (!clear && (!(seconds > 0 && seconds <= 600 && amount > 0) || (!healing && !slow && amount > (def == CommonStatusEffects.MuscleMeat ? 16 : 1)))) return false;
            if (slow)
            {
                var manager = Singleton<TimeManager>.I;
                if (!manager || !(amount > 1 && amount <= 10)) return false;
                manager.StartSlowdown(1f/amount,seconds,.25f,.25f,true,"powerup");
                nextSlow = 0;
                Debug.Log($"[Effects] Guest Slowmo id={id} duration={seconds} scale={1f/amount}");
                return true;
            }
            var patient = PatientFor(target.Member);
            patient.Owner = owner;
            patient.NextSend = 0;
            if (clear)
            {
                patient.Effects.Clear();
                patient.Cleanse = id;
            }
            else patient.Effects.AddEffect(def,healing ? type : typeof(StatusEffect),seconds,amount);
            SyncEffects(patient,target,now);
            if (!healing) Debug.Log($"[Effects] Guest used {name} id={id}");
            else Debug.Log($"[Healing] Guest used capsule id={id} seconds={seconds} amount={amount}");
            return true;
        }
    }
}
