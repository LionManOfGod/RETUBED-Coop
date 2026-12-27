using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Ballistics.Content;
using Footlong.Content;
using Footlong.FirearmModules;
using UnityEngine;

namespace RetubedCoop
{
    // The rounds that can be seen in a magazine in somebody's hand, or in the gun they hold. Each player says which of
    // them their own game shows, and the others draw the same ones. They are pictures only: nobody can take one.
    internal sealed class HeldRounds
    {
        internal const int Channel = 4;
        private const int Most = 10;
        internal const int Size = 19; // What it is, fired or not, place (3 x 16 bit), turn (4 x 16 bit).
        private const long Every = 150;
        private const float Reach = 1f;
        private static long next;
        internal static int Drawn;
        internal static Func<ulong, byte[]> Said;

        private readonly List<RoundDisplay> shown = new List<RoundDisplay>();
        private Transform on;
        private byte[] last;

        internal static void Tell(PoseSession session, Player player, CombatItems items, long now)
        {
            if (session == null || !player || items == null || now < next) return;
            next = now + Every;
            var data = new List<byte>(64);
            foreach (var hand in new[] { player.LeftInteractionHand, player.RightInteractionHand })
            {
                Transform root = null;
                var magazines = new Magazine[0];
                ItemDef item = null;
                if (HeldGunView.Held(hand) is { } gun && gun)
                {
                    root = gun.transform;
                    item = gun.itemDef;
                    var well = gun.GetComponentInChildren<MagazineWell>();
                    if (well && well.CurrentMagazine) magazines = Joined(well.CurrentMagazine);
                }
                else if (hand && hand.IsHoldingSomething && SharedItems.Primary(hand.HoldingInteractable) is { } held && held &&
                    (magazines = Joined(held)).Length > 0 && held.TryGetComponent<Storable>(out var stored) && stored.Def)
                {
                    root = stored.transform;
                    item = stored.Def.Item;
                }
                Write(data, items, root, item, magazines);
            }
            session.SetWord(Channel, data.ToArray());
        }

        // Two taped together, or five on a wheel, are one thing.
        internal static Magazine[] Joined(Component one) => one.GetComponentInParent<CompoundMagazine>() is { } all && all ? all.GetComponentsInChildren<Magazine>() :
            one.TryGetComponent<Magazine>(out var single) ? new[] { single } : new Magazine[0];

        private static void Write(List<byte> to, CombatItems items, Transform root, ItemDef item, Magazine[] magazines)
        {
            if (!root || !item || !items.TryGetId(item, out uint whose)) { to.AddRange(new byte[5]); return; }
            to.AddRange(BitConverter.GetBytes(whose));
            int count = to.Count;
            to.Add(0);
            foreach (var magazine in magazines) to[count] += (byte)Write(to, items, magazine, root.position, root.rotation, Most - to[count], false);
        }

        // Put away, a thing is switched off as a whole.
        internal static int Write(List<byte> to, CombatItems items, Magazine magazine, Vector3 origin, Quaternion facing, int most, bool away)
        {
            int count = 0;
            var displays = magazine ? magazine.RoundDisplays : null;
            if (displays == null) return 0;
            int rounds = Mathf.Min(magazine.RoundCount(), displays.Length);
            for (int i = 0; i < rounds && count < most; i++)
            {
                var display = displays[i];
                if (display?.Data == null || !display.Data.def || !display.gameObject ||
                    !(away ? display.gameObject.activeSelf : display.gameObject.activeInHierarchy) || !items.TryGetId(display.Data.def, out uint round)) continue;
                var place = Quaternion.Inverse(facing) * (display.transform.position - origin);
                var turn = Quaternion.Inverse(facing) * display.transform.rotation;
                if (Mathf.Abs(place.x) > Reach || Mathf.Abs(place.y) > Reach || Mathf.Abs(place.z) > Reach) continue;
                count++;
                to.AddRange(BitConverter.GetBytes(round));
                to.Add((byte)(display.Data.fired ? 1 : 0));
                foreach (float value in new[] { place.x, place.y, place.z, turn.x, turn.y, turn.z, turn.w })
                    to.AddRange(BitConverter.GetBytes((short)Mathf.RoundToInt(Mathf.Clamp(value, -1, 1) * 32000)));
            }
            return count;
        }

        // For things that are not in a hand.
        internal void Put(CombatItems items, Transform mount, byte[] said, int at, int count)
        {
            on = mount;
            for (int i = 0; i < count; i++, at += Size) Draw(items, said, at, i);
            Trim(count);
        }

        private void Trim(int count)
        {
            while (shown.Count > count)
            {
                shown[shown.Count - 1]?.Dispose();
                shown.RemoveAt(shown.Count - 1);
            }
        }

        internal void Show(CombatItems items, ulong owner, Side side, uint item, Transform mount)
        {
            if (owner == 0) return;
            if (mount != on)
            {
                Clear();
                on = mount;
                last = null;
            }
            var said = Said?.Invoke(owner);
            if (!mount || said == null || said == last) return;
            int at = 0;
            for (int hand = 0; hand < 2; hand++)
            {
                // Other people wrote this.
                if (at + 5 > said.Length || said[at + 4] > Most || at + 5 + said[at + 4] * Size > said.Length) return;
                uint whose = BitConverter.ToUInt32(said, at);
                int count = said[at + 4];
                at += 5;
                if (hand != (side == Side.Left ? 0 : 1)) { at += count * Size; continue; }
                if (whose != item) return; // Still about what was in the hand before.
                last = said;
                for (int i = 0; i < count; i++, at += Size) Draw(items, said, at, i);
                Trim(count);
                return;
            }
        }

        private void Draw(CombatItems items, byte[] said, int at, int i)
        {
            if (i == shown.Count) shown.Add(null);
            bool fired = said[at + 4] == 1;
            float Value(int n) => BitConverter.ToInt16(said, at + 5 + n * 2) / 32000f;
            var turn = new Quaternion(Value(3), Value(4), Value(5), Value(6));
            bool known = items.TryGetValue(BitConverter.ToUInt32(said, at), out var def) & Mathf.Abs(Quaternion.Dot(turn, turn) - 1) < .1f;
            var display = shown[i];
            if (display != null && (!known || display.Data.def != def || display.Data.fired != fired))
            {
                display.Dispose();
                shown[i] = display = null;
            }
            if (!known) return;
            if (display == null)
            {
                if (!def.TryGetProperty<ItemRoundDef>(out var round)) return;
                var models = RoundModelCache.GetCachedRoundData(round);
                if ((fired ? models.FiredModels : models.UnfiredModels).Length == 0) return;
                shown[i] = display = new RoundDisplay(new RoundData(def) { fired = fired });
                display.transform.SetParent(on, false);
                Drawn++;
            }
            display.transform.SetLocalPositionAndRotation(new Vector3(Value(0), Value(1), Value(2)), turn.normalized);
        }

        internal void Clear()
        {
            // What was on a thing that is gone went with it.
            foreach (var display in shown) if (display != null && display.gameObject) display.Dispose();
            shown.Clear();
            on = null;
            last = null;
        }
    }
}
