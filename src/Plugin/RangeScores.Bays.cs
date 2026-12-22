using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class RangeScores
    {
        private uint arrived;
        private long fadeUntil;
        private bool moving;
        private static readonly Vector2[] offsets =
        {
            new Vector2(1,0), new Vector2(-1,0), new Vector2(0,-1),
            new Vector2(1,-1), new Vector2(-1,-1), new Vector2(0,-2),
            new Vector2(2,0), new Vector2(-2,0)
        };

        // Mirror actual challenge teleports, including restarts and returns after dismissal.
        private static void Teleported(Player __instance, Transform __0)
        {
            var c = active;
            if (c == null || c.guest || !c.manager || !__0 || __instance != Singleton<Player>.I) return;
            if (__0 == c.manager.playerStartPoint)
            {
                if (c.session.MoveToBay(0)) InvalidateShots();
                return;
            }
            foreach (var bay in c.manager.bays)
                if (bay && __0 == bay.PlayerSpawnPoint)
                {
                    if (c.session.MoveToBay((uint)bay.bayType + 1)) InvalidateShots();
                    return;
                }
        }

        private Transform Destination(uint id)
        {
            if (id == 0) return manager.playerStartPoint;
            foreach (var bay in manager.bays)
                if (bay && (uint)bay.bayType + 1 == id) return bay.PlayerSpawnPoint;
            return null;
        }

        private static bool Landing(Player player, Transform anchor, int slot, out Vector3 position)
        {
            var mask = player.CharacterController.Motor.StableGroundLayers;
            var forward = Vector3.ProjectOnPlane(anchor.forward, Vector3.up).normalized;
            var right = Vector3.Cross(Vector3.up, forward);
            foreach (var offset in offsets)
            {
                var candidate = anchor.position + (right * offset.x + forward * offset.y) * .9f;
                if (!Physics.Raycast(candidate + Vector3.up * .4f, Vector3.down, out var floor, 1.1f,
                    mask, QueryTriggerInteraction.Ignore) || floor.normal.y < .85f) continue;
                var feet = floor.point + Vector3.up * .04f;
                if (Physics.CheckCapsule(feet + Vector3.up * .28f, feet + Vector3.up * 1.62f,
                    .26f, mask, QueryTriggerInteraction.Ignore)) continue;
                if (--slot != 0) continue;
                position = feet;
                return true;
            }
            position = default;
            return false;
        }

        private static bool Arriving()
        {
            foreach (var extruder in SosigExtruder.All)
                if (extruder && extruder.ExtrudingPlayer) return true;
            return false;
        }

        private void FollowHost(long now)
        {
            if (session.BayRevision == arrived) return;
            var player = Singleton<Player>.I;
            if (!player) return;
            if (!moving)
            {
                if (Arriving()) return;
                moving = true;
                fadeUntil = now + 250;
                ViewFade.FadeToColor(Color.black, .25f);
                return;
            }
            if (now < fadeUntil) return;
            var anchor = Destination(session.Bay);
            try
            {
                arrived = session.BayRevision;
                if (!anchor)
                {
                    Debug.LogWarning("[Sandbox] Local bay missing " + session.Bay);
                    return;
                }
                if (!Landing(player, anchor, session.BaySlot, out var destination))
                {
                    // Use the game's own spawn rather than placing a player in geometry.
                    destination = anchor.position;
                    Debug.LogWarning("[Sandbox] Using native spawn at bay " + session.Bay);
                }
                player.Teleport(destination, anchor.forward);
                Debug.Log($"[Sandbox] Followed host bay={session.Bay} slot={session.BaySlot} at={destination}");
            }
            finally
            {
                moving = false;
                ViewFade.FadeToColor(default, .25f);
            }
        }
    }
}
