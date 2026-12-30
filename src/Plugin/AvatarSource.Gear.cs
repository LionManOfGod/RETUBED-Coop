using System.Collections.Generic;
using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        // As the last picture of this body numbers them. A stowed thing hangs by its pocket point.
        internal void Stowed(System.Action<uint, byte, Component, uint, Vector3, Quaternion> tell)
        {
            for (int i = 0; i < look.VisibleCount; i++)
            {
                var item = pocketRoots[i];
                if (!item || !item.TryGetComponent<Storable>(out var stored)) continue;
                var origin = stored.PocketOrigin;
                tell((uint)i, RetubedCoop.Stowed.Pocket, item, look.Items[i], origin.WorldPosition(stored.transform), origin.WorldRotation(stored.transform));
            }
            for (int i = 0; i < look.FittingCount; i++)
            {
                var part = fittings.Shown[i];
                if (!part) continue;
                // The rounds of a gun in the hand are told elsewhere.
                if (look.Fittings[i].Parent >= Appearance.Capacity && !(part is Attachment)) continue;
                tell((uint)i, RetubedCoop.Stowed.Fitting, part, look.Fittings[i].Item, part.transform.position, part.transform.rotation);
            }
        }

        // Numbered as the other players hear about them.
        internal Pocket PocketAt(int index) => index == 0 ? leftHolster : index == 1 ? rightHolster : index >= 2 && index - 2 < mounts.Length ? mounts[index - 2] : null;

        // Another player pulls something out of a pocket or off this body. A stack
        // comes apart, and whoever took it gathers the pieces.
        internal List<Interactable> TakeOff(byte index, uint content)
        {
            var found = new List<Interactable>();
            if (index < PlayerView.PocketGear)
            {
                var slot = PlayerView.OwnSlot(player, index);
                if (!PlayerView.Grabbable(slot) || !slot.Worn || !slot.Worn.Def || !catalog.TryGetId(slot.Worn.Def.Item, out uint id) || id != content) return found;
                if (slot.IsHarnessing) slot.SetHarnessed(null);
                var gear = slot.RemoveFromSlot(null);
                if (!gear) return found;
                var body = gear.storable.interactable;
                body.Root.transform.position = player.GetUnoccludedPosition(gear.storable.Rigidbody);
                if (body.throwable) body.throwable.PlayUnholsterSound(slot.transform);
                found.Add(SharedItems.Primary(body));
                return found;
            }
            int at = index - PlayerView.PocketGear;
            bool Fits(int i) => i >= 0 && i < look.Count && look.Items[i] == content && pocketRoots[i] && look.StackSide(i) < 0;
            if (!Fits(at)) at = Enumerable.Range(0, look.Count).Where(Fits).DefaultIfEmpty(-1).First();
            if (at < 0) return found;
            var wanted = pocketRoots[at];
            foreach (var shown in pockets)
            {
                if (!shown) continue;
                var stored = shown.GetMainStored();
                if (!stored) continue;
                bool stacked = StoredStack(stored, out var stack);
                if (stacked ? !stack.children.Contains(wanted.throwable) : SharedItems.Primary(stored.interactable) != wanted) continue;
                var proxy = (GameObject)Proxy.GetValue(shown);
                var place = proxy ? proxy.transform : shown.transform;
                var (spot, turn) = (place.position, place.rotation);
                var pocket = shown.virtualPocket ? shown.virtualPocketSource : shown;
                if (pocket.IsHarnessing) pocket.SetHarnessed(null);
                pocket.Remove(stored);
                stored.interactable.Root.transform.SetPositionAndRotation(spot, turn);
                if (stored.interactable.throwable) stored.interactable.throwable.PlayUnholsterSound(shown.transform);
                found.Add(wanted);
                if (!stacked) return found;
                foreach (var child in stack.children) if (child && child.interactable != wanted) found.Add(child.interactable);
                AccessTools.Method(typeof(MultiGrabInstance), "Dissolve").Invoke(stack, null);
                return found;
            }
            return found;
        }
    }
}
