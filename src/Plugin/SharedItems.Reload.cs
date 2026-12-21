using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        // Read both leases after Drive so releases, hip storage and tracking loss win.
        private void ReloadHeldGuns(long now)
        {
            foreach (var entry in bodies)
            {
                var gun = entry.Value;
                var lease = gun.Lease;
                if (!gun.Gun || gun.Control == null || lease.Stored || !gun.Driven ||
                    gun.Suspended || !session.Tracks.TryGetValue(lease.Owner, out var track)) continue;
                var frame = track.Latest;
                var main = lease.Hand == Side.Left ? frame.LeftGrip : frame.RightGrip;
                var other = lease.Hand == Side.Left ? frame.RightGrip : frame.LeftGrip;
                long age = now - track.ReceivedAt;
                if (!gun.Reload.Pressed(main,other,lease.Id,lease.Epoch,age) ||
                    gun.Gun.GetMagazineWells().Length != 1) continue;
                var well = gun.Gun.GetMagazineWell(0);
                if (!well || well.HasUnlockedMagazine || !Clear(frame.Head,PresencePlugin.Capture(well.transform))) continue;
                var item = FindBody(other.Id);
                if (!item || !bodies.TryGetValue(item,out var spare) || spare.Suspended || !spare.Driven ||
                    spare.Lease.Owner != lease.Owner || spare.Lease.Epoch != other.Epoch ||
                    spare.Lease.Hand != (lease.Hand == Side.Left ? Side.Right : Side.Left) ||
                    !item.TryGetComponent<Magazine>(out var mag) || mag.IsInserted || !mag.Insertable ||
                    mag.RecentlyRemoved || !well.CompatibleType(mag.ContainerType) ||
                    (item.transform.position - well.transform.position).sqrMagnitude > .18f*.18f ||
                    !Clear(frame.Head,PresencePlugin.Capture(item.transform))) continue;
                SwapMagazine(entry.Key,gun,item,spare,mag,well);
                // A swap changes the registry. Other players can reload on the next update.
                return;
            }
        }

        private void SwapMagazine(Interactable weapon, Body gun, Interactable item, Body spare,
            Magazine magazine, MagazineWell well)
        {
            var old = well.CurrentMagazine;
            if (old && !well.RemoveMagazine()) return;
            // Release the loose body before the engine rebuilds the gun's compound.
            Restore(item,spare,false);
            spare.Lease.Release();
            bool inserted = well.TryInsertMagazine(magazine,1f);
            if (inserted)
            {
                bodies.Remove(item);
                gun.Inserted = magazine;
                gun.InsertedId = spare.Lease.Id;
                if (!gun.Gun.GetBarrel(0).chamber.Loaded())
                    foreach (var latch in gun.Gun.BoltCatches) latch.DisengageExternally();
            }
            // Either outcome leaves the previous magazine in the shared world.
            if (old) Register(old.GetComponent<Interactable>(),true);
            weapon.grabAllowed = false;
            weapon.Root.grabAllowed = false;
            gun.Locked = weapon.Root;
            weapon.virtualRigidbody.IsKinematic = true;
            nextSend = 0;
            Debug.Log($"[Coop] Guest reload gun={gun.Lease.Id} spare={spare.Lease.Id} inserted={inserted} ejected={old != null}");
        }
    }
}
