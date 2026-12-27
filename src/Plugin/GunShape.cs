using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using UnityEngine;
using Footlong.Content;

namespace RetubedCoop
{
    // A gun with its stock folded or drawn out, or folded up as a whole, looks like that in everybody's game. Nothing here
    // knows how a gun folds: what stands elsewhere than on the gun as it was made is told, so every gun works, new ones too.
    internal static class GunShape
    {
        internal const int Channel = 0; // 1 to 3: maps and modes of other mods.
        internal const int Most = 24, Size = 16; // Part, place (3 x 16 bit), turn (4 x 16 bit).
        private const long Every = 150;
        private const float Reach = 1f;
        internal const float Small = .06f;
        private static long next;
        private static readonly Shape[] own = { new Shape(), new Shape() };

        // The parts of a gun as it was made, in an order that is the same on every PC.
        internal sealed class Plan
        {
            internal readonly List<Transform> Parts = new List<Transform>();
            internal Plan(Transform prefab) => Add(prefab);
            private void Add(Transform at)
            {
                Parts.Add(at);
                for (int i = 0; i < at.childCount; i++) Add(at.GetChild(i));
            }
        }

        internal sealed class Shape
        {
            private FirearmBase gun;
            private ObjectHandle<GameObject> handle;
            private readonly List<(int Index, Transform Made, Transform Real)> watched = new List<(int, Transform, Transform)>();

            internal void Take(FirearmBase now)
            {
                if (now == gun) return;
                Drop();
                gun = now;
                if (gun && gun.itemDef) Take(gun.transform, gun.itemDef, Small);
            }

            internal void Drop()
            {
                handle?.Release();
                handle = null;
                watched.Clear();
                gun = null;
            }

            internal void Take(Transform thing, ItemDef def, float small)
            {
                handle = def.Prefab.GetHandle();
                if (!handle.Object) return;
                var made = Stowed.Base(handle.Object);
                var plan = new Plan(made);
                var real = new Dictionary<Transform, Transform> { [made] = thing };
                for (int i = 1; i < plan.Parts.Count && i <= ushort.MaxValue; i++)
                {
                    var part = plan.Parts[i];
                    // Things that are put on a gun come after its own parts.
                    if (!real.TryGetValue(part.parent, out var above) || part.GetSiblingIndex() >= above.childCount) continue;
                    var same = above.GetChild(part.GetSiblingIndex());
                    if (same.name != part.name) continue;
                    real[part] = same;
                    // Not triggers, hammers and levers. They move all the time and nobody sees them from there.
                    if (part.GetComponentsInChildren<MeshRenderer>(true).Any(r => r.TryGetComponent<MeshFilter>(out var mesh) && mesh.sharedMesh && mesh.sharedMesh.bounds.size.magnitude > small))
                        watched.Add((i, part, same));
                }
            }

            internal void Write(List<byte> to, CombatItems items)
            {
                if (!gun || !gun.itemDef || !items.TryGetId(gun.itemDef, out uint item)) { to.AddRange(new byte[5]); return; }
                to.AddRange(BitConverter.GetBytes(item));
                Parts(to);
            }

            // How many, then each of them.
            internal void Parts(List<byte> to)
            {
                int count = to.Count;
                to.Add(0);
                foreach (var (index, made, real) in watched)
                {
                    if (!made || !real || to[count] == Most) continue;
                    Vector3 place = real.localPosition;
                    Quaternion turn = real.localRotation;
                    if ((place - made.localPosition).sqrMagnitude < .003f * .003f && Quaternion.Angle(turn, made.localRotation) < 3) continue;
                    if (Mathf.Abs(place.x) > Reach || Mathf.Abs(place.y) > Reach || Mathf.Abs(place.z) > Reach) continue;
                    to[count]++;
                    to.AddRange(BitConverter.GetBytes((ushort)index));
                    foreach (float value in new[] { place.x / Reach, place.y / Reach, place.z / Reach, turn.x, turn.y, turn.z, turn.w })
                        to.AddRange(BitConverter.GetBytes((short)Mathf.RoundToInt(Mathf.Clamp(value, -1, 1) * 32000)));
                }
            }
        }

