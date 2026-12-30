using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Where a hand has to close to take something off another player's body. Pockets
    // go by what sticks out of them. Worn things go by the game's own grab zones,
    // moved from this player's body to the other's.
    internal sealed partial class PlayerView
    {
        internal const byte PocketGear = 100;
        private static readonly System.Reflection.FieldInfo WearPoint = AccessTools.Field(typeof(WearableSlot), "wearPoint"),
            CanGrab = AccessTools.Field(typeof(WearableSlot), "canGrab");
        private Appearance shown;

        internal static WearableSlot OwnSlot(Player player, int index)
        {
            var slots = player.wearableSlots;
            return index switch { 0 => slots.head, 1 => slots.face, 2 => slots.chest, 3 => slots.belt, 4 => slots.backpack, 5 => slots.ears, _ => null };
        }

        internal static bool Grabbable(WearableSlot slot) => slot && !slot.IsCosmetic && (bool)CanGrab.GetValue(slot);

        private static Matrix4x4 At(Transform t) => Matrix4x4.TRS(t.position, t.rotation, Vector3.one);

        // From this player's slot to the same slot on the other one.
        private bool Across(Player player, int index, WearableSlot slot, out Matrix4x4 across)
        {
            across = Matrix4x4.identity;
            if (index < 2 || index > 4) { across = At(markers[0]) * At(player.Head).inverse; return true; }
            var pose = shown.Gear[index - 2];
            if (pose.Empty) return false;
            var worn = At(root) * Matrix4x4.TRS(new Vector3(pose.X, pose.Y, pose.Z), new Quaternion(pose.Qx, pose.Qy, pose.Qz, pose.Qw), Vector3.one);
            var wear = (LocalPoint)WearPoint.GetValue(slot);
            across = worn * (At(slot.transform) * Matrix4x4.TRS(wear.localPosition, wear.localRotation, Vector3.one)).inverse;
            return true;
        }

        private static float Distance(Collider zone, Vector3 point)
        {
            var part = zone.transform;
            var local = part.InverseTransformPoint(point);
            Vector3 near;
            if (zone is SphereCollider ball) near = ball.center + Vector3.ClampMagnitude(local - ball.center, ball.radius);
            else if (zone is BoxCollider box) near = new Bounds(box.center, box.size).ClosestPoint(local);
            else if (zone is CapsuleCollider rod)
            {
                var axis = Vector3.zero;
                axis[rod.direction] = 1;
                float half = Mathf.Max(0, rod.height / 2 - rod.radius);
                var core = rod.center + axis * Mathf.Clamp(Vector3.Dot(local - rod.center, axis), -half, half);
                near = core + Vector3.ClampMagnitude(local - core, rod.radius);
            }
            else if (zone is MeshCollider mesh && mesh.sharedMesh) near = mesh.sharedMesh.bounds.ClosestPoint(local);
            else return float.MaxValue;
            return (part.TransformPoint(near) - point).magnitude;
        }

        internal float Gear(Player player, Vector3 point, float within, out byte index, out uint content)
        {
            index = 0;
            content = 0;
            float best = within;
            if (shown == null || !built || (markers[0].position - point).sqrMagnitude > 2 * 2) return float.MaxValue;
            for (int i = 0; i < shown.VisibleCount; i++)
            {
                var part = parts[Appearance.Slots + i];
                if (part == null || part.Visuals.Count == 0 || !part.Visuals[0] || shown.StackSide(i) >= 0) continue;
                float distance = HeldSolid.Distance(part.Visuals[0].transform, point);
                if (distance >= best) continue;
                best = distance;
                index = (byte)(PocketGear + i);
                content = shown.Items[i];
            }
            if (content != 0) return best;
            for (int i = 0; i < 6; i++)
            {
                var slot = OwnSlot(player, i);
                if (shown.Worn[i] == 0 || !Grabbable(slot) || !Across(player, i, slot, out var across)) continue;
                var here = across.inverse.MultiplyPoint3x4(point);
                foreach (var zone in slot.GetComponentInParent<Interactable>().GetComponentsInChildren<Collider>(true))
                {
                    float distance = Distance(zone, here);
                    if (distance >= best) continue;
                    best = distance;
                    index = (byte)i;
                    content = shown.Worn[i];
                }
            }
            return content == 0 ? float.MaxValue : best;
        }

        // From this point to the backpack on their back.
        internal float PackDistance(Vector3 point)
        {
            if (shown == null || !built || shown.Worn[4] == 0 || (markers[0].position - point).sqrMagnitude > 2 * 2 || parts[4] == null) return float.MaxValue;
            float best = float.MaxValue;
            foreach (var visual in parts[4].Visuals) if (visual) best = Mathf.Min(best, HeldSolid.Distance(visual.transform, point));
            return best;
        }

        internal int TrialPouches => parts[3]?.PouchCount ?? 0;
        internal int TrialPile(int side) => shown == null ? 0 : Enumerable.Range(0, shown.VisibleCount)
            .Count(i => shown.StackSide(i) == side && parts[Appearance.Slots + i]?.Visuals.Count > 0);

        internal bool TrialGear(Player player, bool pocket, CombatItems catalog, string name, out Vector3 point)
        {
            point = default;
            if (shown == null || !built) return false;
            for (int i = 0; pocket && i < shown.VisibleCount; i++)
            {
                var part = parts[Appearance.Slots + i];
                if (part == null || part.Visuals.Count == 0 || !catalog.TryGetValue(shown.Items[i], out var item) || item.name != name) continue;
                point = HeldSolid.Middle(part.Visuals[0].transform);
                return true;
            }
            if (pocket || shown.Worn[4] == 0) return false;
            var slot = OwnSlot(player, 4);
            if (!Across(player, 4, slot, out var across)) return false;
            var zones = slot.GetComponentInParent<Interactable>().GetComponentsInChildren<Collider>(true);
            if (zones.Length == 0) return false;
            var zone = zones[0];
            var middle = zone is SphereCollider ball ? ball.center : zone is BoxCollider box ? box.center : zone is CapsuleCollider rod ? rod.center : Vector3.zero;
            point = across.MultiplyPoint3x4(zone.transform.TransformPoint(middle));
            return true;
        }
    }
}
