using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    // What is not in a hand: guns in holsters and packs, sights and grips on any gun, magazines in pouches, and guns that
    // lie around in the host's level. Each player tells how theirs are folded and which rounds can be seen in them.
    internal static class Stowed
    {
        internal const int Channel = 5;
        internal const byte Pocket = 0, Fitting = 1, Ground = 2, GroundPart = 3;
        private const int Head = 12, MostRounds = 3; // Which (4), kind, part, item (4), folds, rounds.
        private const long Every = 250;
        private const float FinePart = .015f;
        private static long next;
        private static int fresh; // Reading a gun's parts for the first time takes a moment.
        internal static int Told, Shown, Rounds;

        internal sealed class Entry
        {
            internal uint Item;
            internal byte[] Raw;
            internal Dictionary<int, Pose> Moved;
            internal int Rounds, RoundsAt;
        }

        private sealed class Watch { internal GunShape.Shape Shape; internal uint Item; internal byte[] Said; internal long Seen; }
        private static readonly Dictionary<Transform, Watch> watches = new Dictionary<Transform, Watch>();
        private static readonly List<Transform> gone = new List<Transform>();

        internal static Transform Base(GameObject thing)
        {
            var gun = thing.GetComponentInChildren<FirearmBase>(true);
            return gun ? gun.transform : thing.transform;
        }

        private static byte[] Parts(Transform real, uint item, CombatItems items, long now, long pause)
        {
            if (!watches.TryGetValue(real, out var watch) || watch.Item != item)
            {
                if (fresh-- <= 0) return null;
                watch?.Shape.Drop();
                watches[real] = watch = new Watch { Item = item, Shape = new GunShape.Shape() };
                if (items.TryGetValue(item, out var def) && def) watch.Shape.Take(real, def, real.GetComponent<FirearmBase>() ? GunShape.Small : FinePart);
            }
            if (watch.Said == null || now - watch.Seen >= pause)
            {
                var data = new List<byte>();
                watch.Shape.Parts(data);
                watch.Said = data.ToArray();
            }
            watch.Seen = now;
            return watch.Said;
        }

        private static void Add(List<byte> to, uint which, byte kind, byte part, uint item, byte[] folds, List<byte> rounds, int count)
        {
            int moved = folds == null ? 0 : folds[0];
            if (moved == 0 && count == 0 || to.Count + Head + moved * GunShape.Size + count * HeldRounds.Size > PoseSession.WordMost) return;
            to.AddRange(BitConverter.GetBytes(which));
            to.Add(kind);
            to.Add(part);
            to.AddRange(BitConverter.GetBytes(item));
            to.Add((byte)moved);
            to.Add((byte)count);
            if (moved > 0) to.AddRange(folds.Skip(1));
            if (count > 0) to.AddRange(rounds);
        }

        private static void Thing(List<byte> to, uint which, byte kind, Component thing, uint item, Vector3 place, Quaternion turn, CombatItems items, long now)
        {
            if (!thing) return;
            byte[] folds = null;
            var gun = thing.GetComponentInChildren<FirearmBase>(true);
            if (gun) folds = Parts(gun.transform, item, items, now, 0);
            else if (thing.TryGetComponent<Attachment>(out _)) folds = Parts(thing.transform, item, items, now, 0);
            var rounds = new List<byte>();
            int count = 0;
            if (!gun)
                foreach (var magazine in HeldRounds.Joined(thing))
                    count += HeldRounds.Write(rounds, items, magazine, place, turn, MostRounds - count, true);
            Add(to, which, kind, 0, item, folds, rounds, count);
        }

        internal static Entry TrialEntry(Component thing, uint item, CombatItems items)
        {
            fresh = 3;
            var data = new List<byte>();
            Thing(data, 7, Pocket, thing, item, thing.transform.position, thing.transform.rotation, items, 0);
            return Read(data.ToArray()).TryGetValue((7, Pocket, 0), out var entry) ? entry : null;
        }

        internal static void Tell(PoseSession session, AvatarSource body, SharedItems shared, CombatItems items, bool host, long now)
        {
            if (session == null || body == null || items == null || now < next) return;
            next = now + Every;
            fresh = 3;
            var data = new List<byte>(256);
            body.Stowed((which, kind, thing, item, place, turn) => Thing(data, which, kind, thing, item, place, turn, items, now));
            if (host) shared?.Lying((which, part, thing, item) => Add(data, which, part < 0 ? Ground : GroundPart, (byte)Mathf.Max(0, part), item, Parts(thing, item, items, now, 1000), null, 0));
            foreach (var entry in watches) if (!entry.Key || now - entry.Value.Seen > 5000) gone.Add(entry.Key);
            foreach (var key in gone) { watches[key].Shape.Drop(); watches.Remove(key); }
            gone.Clear();
            if (data.Count > 0) Told++;
            session.SetWord(Channel, data.ToArray());
        }

        private static readonly Dictionary<ulong, (byte[] Said, Dictionary<(uint, byte, byte), Entry> Read)> heard = new Dictionary<ulong, (byte[], Dictionary<(uint, byte, byte), Entry>)>();
        internal static Func<ulong, byte[]> Said;

        internal static Entry Of(ulong owner, uint which, byte kind, byte part, uint item)
        {
            var said = Said?.Invoke(owner);
            if (said == null) return null;
            if (!heard.TryGetValue(owner, out var known) || known.Said != said) heard[owner] = known = (said, Read(said));
            return known.Read.TryGetValue((which, kind, part), out var entry) && entry.Item == item ? entry : null;
        }

        // Other people wrote this. What follows a mistake is left out.
        internal static Dictionary<(uint, byte, byte), Entry> Read(byte[] said)
        {
            var found = new Dictionary<(uint, byte, byte), Entry>();
            for (int at = 0; at + Head <= said.Length;)
            {
                int folds = said[at + 10], rounds = said[at + 11], size = Head + folds * GunShape.Size + rounds * HeldRounds.Size;
                if (folds > GunShape.Most || rounds > MostRounds || at + size > said.Length) break;
                var entry = new Entry { Item = BitConverter.ToUInt32(said, at + 6), Raw = new byte[size], Rounds = rounds, RoundsAt = Head + folds * GunShape.Size };
                Buffer.BlockCopy(said, at, entry.Raw, 0, size);
                entry.Moved = GunShape.Read(entry.Raw, Head, folds);
                if (entry.Moved == null) break;
                found[(BitConverter.ToUInt32(said, at), said[at + 4], said[at + 5])] = entry;
                at += size;
            }
            return found;
        }

        // One drawn copy. Its pieces are matched with the parts of the original while nothing on it has moved yet.
        internal sealed class View
        {
            private readonly HeldRounds rounds = new HeldRounds();
            private readonly List<(Transform Copy, Transform[] Chain, int[] Index)> pieces = new List<(Transform, Transform[], int[])>();
            private Entry last;
            private bool bound;
            private static int logged;
            private Matrix4x4 before;

            // Frame: the place on the original that the copy's own middle stands for.
            internal void Show(Entry entry, CombatItems items, Transform root, GameObject made, Pose frame)
            {
                if (entry == last || !root || !made) return;
                bool same = entry != null && last != null && entry.Raw.AsSpan(Head).SequenceEqual(last.Raw.AsSpan(Head));
                var moved = entry?.Moved;
                int was = last?.Moved.Count ?? 0;
                last = entry;
                if (same) return;
                if (was > 0 || moved != null && moved.Count > 0)
                {
                    if (!bound) Bind(root, made.transform, frame);
                    foreach (var (copy, chain, index) in pieces)
                    {
                        if (!copy) continue;
                        var at = before;
                        for (int i = 0; i < chain.Length; i++)
                            at *= moved != null && moved.TryGetValue(index[i], out var there) ? Matrix4x4.TRS(there.position, there.rotation, chain[i].localScale) :
                                Matrix4x4.TRS(chain[i].localPosition, chain[i].localRotation, chain[i].localScale);
                        copy.localPosition = at.GetColumn(3);
                        copy.localRotation = at.rotation;
                    }
                    if (moved != null && moved.Count > 0) Shown++;
                }
                rounds.Put(items, root, entry?.Raw, entry?.RoundsAt ?? 0, entry?.Rounds ?? 0);
                Rounds += entry?.Rounds ?? 0;
                if (entry != null && ++logged <= (PresencePlugin.FoldTrial ? 200 : 5)) Debug.Log($"[Stowed] {made.name}: kind={entry.Raw[4]} folded={entry.Moved.Count} of {pieces.Count} pieces, rounds={entry.Rounds}");
            }

            private void Bind(Transform root, Transform made, Pose frame)
            {
                bound = true;
                before = Matrix4x4.TRS(frame.position, frame.rotation, Vector3.one).inverse;
                var plan = new GunShape.Plan(Base(made.gameObject));
                var free = made.GetComponentsInChildren<MeshRenderer>(true).ToList();
                for (int c = 0; c < root.childCount; c++)
                {
                    var copy = root.GetChild(c);
                    if (!copy.TryGetComponent<MeshFilter>(out var mesh)) continue;
                    var model = free.FirstOrDefault(r =>
                    {
                        if (!r.TryGetComponent<MeshFilter>(out var own) || own.sharedMesh != mesh.sharedMesh) return false;
                        var at = before * made.worldToLocalMatrix * r.transform.localToWorldMatrix;
                        return ((Vector3)at.GetColumn(3) - copy.localPosition).sqrMagnitude < 1e-6f && Quaternion.Angle(at.rotation, copy.localRotation) < 1;
                    });
                    if (!model) continue;
                    free.Remove(model);
                    var chain = new List<Transform>();
                    for (var at = model.transform; at && at != made; at = at.parent) chain.Add(at);
                    chain.Reverse();
                    pieces.Add((copy, chain.ToArray(), chain.Select(t => plan.Parts.IndexOf(t)).ToArray()));
                }
            }

            internal void Clear() { rounds.Clear(); pieces.Clear(); bound = false; last = null; }
        }
    }
}
