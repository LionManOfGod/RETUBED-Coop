using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    // An enemy pack with two items inside lies on the ground. The guest lifts it, gets
    // the real one, takes an item out, puts another in and lets both go.
    internal sealed partial class GunTrial
    {
        private const string Pack = "SosigBackpack_HEDCSling", Extra = "MetalContainer_Small";
        internal Handovers Handovers;
        private Bag bag;
        private bool worked, dropped;
        private long receivedAt, goneAt;
        private int[] seeds;

        private PoseFrame ReachPack(PoseFrame frame, long now)
        {
            // The real gun is in the real hand, so the real pose has to go out.
            if (whole && Handovers.Sent != 0) return frame;
            var packState = shared.States().FirstOrDefault(s => gunId == 0 ?
                s.Owner == 0 && (whole ? HandoffTrial.Equipped(s) : shared.Catalog[s.Content].name.StartsWith("SosigBackpack",StringComparison.Ordinal)) : s.Id == gunId);
            if (gunId == 0 && packState.Id != 0) { gunId = packState.Id; hand = packState.Pose; }
            if (gunId == 0) return shared.Request(frame,false,false);
            var head = new TrackedPose(hand.X-.3f,hand.Y+.45f,hand.Z+.1f,0,0,0,1);
            var left = new TrackedPose(hand.X-.4f,hand.Y,hand.Z,0,0,0,1);
            return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,left,hand),false,Handovers.Sent == 0);
        }

        internal static ItemDef Named(string name) => ContentLoadManager.GetAssetsOfType<ItemDef>().First(d => d && d.name == name);
        private static string[] Names(Bag bag) => SharedItems.Packed(bag.Interactable)
            .Select(i => i.GetComponent<Storable>().Def.Item.name).OrderBy(n => n,StringComparer.Ordinal).ToArray();

        private bool CheckPack(long now)
        {
            if (started == 0) started = now;
            if (now-started > (whole ? 50000 : 25000))
                throw new TimeoutException($"Pack trial stalled guest={guest} pack={gunId} sent={Handovers.Sent} returned={Handovers.Returned} worked={worked} dropped={dropped} holding={Handovers.Holding} kept: {Handovers.WhyKept()}");
            AvatarSource.PrepareDesktopHands(player);
            if (guest && !dropped) player.RightInteractionHand.doNotDrop.Set(3);
            if (whole) return guest ? GuestGun(now) : HostGun(now);
            return guest ? GuestPack(now) : HostPack();
        }

        private bool GuestPack(long now)
        {
            if (Handovers.Sent == 0) return false;
            if (receivedAt == 0) { receivedAt = now; bag = Handovers.LastItem.GetComponent<Bag>(); }
            if (now-receivedAt < 500) return false;
            var right = player.RightInteractionHand;
            if (!worked)
            {
                worked = true;
                if (SharedItems.Primary(right.HoldingInteractable) != bag.Interactable) throw new InvalidOperationException("The pack is not in the guest's hand.");
                if (!Names(bag).SequenceEqual(new[] { "Hammer","M3TrenchKnife" })) throw new InvalidOperationException("Wrong contents " + string.Join(",",Names(bag)));
                seeds = SharedItems.Packed(bag.Interactable).Append(bag.Interactable).Select(i => i.GetComponent<SerializableObjectRoot>().InstanceSeed).ToArray();
                bag.SetOpen(true,false);
                var hammer = SharedItems.Packed(bag.Interactable).First(i => i.GetComponent<Storable>().Def.Item.name == "Hammer").GetComponent<Storable>();
                bag.storageGrids.First(g => g?.grid && g.grid.GetStored().Contains(hammer)).grid.Remove(hammer);
                hammer.transform.position = right.transform.position+Vector3.up*.3f;
                var extra = Items.SpawnItem(Named(Extra),right.transform.position+Vector3.up,Quaternion.identity);
                if (!bag.TryDump(extra.GetComponent<Storable>(),false)) throw new InvalidOperationException("The guest could not fill the pack.");
                Debug.Log("[Hand] Guest swapped an item in the real pack.");
            }
            if (!dropped && now-receivedAt > 1500)
            {
                if (SharedItems.Primary(right.HoldingInteractable) != bag.Interactable) throw new InvalidOperationException("The guest lost the pack while using it.");
                dropped = true;
                right.doNotDrop.Set(0);
                var solid = right.collider;
                try { right.collider = null; right.ForceDrop(); }
                finally { right.collider = solid; }
            }
            if (Handovers.Returned < 2) return false;
            // Destroyed objects last until the end of the frame.
            if (goneAt == 0) goneAt = now;
            if (now-goneAt < 500) return false;
            int copies = UnityEngine.Object.FindObjectsByType<Storable>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                .Count(s => s.Def && s.Def.Item && s.Def.Item.name is Pack or "Hammer" or "M3TrenchKnife" && seeds.Contains(s.GetComponent<SerializableObjectRoot>()?.InstanceSeed ?? 0));
            if (copies != 0 || Handovers.Holding != 0) throw new InvalidOperationException($"The guest kept {copies} copies, holding={Handovers.Holding}.");
            int seen = shared.States().Count(s => shared.Catalog[s.Content].name is Pack or "Hammer");
            if (seen < 2) return false;
            Debug.Log("[Hand] PASS guest used the real pack and gave it back");
            return true;
        }

        private bool HostPack()
        {
            if (!worked)
            {
                worked = true;
                var place = player.Head.position+Vector3.up*.2f+Vector3.right*.4f;
                bag = Items.SpawnItem(Named(Pack),place,Quaternion.identity).GetComponent<Bag>();
                foreach (var name in new[] { "Hammer","M3TrenchKnife" })
                    if (!bag.TryDump(Items.SpawnItem(Named(name),place+Vector3.up,Quaternion.identity).GetComponent<Storable>(),false))
                        throw new InvalidOperationException($"{name} did not fit the pack.");
                bag.Interactable.Rigidbody.useGravity = false;
                return false;
            }
            if (Handovers.Returned < 2) return false;
            var packs = UnityEngine.Object.FindObjectsByType<Bag>(FindObjectsSortMode.None).Where(b => b.Interactable &&
                b.TryGetComponent<Storable>(out var s) && s.Def && s.Def.Item && s.Def.Item.name == Pack && shared.LooseId(b.Interactable) != 0).ToArray();
            if (packs.Length != 1) throw new InvalidOperationException($"Host has {packs.Length} packs.");
            if (!Names(packs[0]).SequenceEqual(new[] { "M3TrenchKnife",Extra })) throw new InvalidOperationException("Pack came back with " + string.Join(",",Names(packs[0])));
            Debug.Log("[Hand] PASS pack came back once with the guest's changes");
            return true;
        }
    }
}
