using System;
using System.Runtime.InteropServices;
using FMOD;
using FMOD.Studio;
using Footlong;
using FMODUnity;
using HarmonyLib;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace RetubedCoop
{
    // One player's voice in the game's own sound engine, on the line of its characters' speech. The game's mix and
    // volume settings apply to it there. When this fails, the voice plays through Unity as before.
    internal sealed class VoiceLine : IDisposable
    {
        // After a failure it is tried again. Once it stayed off until the game was closed.
        private static float retryAt;
        // The game's speech line can be held only once, so all voices hold it together.
        private static int holders;
        private static string path;
        // For trials.
        internal static string Where => path;
        internal static int Open { get; private set; }

        private readonly short[] piece = new short[VoicePlayer.Length];
        private Sound sound;
        private Channel channel;
        private Bus bus;
        private bool paused, locked;

        internal static VoiceLine Start()
        {
            if (Time.realtimeSinceStartup < retryAt || !Singleton<global::Audio>.I) return null;
            var made = new VoiceLine();
            try { made.Begin(); Open++; return made; }
            catch (Exception error)
            {
                made.Free();
                retryAt = Time.realtimeSinceStartup + 20;
                Debug.LogWarning("[Voices] Players' voices play outside the game's sound: " + error.Message);
                return null;
            }
        }

        private static void Must(RESULT result, string what)
        {
            if (result != RESULT.OK) throw new InvalidOperationException(what + " " + result);
        }

        // The bus of the characters' speech, found through one of their lines.
        private static Bus Speech()
        {
            var studio = RuntimeManager.StudioSystem;
            if (path == null)
            {
                Must(studio.getBankList(out var banks), "Banks");
                string best = null;
                foreach (var bank in banks)
                {
                    if (bank.getBusList(out var buses) != RESULT.OK) continue;
                    foreach (var one in buses)
                    {
                        if (one.getPath(out string name) != RESULT.OK || name == null) continue;
                        bool speech = name.IndexOf("dialog", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("voice", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.EndsWith("/VO", StringComparison.OrdinalIgnoreCase);
                        // The shortest is the one that holds the others.
                        if (speech && (best == null || name.Length < best.Length)) best = name;
                    }
                }
                path = best ?? throw new InvalidOperationException("no line for speech");
            }
            Must(studio.getBus(path, out var found), "Bus");
            return found;
        }

        private void Begin()
        {
            var core = RuntimeManager.CoreSystem;
            bus = Speech();
            // Keeps the bus there while nobody else speaks.
            var held = bus.lockChannelGroup();
            if (held != RESULT.ERR_ALREADY_LOCKED) Must(held, "Lock");
            locked = true;
            holders++;
            Must(RuntimeManager.StudioSystem.flushCommands(), "Commands");
            Must(bus.getChannelGroup(out var group), "Group");
            var info = new CREATESOUNDEXINFO
            {
                cbsize = Marshal.SizeOf<CREATESOUNDEXINFO>(), length = (uint)(VoicePlayer.Length * 2), numchannels = 1,
                defaultfrequency = VoicePacket.Rate, format = SOUND_FORMAT.PCM16
            };
            Must(core.createSound((string)null, MODE.OPENUSER | MODE.CREATESAMPLE | MODE.LOOP_NORMAL | MODE._3D, ref info, out sound), "Sound");
            Write(new float[VoicePlayer.Length]);
            Must(core.playSound(sound, group, true, out channel), "Channel");
            // Only the direction comes from the place. How loud it is, is set by the voice itself.
            Must(channel.set3DMinMaxDistance(100, 10000), "Distance");
            Must(channel.set3DSpread(60), "Spread");
            Must(channel.set3DDopplerLevel(0), "Doppler");
            Must(channel.setVolume(0), "Volume");
            Must(channel.setPaused(false), "Start");
        }

        internal bool Alive => channel.hasHandle() && channel.isPlaying(out bool plays) == RESULT.OK && plays;

        internal int Position => channel.getPosition(out uint at, TIMEUNIT.PCM) == RESULT.OK ? (int)at : 0;

        internal void Place(Vector3 at, float loud, float louder)
        {
            // Too faint to hear costs nothing.
            bool rest = loud < ProximityVoice.Unheard;
            if (rest != paused) { paused = rest; channel.setPaused(rest); }
            if (rest) return;
            var place = at.ToFMODVector();
            var still = new VECTOR();
            channel.set3DAttributes(ref place, ref still);
            channel.setVolume(loud * louder);
        }
        internal bool Resting => paused;

        internal void Write(float[] loop)
        {
            for (int i = 0; i < piece.Length; i++) piece[i] = (short)(Mathf.Clamp(loop[i], -1, 1) * 32767);
            if (sound.@lock(0, (uint)(piece.Length * 2), out IntPtr one, out IntPtr two, out uint first, out uint second) != RESULT.OK) return;
            Marshal.Copy(piece, 0, one, (int)first / 2);
            sound.unlock(one, two, first, second);
        }

        private void Free()
        {
            if (channel.hasHandle()) channel.stop();
            channel.clearHandle();
            if (sound.hasHandle()) sound.release();
            sound.clearHandle();
            if (locked && --holders == 0 && bus.isValid()) bus.unlockChannelGroup();
            locked = false;
        }

        public void Dispose() { Free(); Open--; }
    }
}
