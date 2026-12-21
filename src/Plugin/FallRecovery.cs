using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // Scoped to one player and scene. Store positions relative to the supporting
    // collider so a moving platform can carry the recovery point with it.
    internal sealed class FallRecovery
    {
        private struct Anchor
        {
            internal Collider Floor;
            internal Vector3 Local;
            internal float Height;
        }

        private readonly Anchor[] recent = new Anchor[12];
        private int cursor;
        private float nextSample;
        private bool pending;

        internal void Record(Player player)
        {
            var controller = player.CharacterController;
            if (!controller || !controller.IsGrounded || !controller.Motor || Time.unscaledTime < nextSample) return;
            nextSample = Time.unscaledTime + .15f;
            Remember(player.transform.position, controller.Motor.StableGroundLayers);
        }

        internal void Remember(Vector3 point, LayerMask mask)
        {
            if (!Floor(point, mask, out var hit)) return;
            var floor = hit.collider;
            if (floor.attachedRigidbody && !floor.attachedRigidbody.isKinematic) return;
            var previous = recent[(cursor + recent.Length - 1) % recent.Length];
            var local = floor.transform.InverseTransformPoint(point);
            if (previous.Floor == floor && (previous.Local - local).sqrMagnitude < .04f &&
                Mathf.Abs(previous.Height - point.y) < .2f) return;
            recent[cursor] = new Anchor { Floor = floor, Local = local, Height = point.y };
            cursor = (cursor + 1) % recent.Length;
        }

        private static bool Floor(Vector3 point, LayerMask mask, out RaycastHit hit) =>
            Physics.Raycast(point + Vector3.up * .35f, Vector3.down, out hit, .65f, mask,
                QueryTriggerInteraction.Ignore) && hit.normal.y >= .8f;

        internal void Request(Player player)
        {
            var controller = player.CharacterController;
            // The ground flag may still describe the preceding physics step.
            pending = controller && (!controller.IsGrounded || controller.Velocity.y < -1f);
        }

        internal void Resolve(Player player)
        {
            if (!pending) return;
            pending = false;
            var controller = player.CharacterController;
            if (!controller || !controller.Motor) return;
            float y = player.transform.position.y;
            if (y >= recent[(cursor + recent.Length - 1) % recent.Length].Height - .5f) return;
            var motor = controller.Motor;
            if (Landing(y, motor.StableGroundLayers, motor.CollidableLayers, out var feet))
                player.Teleport(feet, player.Head.forward);
            else Debug.LogWarning("[Coop] No recent floor with clearance for fall recovery.");
        }

        internal bool Landing(float y, LayerMask mask, LayerMask obstacles, out Vector3 destination)
        {
            destination = default;
            for (int i = 1; i <= recent.Length; i++)
            {
                var anchor = recent[(cursor + recent.Length - i) % recent.Length];
                if (!anchor.Floor || !anchor.Floor.enabled || !anchor.Floor.gameObject.activeInHierarchy) continue;
                var point = anchor.Floor.transform.TransformPoint(anchor.Local);
                if (point.y <= y + .5f ||
                    !Floor(point, mask, out var hit) || hit.collider != anchor.Floor) continue;
                var feet = hit.point + Vector3.up * .04f;
                if (Physics.CheckCapsule(feet + Vector3.up * .28f, feet + Vector3.up * 1.62f,
                    .26f, obstacles, QueryTriggerInteraction.Ignore)) continue;
                destination = feet;
                return true;
            }
            return false;
        }
    }
}
