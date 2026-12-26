using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using FMOD;
using FMOD.Studio;
using FMODUnity;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace RetubedCoop
{
    // Plays recordings as if they were the game's own enemy lines. The game asks for a line's
    // sound by name when the line starts. For our names it gets our recording, and does the rest
    // itself: volume settings, distance, walls and echo.
    internal static class GameSound
    {
        private const string Mark = "coop-sound:";
        private static readonly ConcurrentDictionary<string, IntPtr> waiting = new ConcurrentDictionary<string, IntPtr>();
        private static readonly List<(string Key, IPlayingSound Sound)> playing = new List<(string, IPlayingSound)>();
        private static readonly Dictionary<AudioClip, byte[]> raw = new Dictionary<AudioClip, byte[]>();
        private static Harmony patch;
        private static bool broken;
        private static int number;
        private static EventReference line;
        internal static int Given;

        internal static void Open()
        {
            try
            {
                patch = new Harmony("lionmanofgod.coop.gamesound");
                patch.Patch(AccessTools.Method(typeof(global::Audio), "EventCallback"), prefix: new HarmonyMethod(typeof(GameSound), nameof(Give)));
            }
            catch (Exception error) { broken = true; Debug.LogWarning("[Voices] Recordings play outside the game's sound: " + error.Message); }
        }

        // On FMOD's own thread, so nothing of Unity here.
        private static bool Give(EVENT_CALLBACK_TYPE __0, IntPtr __1, IntPtr __2, ref RESULT __result)
        {
            if (__0 != EVENT_CALLBACK_TYPE.CREATE_PROGRAMMER_SOUND) return true;
            try
            {
                new EventInstance(__1).getUserData(out IntPtr data);
                if (data == IntPtr.Zero || !(GCHandle.FromIntPtr(data).Target is string key) || !key.StartsWith(Mark, StringComparison.Ordinal)) return true;
                if (!waiting.TryRemove(key, out var sound)) { __result = RESULT.ERR_INVALID_PARAM; return false; }
                var asked = Marshal.PtrToStructure<PROGRAMMER_SOUND_PROPERTIES>(__2);
                asked.sound = sound;
                asked.subsoundIndex = -1;
                Marshal.StructureToPtr(asked, __2, false);
                System.Threading.Interlocked.Increment(ref Given);
                __result = RESULT.OK;
                return false;
            }
            catch (Exception) { __result = RESULT.ERR_INTERNAL; return false; }
        }

        // Null when the game cannot play it. The caller then uses Unity.
        internal static IPlayingSound Play(AudioClip clip, Transform at)
        {
            Clean();
            var audio = Singleton<global::Audio>.I;
            if (broken || !audio || !clip) return null;
            try
            {
                if (line.IsNull)
                {
                    var known = ContentLoadManager.GetAssetsOfType<SosigVoiceLine>().Where(l => l && !l.eventRef.IsNull).ToArray();
                    if (known.Length == 0) return null;
                    line = (known.FirstOrDefault(l => l.channel == SosigVoiceLine.Channel.Idle) ?? known[0]).eventRef;
                }
                if (!raw.TryGetValue(clip, out var bytes))
                {
                    foreach (var gone in raw.Keys.Where(c => !c).ToArray()) raw.Remove(gone);
                    var samples = new float[clip.samples * clip.channels];
                    clip.GetData(samples, 0);
                    bytes = new byte[samples.Length * 2];
                    Buffer.BlockCopy(samples.Select(s => (short)(Mathf.Clamp(s, -1, 1) * 32767)).ToArray(), 0, bytes, 0, bytes.Length);
                    raw[clip] = bytes;
                }
                var info = new CREATESOUNDEXINFO
                {
                    cbsize = Marshal.SizeOf<CREATESOUNDEXINFO>(), length = (uint)bytes.Length, numchannels = clip.channels,
                    defaultfrequency = clip.frequency, format = SOUND_FORMAT.PCM16
                };
                var result = RuntimeManager.CoreSystem.createSound(bytes, MODE.OPENMEMORY | MODE.OPENRAW | MODE.CREATESAMPLE | MODE.LOOP_NORMAL, ref info, out Sound sound);
                if (result != RESULT.OK) throw new InvalidOperationException(result.ToString());
                string key = Mark + ++number;
                waiting[key] = sound.handle;
                var played = audio.PlaySound(line, new SoundParams { UserData = key, Transform = at, OcclusionGroup = AudioOcclusionGroup.Near, ContinuePlayingWhilePaused = true });
                playing.Add((key, played));
                return played;
            }
            catch (Exception error)
            {
                broken = true;
                Debug.LogWarning("[Voices] Recordings play outside the game's sound: " + error.Message);
                return null;
            }
        }

        internal static bool Plays(IPlayingSound sound) => sound != null && sound.State != SoundState.Finished;

        // A line that was stopped before the game asked for its sound.
        private static void Clean()
        {
            for (int i = playing.Count - 1; i >= 0; i--)
            {
                if (Plays(playing[i].Sound)) continue;
                if (waiting.TryRemove(playing[i].Key, out var left)) new Sound(left).release();
                playing.RemoveAt(i);
            }
        }

        private static readonly AccessTools.FieldRef<global::Audio, Bus> master = AccessTools.FieldRefAccess<global::Audio, Bus>("_busMaster");
        private static readonly AccessTools.FieldRef<global::Audio, VCA> speech = AccessTools.FieldRefAccess<global::Audio, VCA>("_vcaDialog"),
            effects = AccessTools.FieldRefAccess<global::Audio, VCA>("_vcaSoundEffects");
        // The player's volume settings, for sounds that Unity still plays.
        internal static float Volume(bool voice)
        {
            var audio = Singleton<global::Audio>.I;
            if (!audio) return 1;
            float all = 1, part = 1;
            if (master(audio).isValid()) master(audio).getVolume(out all);
            var group = voice ? speech(audio) : effects(audio);
            if (group.isValid()) group.getVolume(out part);
            return Mathf.Clamp01(all * part);
        }
    }
}
