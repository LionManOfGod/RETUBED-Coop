using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using TimedEffect = RetubedCoop.PoseSession.TimedEffect;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        private StatusEffect ghostView, shieldView, gravityView, ammoView, quadView, muscleView;
        private uint lastCleanse;

        private void ApplyEffects(uint clear, TimedEffect ghost, TimedEffect shield, TimedEffect gravity, TimedEffect ammo, TimedEffect quad, TimedEffect muscle)
        {
            if (!player || !(player.StatusEffects is StatusEffectCollection effects)) return;
            if (clear != 0 && clear != lastCleanse)
            {
                lastCleanse = clear;
                effects.Clear();
                ghostView = shieldView = gravityView = ammoView = quadView = muscleView = null;
            }
            Mirror(effects, ref ghostView, CommonStatusEffects.Ghost, typeof(StatusEffect), ghost);
            Mirror(effects, ref shieldView, CommonStatusEffects.DamageResistance, typeof(StatusEffect), shield);
            Mirror(effects, ref muscleView, CommonStatusEffects.MuscleMeat, typeof(StatusEffect), muscle);
            Mirror(effects, ref quadView, CommonStatusEffects.QuadDamage, typeof(StatusEffect), quad);
            Mirror(effects, ref ammoView, CommonStatusEffects.InfiniteAmmo, typeof(StatusEffect), ammo);
            Mirror(effects, ref gravityView, CommonStatusEffects.LowGravity, typeof(LowGravityStatusEffect), gravity);
        }

        private static void Mirror(StatusEffectCollection effects, ref StatusEffect view,
            StatusEffectDef def, Type behaviorType, TimedEffect state)
        {
            if (state.Seconds == 0)
            {
                if (view != null) effects.RemoveEffect(view);
                view = null;
                return;
            }
            if (view == null || !effects.Contains(view))
            {
                effects.AddEffect(def,behaviorType,state.Seconds,state.Magnitude);
                view = effects.Last(e => e.Def == def);
            }
            view.RemainingDuration = state.Seconds;
            view.Magnitude = state.Magnitude;
            view.InitialDuration = System.Math.Max(view.InitialDuration,state.Seconds);
        }

        private void ClearMirroredEffects()
        {
            if (!guest || !player || !(player.StatusEffects is StatusEffectCollection effects)) return;
            if (ghostView != null) effects.RemoveEffect(ghostView);
            if (shieldView != null) effects.RemoveEffect(shieldView);
            if (muscleView != null) effects.RemoveEffect(muscleView);
            if (quadView != null) effects.RemoveEffect(quadView);
            if (ammoView != null) effects.RemoveEffect(ammoView);
            if (gravityView != null) effects.RemoveEffect(gravityView);
        }
    }
}
