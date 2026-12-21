using System;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Difficulty = Footlong.DifficultyManager.Difficulty;

namespace RetubedCoop
{
    internal sealed partial class RoomDifficulty
    {
        private readonly bool testing;
        private byte? original;
        private long connected;
        private bool changed, first, second, facility;
        private const byte Initial = 2 | (2 << 4), Updated = 2 << 2;
        internal bool Ready => !testing || (hooks == null ? changed : second);

        private static byte Preferences()
        {
            var settings = Singleton<Settings>.I.settings;
            return Pack(new Difficulty {
                playerDamageReceived = settings[Keys[0]].playerDamageValue,
                enemyDamageReceived = settings[Keys[1]].npcDamageValue,
                powerupDuration = settings[Keys[2]].powerUpDurationValue
            });
        }

        private static void ApplyTrial(byte value)
        {
            var d = Decode(value);
            var settings = Singleton<Settings>.I.settings;
            settings[Keys[0]].playerDamageValue = d.playerDamageReceived;
            settings[Keys[1]].npcDamageValue = d.enemyDamageReceived;
            settings[Keys[2]].powerUpDurationValue = d.powerupDuration;
        }

        private void TrialHost(long now)
        {
            if (!original.HasValue)
            {
                original = Preferences();
                ApplyTrial(Initial);
            }
            if (session.Tracks.Count == 0 || changed) return;
            if (connected == 0) connected = now;
            if (now-connected < 8000) return;
            ApplyTrial(Updated);
            changed = true;
            Debug.Log("[Difficulty] PASS host changed all three settings.");
        }

        private void TrialGuest(DifficultyManager manager)
        {
            if (!session.Difficulty.HasValue) return;
            original ??= Preferences();
            byte value = session.Difficulty.Value;
            if (Pack(manager.GetCurrentDifficulty()) != value || Preferences() != original)
                throw new InvalidOperationException("Guest difficulty differs from host or leaked into settings.");
            if (session.Playing)
            {
                if (!facility && Singleton<Facility>.I && Singleton<Player>.I && value == Updated)
                {
                    facility = true;
                    Debug.Log("[Difficulty] PASS host values in facility.");
                }
                return;
            }
            if (value == Initial && Player.PlayerDamageScale == 1f) first = true;
            if (!first || second || value != Updated || Player.PlayerDamageScale != .1f) return;
            int mask = 0;
            foreach (var pair in rows)
            {
                if (!pair.Key) continue;
                var ui = Control(pair.Key);
                if (!ui) continue;
                var expected = (value >> (2*pair.Value.Index)) & 3;
                if (ui.interactable || ui.value != expected)
                    throw new InvalidOperationException("Difficulty slider was editable or stale.");
                ui.SetValueWithoutNotify((expected+1)%3);
                AccessTools.Method(typeof(Footlong.VendOS.UI.FixedVendOSSlider),"HandleValueChange").Invoke(pair.Key,null);
                if (ui.value != expected || Preferences() != original)
                    throw new InvalidOperationException("Guest changed a locked setting.");
                mask |= 1 << pair.Value.Index;
            }
            if (mask != 7) return;
            second = true;
            Debug.Log("[Difficulty] PASS live update, three locked sliders and unchanged guest preferences.");
        }

        private void EndTrial()
        {
            if (original == null || !Singleton<Settings>.I) return;
            if (hooks == null) ApplyTrial(original.Value);
            else if (second && facility && Preferences() == original && Singleton<DifficultyManager>.I &&
                Pack(Singleton<DifficultyManager>.I.GetCurrentDifficulty()) == original)
                Debug.Log("[Difficulty] PASS guest solo difficulty restored.");
        }
    }
}
