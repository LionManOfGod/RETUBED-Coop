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
        private Func<float> regenRate, regenLimit;
        private System.Reflection.FieldInfo regenShared;
        private readonly Dictionary<Squad.Member, float> mending = new Dictionary<Squad.Member, float>();

        private void FindRegen()
        {
            regenRate = regenLimit = null;
            regenShared = null;
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(RegenId, out var mod) || !mod.Instance) return;
            var type = mod.Instance.GetType().Assembly.GetType("Regeneration");
            var local = type == null ? null : AccessTools.Method(type, "Local");
            regenShared = type == null ? null : AccessTools.Field(type, "Shared");
            // Versions before 1.1.0 have no setting and heal one percent.
            regenRate = local != null ? (Func<float>)Delegate.CreateDelegate(typeof(Func<float>), local) : () => 1;
            // Versions before 1.2.0 heal all the way.
            var limit = type == null ? null : AccessTools.Method(type, "Limit");
            regenLimit = limit != null ? (Func<float>)Delegate.CreateDelegate(typeof(Func<float>), limit) : () => 100;
            // The mod leaves the healing to co-op while this is set.
            regenShared?.SetValue(null, (Func<bool>)(() => session != null));
        }

        private void LeaveRegen()
        {
            regenShared?.SetValue(null, null);
            regenShared = null;
            regenRate = regenLimit = null;
        }

        // Host only.
        private void MendParty()
        {
            var facility = Singleton<Facility>.I;
            if (!facility || facility.State != Facility.GameState.Playing) return;
            if (session.Raid)
            {
                long now = clock.ElapsedMilliseconds;
                MendRaider(local, now);
                foreach (var target in targets.Values) MendRaider(target.Member, now);
                return;
            }
            if (regenRate == null) return;
            float percent = Mathf.Clamp(regenRate(), 0, 20);
            float upTo = Mathf.Clamp(regenLimit(), 0, 100) / 100;
            Mend(local, percent, upTo);
            foreach (var target in targets.Values) Mend(target.Member, percent, upTo);
        }

        private void Mend(Squad.Member member, float percent, float upTo)
        {
            float missing = member.Maximum * upTo - member.Health;
            if (percent <= 0 || member.Phase != Life.Standing || !member.Connected || missing <= 0) { mending.Remove(member); return; }
            mending.TryGetValue(member, out float due);
            due += member.Maximum * percent / 100 * Mathf.Min(1, Time.unscaledDeltaTime); // Real time, also on a slow computer.
            // Whole points, so this does not send a new number every frame.
            if (due < Mathf.Min(1, missing)) { mending[member] = due; return; }
            mending[member] = 0;
            Mended += due;
            member.Heal(Mathf.Min(due, missing));
        }
    }
}