        // What this player holds.
        internal static void Tell(PoseSession session, Player player, CombatItems items, long now)
        {
            if (session == null || !player || items == null || now < next) return;
            next = now + Every;
            own[0].Take(HeldGunView.Held(player.LeftInteractionHand));
            own[1].Take(HeldGunView.Held(player.RightInteractionHand));
            var data = new List<byte>(64);
            own[0].Write(data, items);
            own[1].Write(data, items);
            session.SetWord(Channel, data.ToArray());
        }

        // Other people wrote this. Null: nothing usable for that gun.
        internal static Dictionary<int, Pose> Read(byte[] data, Side side, uint item)
        {
            int at = 0;
            for (int hand = 0; data != null && hand < 2; hand++)
            {
                if (at + 5 > data.Length || data[at + 4] > Most || at + 5 + data[at + 4] * Size > data.Length) return null;
                uint whose = BitConverter.ToUInt32(data, at);
                int count = data[at + 4];
                at += 5;
                if (hand != (side == Side.Left ? 0 : 1) || whose != item) { at += count * Size; continue; }
                return Read(data, at, count);
            }
            return null;
        }

        internal static Dictionary<int, Pose> Read(byte[] data, int at, int count)
        {
            var found = new Dictionary<int, Pose>();
            for (int i = 0; i < count; i++, at += Size)
            {
                float Value(int n) => BitConverter.ToInt16(data, at + 2 + n * 2) / 32000f;
                var turn = new Quaternion(Value(3), Value(4), Value(5), Value(6));
                if (Mathf.Abs(Quaternion.Dot(turn, turn) - 1) > .1f) return null;
                found[BitConverter.ToUInt16(data, at)] = new Pose(Vector3.ClampMagnitude(new Vector3(Value(0), Value(1), Value(2)) * Reach, 2), turn.normalized);
            }
            return found;
        }
    }

    internal sealed partial class HeldGunView
    {
        internal static Func<ulong, byte[]> Shapes;
        internal static int Folds;
        private GunShape.Plan plan;
        private byte[] shape;
        private readonly List<(Transform Copy, Transform[] Chain, int[] Index)> pieces = new List<(Transform, Transform[], int[])>();

        private void BindShape(Transform gun, Dictionary<Renderer, Renderer> copies)
        {
            pieces.Clear();
            shape = null;
            plan = new GunShape.Plan(gun);
            foreach (var pair in copies)
            {
                // The slide has its own movement.
                if (slide && pair.Value.transform.IsChildOf(slide)) continue;
                var chain = new List<Transform>();
                for (var at = pair.Key.transform; at && at != gun; at = at.parent) chain.Add(at);
                chain.Reverse();
                pieces.Add((pair.Value.transform, chain.ToArray(), chain.Select(t => plan.Parts.IndexOf(t)).ToArray()));
            }
        }

        private void Fold()
        {
            if (Owner == 0 || plan == null) return;
            var said = Shapes?.Invoke(Owner);
            if (said == shape || said == null) return;
            var moved = GunShape.Read(said, Side, id);
            if (moved == null) return; // It is still about the gun before this one.
            shape = said;
            foreach (var (copy, chain, index) in pieces)
            {
                var at = Matrix4x4.identity;
                for (int i = 0; i < chain.Length; i++)
                    at *= moved.TryGetValue(index[i], out var there) ? Matrix4x4.TRS(there.position, there.rotation, chain[i].localScale) :
                        Matrix4x4.TRS(chain[i].localPosition, chain[i].localRotation, chain[i].localScale);
                copy.localPosition = at.GetColumn(3);
                copy.localRotation = at.rotation;
            }
            if (moved.Count > 0) Folds++;
        }
    }
}
