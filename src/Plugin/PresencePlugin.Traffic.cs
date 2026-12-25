using System.Linq;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private const int TrafficMs = 10000;
        private long trafficAt;
        private (long Packets, long Bytes)[] trafficBefore;
        private PoseSession trafficOf;

        // For trials: what this game sends, and which messages are the most of it.
        private bool lateShot;
        private (long Packets, long Bytes) wireBefore;
        private void LogTraffic(long now)
        {
            if (!string.IsNullOrEmpty(ownTrial) && session != null && !guest && !lateShot && enemies != null) lateShot = enemies.TrialShift();
            if (string.IsNullOrEmpty(ownTrial) || session == null || trafficOf == session && now < trafficAt) return;
            if (trafficOf == session && session.Tracks.Count != 0)
            {
                var kinds = Enumerable.Range(0, 256).Select(i => (Kind: i, Packets: session.Sent[i].Packets - trafficBefore[i].Packets, Bytes: session.Sent[i].Bytes - trafficBefore[i].Bytes)).ToArray();
                float seconds = (now - trafficAt + TrafficMs) / 1000f;
                Debug.Log($"[Traffic] {(session.Playing ? "level" : "hub")} sends {(session.WireBytes - wireBefore.Bytes) / 1024f / seconds:F0} kB/s in {(session.WirePackets - wireBefore.Packets) / seconds:F0} packets/s, {kinds.Sum(k => k.Packets) / seconds:F0} messages/s, gone={SharedItems.Vanished} lost={session.Dropped} refused={session.Rejected} ({string.Join(", ", Enumerable.Range(0, 256).Where(i => session.Refused[i] > 0).OrderByDescending(i => session.Refused[i]).Take(6).Select(i => $"type {i}: {session.Refused[i]}"))}). Most: " +
                    string.Join(", ", kinds.OrderByDescending(k => k.Bytes).Take(6).Where(k => k.Bytes > 0).Select(k => $"type {k.Kind} {k.Bytes / 1024f / seconds:F1} kB/s {k.Packets / seconds:F0}/s")));
            }
            trafficOf = session;
            trafficBefore = session.Sent.ToArray();
            wireBefore = (session.WirePackets, session.WireBytes);
            trafficAt = now + TrafficMs;
        }
    }
}
