using System;
using Footlong;
using Footlong.Damage;
using UnityEngine;

namespace RetubedCoop
{
    // Disposable two-process test. Script desktop poses and damage.
    internal sealed class ReviveTrial
    {
        private int stage;
        private long started;
        private long settled;
        private bool sawHostProgress, sawGuestProgress, sawHostRecovery, sawGuestRecovery;

        public PoseFrame Reach(PoseFrame frame, PoseSession session, bool guest)
        {
            // Desktop camera height may put the chest under the raised spawn platform.
            var origin = new Vector3(frame.Head.X, frame.Head.Y, frame.Head.Z);
            var point = origin + (guest ? new Vector3(-.6f, 0, -.53f) : Vector3.zero);
            if (Physics.Raycast(point + Vector3.up, Vector3.down, out var floor, 3f,
                Singleton<AIManager>.I.environmentLayerMask & ~(1 << 11), QueryTriggerInteraction.Ignore))
                point.y = floor.point.y + 1.65f;
            var head = new TrackedPose(point.x, point.y, point.z, 0, 0, 0, 1);
            frame = new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, head, head);
            foreach (var entry in session.Tracks)
            {
                var h = entry.Value.Latest.Head;
                var hand = new TrackedPose(h.X, h.Y - .32f, h.Z, 0, 0, 0, 1);
                return new PoseFrame(frame.Sequence, frame.TimeMilliseconds, frame.Head, hand, frame.RightHand);
            }
            return frame;
        }

        private static void DownHost(Player player, Squad.Member local)
        {
            player.Damage(new DamageSummary { amount = player.MaxHealth * 2 }, false, false, false, false);
            if (local.Phase != Life.Down || player.IsDead || player.CurrentHealth != 1)
                throw new InvalidOperationException("Native lethal damage bypassed co-op downing.");
        }

        public bool Done(long now, Player player, Squad.Member local, RemoteTarget remote, PoseSession session)
        {
            if (started == 0) started = now;
            if (now - started > 30000) throw new TimeoutException($"Revive trial stalled at {stage}");
            if (player.IsDead) throw new InvalidOperationException("Solo death triggered.");
            float restored = player.MaxHealth * .3f;
            if (remote == null)
            {
                foreach (var entry in session.Tracks)
                {
                    if (!session.LocalHealth.HasValue ||
                        !session.HealthStates.TryGetValue(entry.Key, out var host)) return false;
                    var mine = session.LocalHealth.Value;
                    sawHostProgress |= host.Phase == Life.Down && host.Progress >= 4000;
                    sawGuestProgress |= mine.Phase == Life.Down && mine.Progress >= 4000 && player.CurrentHealth == 1;
                    sawHostRecovery |= sawHostProgress && host.Health == restored;
                    sawGuestRecovery |= sawGuestProgress && mine.Health == restored && player.CurrentHealth == restored;
                    if (mine.Phase != Life.Wiped || host.Phase != Life.Wiped) return false;
                    if (!sawHostRecovery || !sawGuestRecovery || player.CurrentHealth != 1)
                        throw new InvalidOperationException("Missing guest-side recovery or wipe.");
                    Debug.Log("[CoopTrial] PASS guest saw both revives and wipe");
                    return true;
                }
                return false;
            }
            switch (stage)
            {
                case 0:
                    DownHost(player, local);
                    stage++;
                    break;
                case 1:
                    if (local.Phase != Life.Standing || player.CurrentHealth != restored) break;
                    Debug.Log("[CoopTrial] Guest revived native host");
                    remote.RecordHit(player.AIEntity, player.MaxHealth * 2);
                    stage++;
                    break;
                case 2:
                    if (!remote.Active || remote.Health != restored) break;
                    Debug.Log("[CoopTrial] Host revived remote target");
                    settled = now;
                    stage++;
                    break;
                case 3:
                    if (now - settled < 1200) break;
                    DownHost(player, local);
                    remote.RecordHit(player.AIEntity, player.MaxHealth * 2);
                    settled = now;
                    stage++;
                    break;
                case 4:
                    if (now - settled < 900 || local.Phase != Life.Wiped ||
                        remote.Member.Phase != Life.Wiped) break;
                    Debug.Log("[CoopTrial] PASS host saw both revives and wipe");
                    return true;
            }
            return false;
        }
    }
}
