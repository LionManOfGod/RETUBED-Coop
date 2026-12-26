using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using BepInEx.Configuration;
using Footlong;
using FMODUnity;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // The guns of players are made for the hands of the one who hears them: as loud at 200 m as at 1 m, and no wall
    // changes that. The guards' guns fade and get dull. So whoever shoots somewhere else sounds like a guard with
    // such a gun. All guns, turrets and explosions then fade by one rule, down to where a shot is only just there if
    // all else is silent. The same distance sounds the same on every map (the owner 2026-12-26).
    internal static class GunSound
    {
        internal enum Kind { Rifle, Shotgun, Pistol, Small, Launcher, Turret, Blast, QuietRifle, QuietShotgun, QuietPistol }
        internal static ConfigEntry<bool> Far;
        // Closer than this, and in plain sight, a gun has its own sound.
        private const float Beside = 12, Own = 2.5f, Plain = 40;
        // For trials.
        internal static int Changed, Dropped;
        internal static bool TrialKeep;
        internal static string Last = "";
        // What the last call was asked to play, before it was changed here.
        internal static EventReference Asked;
        internal static SoundParams AskedHow;

        // The guard's sound for each kind, and where it ends. Null keeps its own sound.
        private static readonly (string Name, float End)[] kinds =
        {
            ("Rifle/bwpn_RifleIntermediate_Shot_A", 700), ("Shotgun/bwpn_Shotgun_Shot_A", 700), ("Pistol/bwpn_Pistol_Shot_A", 350),
            ("Pistol/bwpn_Pistol_Shot_A", 150), ("Launchers/bwpn_Launchers_Grenade_Shot", 350), (null, 250), (null, 700),
            ("Suppressed/bwpn_Suppressed_IntermediateRifle_Shot", 60), ("Suppressed/bwpn_Suppressed_Shotgun_Shot", 60), ("Suppressed/bwpn_Suppressed_Pistol_Shot", 60)
        };
        private static readonly EventReference[] guards = new EventReference[kinds.Length];
        private static readonly Dictionary<FMOD.GUID, (Kind Kind, bool Keeps)?> known = new Dictionary<FMOD.GUID, (Kind, bool)?>();
        private static readonly AccessTools.FieldRef<global::Audio, LayerMask> walls = AccessTools.FieldRefAccess<global::Audio, LayerMask>("_occlusionLayerMask");

        internal static void Start(Harmony patch) =>
            patch.Patch(AccessTools.Method(typeof(global::Audio), nameof(global::Audio.PlaySound), new[] { typeof(EventReference), typeof(SoundParams) }),
                prefix: new HarmonyMethod(typeof(GunSound), nameof(Before)) { priority = Priority.First });

        private static bool Before(global::Audio __instance, ref EventReference __0, ref SoundParams __1, ref IPlayingSound __result)
        {
            Asked = __0;
            AskedHow = __1;
            if (!Far.Value || __1 == null || __0.IsNull || !Singleton<Player>.I || !Singleton<Player>.I.Head) return true;
            // A sound must never break what made it.
            try
            {
                if (Change(__instance, ref __0, ref __1)) return true;
                // Nobody could hear it, so it never starts. Others may be closer: SoundRelay still gets it.
                Dropped++;
                __result = new Unheard();
                return false;
            }
            catch (Exception error) { Debug.LogWarning("[Sound] " + error.Message); return true; }
        }

        // False when it is too far away to hear.
        private static bool Change(global::Audio audio, ref EventReference sound, ref SoundParams how)
        {
            if (!(Known(sound.Guid) is { } gun)) return true;
            var at = how.Transform ? how.Transform.position : how.WorldPos;
            var head = Singleton<Player>.I.Head.position;
            float away = (at - head).magnitude;
            if (away < Own) return true;
            var kind = gun.Kind;
            // A turret has the sound of some gun.
            if (kind < Kind.Launcher && gun.Keeps && how.Transform && how.Transform.GetComponentInParent<TurretBase>()) kind = Kind.Turret;
            if (away > kinds[(int)kind].End && !TrialKeep) return false;
            bool blocked = Physics.Linecast(head, at, walls(audio));
            if (away < Beside && !blocked) return true;
            var here = SoundZoneController.CurrentPlayerSoundZone;
            bool elsewhere = !here || !SoundZoneController.TryGetSoundZone(at, out var there) || there != here;
            var (near, dull, loud) = Shape(kind, away, blocked, elsewhere);
            if (loud <= 0 && !TrialKeep) return false;
            var instead = gun.Keeps ? sound : Guard(kind);
            if (instead.IsNull) return true;
            Changed++;
            Last = $"{kind} {away:F0} m sounds like {near:F0} m, muffled {dull:F2}, volume {loud:F3}";
            sound = instead;
            var extra = (how.ExtraParameters ?? Array.Empty<(string ParamName, float ParamValue)>()).Where(p => p.ParamName != "occlusion").Append(("occlusion", dull)).ToArray();
            SoundParams made = how is SoundParamsGunshot shot ? new DistantShot { Loud = loud, Intensity = shot.Intensity, Subsonic = shot.Subsonic } : new Distant { Loud = loud };
            made.WorldPos = head + (at - head) * (near / away);
            made.NoReverb = how.NoReverb;
            made.SkipDistanceDelay = how.SkipDistanceDelay;
            // Sound still takes its time from where it really is.
            made.AdditionalDelay = how.AdditionalDelay + (how.SkipDistanceDelay ? 0 : (away - near) / 343);
            made.ContinuePlayingWhilePaused = how.ContinuePlayingWhilePaused;
            made.UserData = how.UserData;
            made.ExtraParameters = extra;
            how = made;
            return true;
        }

        private sealed class DistantShot : SoundParamsGunshot
        {
            internal float Loud = 1;
            public override void Apply(FMOD.Studio.EventInstance evt) { base.Apply(evt); evt.setVolume(Loud); }
        }

        private sealed class Distant : SoundParams
        {
            internal float Loud = 1;
            public override void Apply(FMOD.Studio.EventInstance evt) { base.Apply(evt); evt.setVolume(Loud); }
        }

        // Stands for a sound that was not worth starting.
        private sealed class Unheard : IPlayingSound
        {
            public SoundState State => SoundState.Finished;
            public event Action Stopped { add { } remove { } }
            public void SetPaused(bool paused) { }
            public void Stop() { }
            public void SetParameterByName(string name, float value) { }
            public float GetDuration() => 0;
        }

        // How much quieter the far end is, in dB, on top of the game's own fading. A shot there is about 40 dB below
        // one close by, as a voice at one percent is.
        private const float Edge = 26;

        // Up to 40 m as in the game, then a slow fade to the end. Walls take the crack, but not the thump. Silenced
        // guns end early, behind walls even more so. Volume 0 is not worth playing.
        internal static (float Near, float Dull, float Loud) Shape(Kind kind, float away, bool blocked, bool elsewhere)
        {
            float end = kinds[(int)kind].End;
            float dull = (blocked ? Mathf.Min(.51f, away / 157) : 0) + (elsewhere ? Mathf.Min(.51f, away / 157) : 0);
            if (kind >= Kind.QuietRifle)
            {
                dull = Mathf.Min(1, dull * 2.5f);
                return (away < 15 ? away : 15 + (away - 15) * 2, dull, away > end || away > 30 && dull > .95f ? 0 : 1);
            }
            if (away <= Plain) return (away, dull, 1);
            float far = Mathf.Clamp01(Mathf.Log(away / Plain) / Mathf.Log(end / Plain));
            dull = Mathf.Min(.6f, dull);
            // Rifles and explosions carry across the largest map even through walls. Lesser guns do not.
            bool lost = away > end || end < 700 && Edge * far + dull * 16 > 30;
            return (Plain + far * 50, dull, lost ? 0 : Mathf.Pow(10, -Edge * far / 20));
        }

        // How far away anybody could hear this. 0 when it is no gun.
        internal static float Reach(FMOD.GUID id) => Known(id) is { } gun ? kinds[(int)gun.Kind].End : 0;

        private static EventReference Guard(Kind kind)
        {
            ref var found = ref guards[(int)kind];
            if (found.IsNull) found = new EventReference { Guid = RuntimeManager.PathToGUID("event:/Sfx/Wpn/Bot/Shots/" + kinds[(int)kind].Name) };
            return found;
        }

        private static (Kind Kind, bool Keeps)? Known(FMOD.GUID id)
        {
            if (known.TryGetValue(id, out var found)) return found;
            string path = null;
            // Its bank may load later, so this is asked again.
            try { RuntimeManager.GetEventDescription(id).getPath(out path); }
            catch (EventNotFoundException) { return null; }
            if (path != null) found = Sort(path);
            known[id] = found;
            return found;
        }

        // Keeps: it fades and gets dull by itself, so it stays the same sound.
        internal static (Kind Kind, bool Keeps)? Sort(string path)
        {
            bool Has(string pattern) => Regex.IsMatch(path, pattern, RegexOptions.IgnoreCase);
            if (Has("/xpl_"))
                return !Has("^event:/Sfx/") ? null : (Has("Smoke") ? Kind.Launcher : Has("CookOff_Small|Tiny") ? Kind.Small : Kind.Blast, true);
            bool guard = Has("/Wpn/Bot/.*_Shoo?t");
            if (!guard && !Has("/Wpn/(Shots|Fire)[^/]*/")) return null;
            if (Has("Launcher|Blancher")) return (Kind.Launcher, guard);
            // Flares and other odd things keep their sound.
            if (!guard && Has("Exotic") && !Has("Rifle")) return null;
            var kind = Has("Shotgun") ? Kind.Shotgun : Has("Pistol|SMG|Revolver|PDW") ? Kind.Pistol : Kind.Rifle;
            if (Has(@"Suppressed|Sup\d")) return (kind + (Kind.QuietRifle - Kind.Rifle), guard);
            if (Has("Pocket|22LR|HS22|R1022|Pistol380|32acp|RevolverWeak")) kind = Kind.Small;
            return (kind, guard);
        }
    }
}
