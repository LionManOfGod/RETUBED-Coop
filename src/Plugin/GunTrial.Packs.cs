using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    // An enemy pack with two items inside lies on the ground. The guest lifts it,
    // empties it with the trigger and takes one of the items.
    internal sealed partial class GunTrial
    {
        private const string Pack = "SosigBackpack_HEDCSling";
        private Bag bag;
        private Interactable[] inside;
        private uint taken;
        private long pressed;
        private TrackedPose prize;

        private PoseFrame ReachPack(PoseFrame frame, long now)
        {
            var packState = shared.States().FirstOrDefault(s => gunId == 0 ?
                s.Owner == 0 && shared.Catalog[s.Content].name.StartsWith("SosigBackpack",StringComparison.Ordinal) : s.Id == gunId);
            if (packState.Id == 0) return shared.Request(frame,false,false);
            if (gunId == 0) { gunId = packState.Id; hand = packState.Pose; last = shared.States().Max(s => s.Id); since = now; }
            long t = now-since;
            var head = new TrackedPose(hand.X-.3f,hand.Y+.45f,hand.Z+.1f,0,0,0,1);
            var left = new TrackedPose(hand.X-.4f,hand.Y,hand.Z,0,0,0,1);
            bool mine = packState.Owner == session.LocalId;
            if (mine && pressed == 0 && t > 700) pressed = now;
            var fell = shared.States().Where(s => s.Id > last).OrderBy(s => s.Id).ToArray();
            bool take = fell.Length > 0;
            if (take && taken == 0 && now-pressed > 700) { taken = fell[0].Id; }
            if (taken != 0)
            {
                var item = shared.States().FirstOrDefault(s => s.Id == taken);
                if (item.Owner == 0) prize = item.Pose;
                left = prize;
                head = new TrackedPose(prize.X-.2f,prize.Y+.6f,prize.Z,0,0,0,1);
            }
            return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,left,hand),
                taken != 0 && now-pressed > 1100,true,0,(byte)(pressed != 0 && now-pressed < 300 ? 255 : 0));
        }

        private bool CheckPack(long now)
        {
            if (started == 0) started = now;
            if (now-started > 25000)
                throw new TimeoutException($"Pack trial stalled guest={guest} pack={gunId} pressed={pressed != 0} taken={taken} shared={shared.BagsShared}");
            if (guest)
            {
                if (taken == 0 || !shared.States().Any(s => s.Id == taken && s.Owner == session.LocalId)) return false;
                Debug.Log($"[Bag] PASS guest emptied a pack and holds item={taken}");
                return true;
            }
            if (!bag)
            {
                var place = player.Head.position+Vector3.up*.2f+Vector3.right*.4f;
                var all = ContentLoadManager.GetAssetsOfType<ItemDef>();
                bag = Items.SpawnItem(all.First(d => d && d.name == Pack),place,Quaternion.identity).GetComponent<Bag>();
                inside = new[] { "Hammer","M3TrenchKnife" }.Select(n => all.First(d => d && d.name == n))
                    .Select(d => Items.SpawnItem(d,place+Vector3.up,Quaternion.identity).GetComponent<Interactable>()).ToArray();
                foreach (var item in inside)
                    if (!bag.TryDump(item.GetComponent<Storable>(),false)) throw new InvalidOperationException($"{item.name} did not fit the pack.");
                bag.Interactable.Rigidbody.useGravity = false;
                Debug.Log($"[Bag] Packed {bag.NumberOfItemsStored()} items");
                return false;
            }
            if (shared.LooseId(bag.Interactable) == 0 || bag.NumberOfItemsStored() > 0) return false;
            if (inside.Any(i => shared.LooseId(i) == 0)) throw new InvalidOperationException("An item from the pack was not shared.");
            if (!inside.Any(i => shared.CurrentHolder(i,now) != 0)) return false;
            Debug.Log("[Bag] PASS pack shared, emptied and one item in the guest's hand");
            return true;
        }
    }
}
