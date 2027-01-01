using FMODUnity;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // The game flashes the edge of the view and makes a sound where it takes health away. A guest is hit on the
        // host's PC and only gets the new number, so neither was there. This plays the game's own two here.
        private static readonly AccessTools.FieldRef<Player, PlayerHitVFXController> hurtFlash = AccessTools.FieldRefAccess<Player, PlayerHitVFXController>("_vfxHurt");
        private static readonly AccessTools.FieldRef<Player, EventReference> hurtSound = AccessTools.FieldRefAccess<Player, EventReference>("_sfxHurt");
        internal static int HurtsShown;
        private float hurtShownAt = -10, hurtHeardAt = -10;

        private void ShowHurt()
        {
            if (!guest || !player || !player.Head || appliedPhase != Life.Standing) return;
            hurtShownAt = Time.unscaledTime;
            HurtsShown++;
            if (hurtFlash(player) is { } flash && flash) flash.HandlePlayerHit(default);
            if (Time.unscaledTime - hurtHeardAt < .2f) return;
            hurtHeardAt = Time.unscaledTime;
            Singleton<global::Audio>.I.PlaySound(hurtSound(player), player.Head);
        }

        // Harm that leaves no mark, or whose mark got lost on the way.
        private void LostHealth(float from, float to)
        {
            if (from - to >= 1 && Time.unscaledTime - hurtShownAt > .4f) ShowHurt();
        }
    }
}
