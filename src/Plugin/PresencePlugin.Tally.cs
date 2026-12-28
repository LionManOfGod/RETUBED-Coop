using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using Footlong.Damage;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Kills and damage for everybody's scoreboard (PoseSession.Tally).
    public sealed partial class PresencePlugin
    {
        private static readonly AccessTools.FieldRef<Facility, FacilityScoreTracker> scoreOf = AccessTools.FieldRefAccess<Facility, FacilityScoreTracker>("scoreTracker");
        private static bool tallyPatched;
        private static PresencePlugin tallyHost;
        private readonly Dictionary<ulong, float> healthBefore = new Dictionary<ulong, float>();

        // Every frame in a level.
        private void UpdateTally()
        {
            tallyHost = this;
            if (!tallyPatched)
            {
                tallyPatched = true;
                try { new Harmony("lionmanofgod.coop.tally").Patch(AccessTools.Method(typeof(FacilityScoreTracker), "OnEventTracked"), postfix: new HarmonyMethod(typeof(PresencePlugin), nameof(Tallied))); }
                catch (Exception error) { Logger.LogWarning("Guests' kills are not on their scoreboards. " + error.Message); }
            }
            if (!guest)
            {
                foreach (var pair in targets)
                {
                    float health = pair.Value.Member.Phase == Life.Standing ? pair.Value.Member.Health : 0;
                    if (healthBefore.TryGetValue(pair.Key, out float before) && health < before) session.TallyOf(pair.Key).Taken += before - health;
                    healthBefore[pair.Key] = health;
                }
                return;
            }
            ShowTally();
        }

        private void ShowTally()
        {
            if (!guest || session == null) return;
            var level = Singleton<Facility>.I;
            if (session.OwnTally is not { } own || !level || !(scoreOf(level) is { } tracker) || !tracker || tracker.Score == null) return;
            var score = tracker.Score;
            score.kills = own.Kills;
            score.killPoints = own.Points;
            score.civilianKills = own.Civilians;
            score.damageDealt = own.Dealt;
            score.damageTaken = own.Taken;
        }

        // The same rules as the game's own count, for the guests.
        private static void Tallied(EventTracker.EventType __0, object __1, object[] __2)
        {
            var at = tallyHost;
            if (!at || at.guest || at.session == null || !at.session.Playing || __2 == null) return;
            if (__0 == EventTracker.EventType.TakeDamage && __2.Length > 0 && __2[0] is DamageSummary hit && !(__1 is Player))
            {
                if (At(hit.source) is { } dealer && !(__1 is Sosig { profile: { } hurt } && !hurt.damageGivesPoints)) dealer.Dealt += Mathf.Max(0, hit.amount);
            }
            else if (__0 == EventTracker.EventType.Kill && __2.Length > 1 && __2[1] is DamageSource source && At(source) is { } killer)
            {
                if (__2[0] is SosigProfile profile)
                {
                    if (profile.IsCivilian) { killer.Civilians++; return; }
                    killer.Kills++;
                    killer.Points += profile.killPoints;
                }
                else if (__2[0] is ItemWeenieDef machine) { killer.Kills++; killer.Points += killPoints(machine); }
            }

            PoseSession.Tally At(DamageSource from)
            {
                foreach (var pair in at.targets) if (pair.Value.Id == from.entity) return at.session.TallyOf(pair.Key);
                return null;
            }
        }

        private static readonly AccessTools.FieldRef<ItemWeenieDef, int> killPoints = AccessTools.FieldRefAccess<ItemWeenieDef, int>("_killPoints");
    }
}
