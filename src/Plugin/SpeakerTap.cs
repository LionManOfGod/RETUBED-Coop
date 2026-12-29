using System;
using System.Runtime.InteropServices;
using FMOD;
using FMODUnity;
using Debug = UnityEngine.Debug;

namespace RetubedCoop
{
    // Listens to everything the game plays, so that it can be taken out of the microphone. Nothing is changed, kept or sent.
    internal static class SpeakerTap
    {
        private static readonly DSP_READ_CALLBACK read = Read;
        private static SpeakerSound sound;
        private static float[] block = new float[0];
        private static DSP tap;
        private static FMOD.System core;
        private static bool broken;
        internal static SpeakerSound Sound => sound;
        // For trials.
        internal static int Blocks { get; private set; }

        internal static void Start()
        {
            if (broken || sound != null) return;
            try
            {
                core = RuntimeManager.CoreSystem;
                Must(core.getDSPBufferSize(out uint length, out _));
                Must(core.getSoftwareFormat(out rate, out _, out _));
                block = new float[Math.Max(4096, length) * 8];
                var about = new DSP_DESCRIPTION { pluginsdkversion = 110, version = 1, numinputbuffers = 1, numoutputbuffers = 1, read = read, name = new byte[32] };
                about.name[0] = (byte)'C';
                Must(core.createDSP(ref about, out tap));
                sound = new SpeakerSound();
                Must(core.getMasterChannelGroup(out var all));
                Must(all.addDSP(CHANNELCONTROL_DSP_INDEX.HEAD, tap));
            }
            catch (Exception error)
            {
                Stop();
                broken = true;
                Debug.LogWarning("[Voices] The microphone cannot tell what the speakers play: " + error.Message);
            }
        }

        private static int rate = 48000;

        internal static void Stop()
        {
            if (tap.hasHandle())
            {
                if (core.getMasterChannelGroup(out var all) == RESULT.OK) all.removeDSP(tap);
                tap.release();
            }
            tap.clearHandle();
            sound = null;
        }

        private static void Must(RESULT result) { if (result != RESULT.OK) throw new InvalidOperationException(result.ToString()); }

        // On the sound engine's thread.
        [AOT.MonoPInvokeCallback(typeof(DSP_READ_CALLBACK))]
        private static RESULT Read(ref DSP_STATE state, IntPtr input, IntPtr output, uint length, int channels, ref int outChannels)
        {
            int count = (int)length * channels;
            var into = sound;
            if (count > block.Length) block = new float[count];
            Marshal.Copy(input, block, 0, count);
            Marshal.Copy(block, 0, output, count);
            outChannels = channels;
            into?.Write(block, (int)length, channels, rate);
            Blocks++;
            return RESULT.OK;
        }
    }
}
