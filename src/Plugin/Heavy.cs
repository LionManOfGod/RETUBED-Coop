using System.Diagnostics;
using UnityEngine;

namespace RetubedCoop
{
    // Building an enemy's body, gun or name takes many milliseconds. A squad that comes near needs a dozen
    // of them, and all in one frame is a freeze. Whatever finds no room waits for the next frame.
    internal static class Heavy
    {
        private static int frame = -1;
        private static long began;
        internal static bool Room()
        {
            if (frame != Time.frameCount) { frame = Time.frameCount; began = Stopwatch.GetTimestamp(); return true; }
            return (Stopwatch.GetTimestamp() - began) * 1000 / Stopwatch.Frequency < 2;
        }
    }
}
