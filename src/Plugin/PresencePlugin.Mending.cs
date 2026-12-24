using System;
using System.Collections.Generic;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Hit Feedback & Regen lets a player recover slowly. The host keeps everybody's
    // health, so in co-op the host's setting heals the whole party from here. Nobody
    // else needs the mod, and what a guest has set does nothing.
    public sealed partial class PresencePlugin
    {
        private const string RegenId = "local.retubed.hitfeedback";
        internal static float Mended;
        private Func<float> regenRate;
        private System.Reflection.FieldInfo regenShared;
        private readonly Dictionary<Squad.Member, float> mending = new Dictionary<Squad.Member, float>();

        private void FindRegen()
        {
            regenRate = null;
            regenShared = null;
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(RegenId, out var mod) || !mod.Instance) return;
            var type = mod.Instance.GetType().Assembly.GetType("Regeneration");
            var local = type == null ? null : AccessTools.Method(type, "Local");
            regenShared = type == null ? null : AccessTools.Field(type, "Shared");
            // Versions before 1.1.0 have no setting and heal one percent.
            regenRate = local != null ? (Func<float>)Delegate.CreateDelegate(typeof(Func<float>), local) : () => 1;
            // The mod leaves the healing to co-op while this is set.
            regenShared?.SetValue(null, (Func<bool>)(() => session != null));
        }

        private void LeaveRegen()
        {
            regenShared?.SetValue(null, null);
            regenShared = null;
            regenRate = null;
        }

        // Host only.
        private void MendParty()
        {
            var facility = Singleton<Facility>.I;
            if (regenRate == null || !facility || facility.State != Facility.GameState.Playing) return;
            float percent = Mathf.Clamp(regenRate(), 0, 20);
            Mend(local, percent);
            foreach (var target in targets.Values) Mend(target.Member, percent);
        }

        private void Mend(Squad.Member member, float percent)
        {
            float missing = member.Maximum - member.Health;
            if (percent <= 0 || member.Phase != Life.Standing || !member.Connected || missing <= 0) { mending.Remove(member); return; }
            mending.TryGetValue(member, out float due);
            due += member.Maximum * percent / 100 * Time.deltaTime;
            // Whole points, so this does not send a new number every frame.
            if (due < Mathf.Min(1, missing)) { mending[member] = due; return; }
            mending[member] = 0;
            Mended += due;
            member.Heal(due);
        }
    }
}
