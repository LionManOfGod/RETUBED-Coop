using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Random = UnityEngine.Random;

namespace RetubedCoop
{
    internal enum GuideLine : byte { None, Hello, ShowYou, BeatMe, DontShoot, DontCut, Awake, God, Shirt, Goodbye, ShirtFrom }

    // The guide's lines. Each one is a recording, or only its text until there is one. A line
    // can have several recordings: hello.wav, hello-2.wav and so on.
    internal static class GuideVoice
    {
        private const int MaxTakes = 9;
        internal static readonly Dictionary<GuideLine, (string File, string[] Text)> Lines = new Dictionary<GuideLine, (string, string[])>
        {
            [GuideLine.Hello] = ("hello", new[] { "Hey! What do you want to know?" }),
            [GuideLine.ShowYou] = ("show-you", new[] { "Let me show you." }),
            [GuideLine.BeatMe] = ("beat-me", new[] { "Now beat me up until I wake up!", "Come on, hit me!", "Keep hitting me! Fists, a hammer, anything blunt!" }),
            [GuideLine.DontShoot] = ("dont-shoot", new[] { "No, don't! Don't shoot me!" }),
            [GuideLine.DontCut] = ("dont-cut", new[] { "No, don't cut me!" }),
            [GuideLine.Awake] = ("awake", new[] { "I'm up! That's how you revive your friends." }),
            [GuideLine.God] = ("god", new[] { "Did you know the only thing God wants is your heart?" }),
            [GuideLine.Shirt] = ("shirt", new[] { "Thanks! Here, have one." }),
            [GuideLine.Goodbye] = ("goodbye", new[] { "See you!" }),
            [GuideLine.ShirtFrom] = ("shirt-from", new[] { Guide.ShopAnswer ?? "" })
        };
        private static readonly Dictionary<GuideLine, List<AudioClip>> takes = new Dictionary<GuideLine, List<AudioClip>>();
        internal static string Folder;

        internal static int Takes(GuideLine line) => Recordings(line).Count;

        // The number picks the same take for everybody.
        internal static (AudioClip Clip, string Text) Pick(GuideLine line, byte number)
        {
            var clips = Recordings(line);
            var text = Lines[line].Text;
            return (clips.Count == 0 ? null : clips[number % clips.Count], text[number % text.Length]);
        }

        private static List<AudioClip> Recordings(GuideLine line)
        {
            if (takes.TryGetValue(line, out var list)) return list;
            takes[line] = list = new List<AudioClip>();
            for (int i = 1; i <= MaxTakes; i++)
            {
                string name = Lines[line].File + (i == 1 ? "" : "-" + i) + ".wav";
                try
                {
                    string path = Folder == null ? null : Path.Combine(Folder, name);
                    byte[] data = path != null && File.Exists(path) ? File.ReadAllBytes(path) : GuideShirt.Resource(name);
                    if (data != null) list.Add(Clip(name, data));
                }
                catch (Exception error) { Debug.LogWarning($"[Guide] Cannot use {name}: {error.Message}"); }
            }
            return list;
        }

        internal static AudioClip Clip(string name, byte[] data)
        {
            var (samples, rate) = Decode(data);
            var clip = AudioClip.Create(name, samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        // Plain WAV files with 16, 24 or 32 bits. Several channels become one.
        internal static (float[] Samples, int Rate) Decode(byte[] data)
        {
            if (data.Length < 44 || BitConverter.ToUInt32(data, 0) != 0x46464952 || BitConverter.ToUInt32(data, 8) != 0x45564157) throw new InvalidDataException("not a WAV file");
            int format = 0, channels = 0, rate = 0, bits = 0;
            for (long at = 12; at + 8 <= data.Length;)
            {
                uint kind = BitConverter.ToUInt32(data, (int)at);
                long size = BitConverter.ToUInt32(data, (int)at + 4);
                at += 8;
                if (kind == 0x20746d66 && size >= 16 && at + size <= data.Length)
                {
                    format = BitConverter.ToUInt16(data, (int)at);
                    channels = BitConverter.ToUInt16(data, (int)at + 2);
                    rate = BitConverter.ToInt32(data, (int)at + 4);
                    bits = BitConverter.ToUInt16(data, (int)at + 14);
                    if (format == 0xFFFE && size >= 26) format = BitConverter.ToUInt16(data, (int)at + 24);
                }
                else if (kind == 0x61746164)
                {
                    if (channels < 1 || rate < 4000 || rate > 192000 || !(format == 1 && bits is 16 or 24 or 32 || format == 3 && bits == 32)) throw new InvalidDataException("needs 16, 24 or 32 bits");
                    int width = bits / 8, frame = width * channels;
                    var samples = new float[(int)(Math.Min(size, data.Length - at) / frame)];
                    if (samples.Length == 0) throw new InvalidDataException("empty");
                    for (int i = 0; i < samples.Length; i++)
                    {
                        float sum = 0;
                        for (int c = 0; c < channels; c++)
                        {
                            int from = (int)at + i * frame + c * width;
                            sum += bits == 16 ? BitConverter.ToInt16(data, from) / 32768f :
                                bits == 24 ? ((data[from] << 8 | data[from + 1] << 16 | data[from + 2] << 24) >> 8) / 8388608f :
                                format == 3 ? BitConverter.ToSingle(data, from) : BitConverter.ToInt32(data, from) / 2147483648f;
                        }
                        samples[i] = Mathf.Clamp(sum / channels, -1, 1);
                    }
                    return (samples, rate);
                }
                at += size + (size & 1);
            }
            throw new InvalidDataException("no sound in it");
        }
    }
}
