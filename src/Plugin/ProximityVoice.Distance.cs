using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // A voice carries across the whole map, very quietly from far away. Walls and closed
    // doors muffle it, by the game's own rule for its characters' speech.
    internal sealed partial class ProximityVoice
    {
        private sealed partial class Speaker
        {
            private const float MuffledVolume = .6f, Near = 1;
            internal readonly VoicePlayer Player = new VoicePlayer();
            private float muffle = -1, wanted;
            private long askAt;
            internal float Muffle => muffle;
            internal float Volume { get; private set; }
            internal bool Mixed => line != null;

            internal void Hear(Vector3 ear, long now)
            {
                if (!mouth || !mouth.parent) return;
                var at = TrialShift == Vector3.zero ? mouth.parent.position : TrialShift;
                if (now >= askAt)
                {
                    askAt = now + 100;
                    wanted = Muffling(at);
                }
                muffle = muffle < 0 ? wanted : Mathf.Lerp(muffle, wanted, 1 - Mathf.Exp(-8 * Time.unscaledDeltaTime));
                float loud = VoicePacket.Loudness(Vector3.Distance(ear, at)) * Mathf.Lerp(1, MuffledVolume, muffle);
                // Close by in the same direction, so that only the loudness here counts.
                var near = ear + Vector3.ClampMagnitude(at - ear, Near);
                if (line != null && !line.Alive)
                {
                    // The game reloads its sounds, for one after a change of language.
                    line.Dispose();
                    line = VoiceLine.Start();
                    if (line == null) OpenUnity();
                }
                if (line != null)
                {
                    // The game's own volume settings work on this line.
                    Volume = loud;
                    line.Place(near, loud, VoiceStream.Mixed);
                    if (Player.Fill(Stream, line.Position, muffle) && !line.Resting) line.Write(Player.Sound);
                    return;
                }
                if (!source) return;
                source.transform.position = near;
                source.volume = Volume = loud * GameSound.Volume(true);
                if (Player.Fill(Stream, source.timeSamples, muffle)) clip.SetData(Player.Sound, 0);
            }
        }

        private static readonly HarmonyLib.AccessTools.FieldRef<global::Audio, LayerMask> solid =
            HarmonyLib.AccessTools.FieldRefAccess<global::Audio, LayerMask>("_occlusionLayerMask");

        // 0 in the open, up to 1 behind walls, closed doors or in another room.
        internal static float Muffling(Vector3 at)
        {
            var audio = Singleton<global::Audio>.I;
            var player = Singleton<Player>.I;
            if (!audio || !player || !player.Head) return 0;
            float muffled = Mathf.Clamp01(audio.GetOcclusionFromPlayer(at, AudioOcclusionGroup.Near));
            // A character close behind a wall is barely muffled, which hardly shows on a
            // voice. So something solid in the way counts for more here.
            return muffled > 0 && Physics.Linecast(player.Head.position, at, solid(audio)) ? Mathf.Pow(muffled, .35f) : muffled;
        }

        // Fainter than this nobody hears a voice, even in silence. In the open it is never reached.
        internal const float Unheard = .0005f;
        // Speaks from here instead.
        internal static Vector3 TrialShift;
        internal bool TrialMixed(ulong id) => speakers.TryGetValue(id, out var speaker) && speaker.Mixed;
        internal float TrialMuffle(ulong id) => speakers.TryGetValue(id, out var speaker) ? speaker.Muffle : -1;
        internal int TrialSkips(ulong id) => speakers.TryGetValue(id, out var speaker) ? speaker.Player.Skips : -1;
        internal float TrialVolume(ulong id) => speakers.TryGetValue(id, out var speaker) ? speaker.Volume : -1;
    }
}
