using Footlong;
using Footlong.FirearmModules;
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
                // Validate both hands before arming the latch. A release on an
                // unrelated or unconfirmed grip must not prime a later press.
                var item = other.Id == 0 || other.Id == lease.Id ? null : FindBody(other.Id);
                if (!item || !bodies.TryGetValue(item,out var spare) || spare.Suspended || !spare.Driven ||
                    spare.Lease.Owner != lease.Owner ||
                    spare.Lease.Hand != (lease.Hand == Side.Left ? Side.Right : Side.Left) ||
                    !SharedGunInput.Confirmed(lease,session.Tracks,now) ||
                    !SharedGunInput.Confirmed(spare.Lease,session.Tracks,now))
                {
                    gun.Reload = default;
                    continue;
                }
                if (!gun.Reload.Pressed(main,other,lease.Id,lease.Epoch,now-track.ReceivedAt) ||
                    !Clear(frame.Head,PresencePlugin.Capture(item.transform))) continue;
                if (item.TryGetComponent<Attachment>(out var part))
                {
                    if (InstallAccessory(entry.Key,gun,item,spare,part,frame.Head)) return;
                    continue;
                }
                if (LoadRounds(entry.Key,gun,item)) return;
                if (gun.Gun.GetMagazineWells().Length != 1) continue;
                var well = gun.Gun.GetMagazineWell(0);
                if (!well || well.HasUnlockedMagazine || !Clear(frame.Head,PresencePlugin.Capture(well.transform))) continue;
                if (!item.TryGetComponent<Magazine>(out var mag) || mag.IsInserted || !mag.Insertable ||
                    mag.RecentlyRemoved || !well.CompatibleType(mag.ContainerType) ||
                    (item.transform.position - well.transform.position).sqrMagnitude > .18f*.18f) continue;
                SwapMagazine(entry.Key,gun,item,spare,mag,well);
                // A swap changes the registry. Other players can reload on the next update.
                return;
            }
        }

        // One press loads one loose cartridge, or everything that fits from a
        // stripper clip or speedloader. The holder keeps whatever is left.
        private bool LoadRounds(Interactable weapon, Body gun, Interactable item)
        {
            var manual = gun.Control.Manual;
            float reach = float.PositiveInfinity;
            foreach (var chamber in Chambers(gun.Gun))
                reach = Mathf.Min(reach,(item.transform.position-chamber.transform.position).sqrMagnitude);
            if (reach > ManualGun.LoadReach*ManualGun.LoadReach) return false;
            int count = LoadInto(gun.Gun,manual,item,Consume);
            if (count == 0)
            {
                Debug.Log($"[Coop] Gun={gun.Lease.Id} had no room for {item.name} open={manual?.CanLoad}");
                return false;
            }
            nextSend = 0;
            Debug.Log($"[Coop] Guest loaded {count} into gun={gun.Lease.Id}");
            return true;
        }

        internal static Chamber[] Chambers(FirearmBase gun) => gun is SelfLoadingFirearm ? One(gun) : ManualGun.Chambers(gun);

        internal int LoadInto(FirearmBase gun, Interactable item, System.Action<Interactable> consume)
        {
            var manual = ManualGun.For(gun);
            manual?.Begin();
            return LoadInto(gun,manual,item,consume);
        }

        private static int LoadInto(FirearmBase gun, ManualGun manual, Interactable item, System.Action<Interactable> consume)
        {
            Magazine tube = null;
            if (manual == null)
            {
                if (gun.GetMagazineWells().Length != 0) return 0;
                foreach (var module in gun.GetInternalMagazines()) if (module?.Magazine) tube = module.Magazine;
                if (!tube) return 0;
            }
            bool Load(RoundData data) => manual != null ? manual.Load(data) : ManualGun.Load(tube,data);
            int count = 0;
            if (item.TryGetComponent<Round>(out var round))
            {
                if (round.roundData?.def == null || !Load(new RoundData(round.roundData.def) { fired = round.roundData.fired })) count = 0;
                else { consume(item); count = 1; }
            }
            else if (item.GetComponent<StripperClip>() || item.GetComponent<RevolverSpeedloader>())
            {
                foreach (var slot in item.GetComponent<ILoadable>().LoadableRoundHolders)
                    while (slot.RoundHolder.RoundCount() > 0)
                    {
                        var next = slot.RoundHolder.GetRound(0);
                        if (next?.def == null || !Load(new RoundData(next.def) { fired = next.fired })) break;
                        slot.RoundHolder.RemoveRound(0);
                        count++;
                    }
            }
            return count;
        }

        private bool InstallAccessory(Interactable weapon, Body gun, Interactable item, Body spare,
            Attachment part, TrackedPose head)
        {
            if (part.Attached || !AccessoryGrip(part.gameObject) || gun.Snapshot.PartCount >= ItemState.MaxParts ||
                (item.transform.position-weapon.transform.position).sqrMagnitude > .9f*.9f) return false;
            foreach (var sub in part.SubMounts)
                if (sub && sub.MountedAttachments.Count != 0) return false;
            AttachmentMount best = null;
            int slot = 0, point = 0;
            float rail = 0, score = .15f;
            bool flip = false;
            foreach (var mount in weapon.GetComponentsInChildren<AttachmentMount>())
            {
                if (!mount.TryFit(part,out _,out int index,out int attach,out _,out float pos,
                    out bool reversed,out float distance,out float linear) ||
                    mount.Mounts[index].IsSemiPermanent || (!mount.Mounts[index].IsRail && !mount.Mounts[index].IsThreaded) ||
                    !(linear <= .075f && distance < score) ||
                    !Clear(head,PresencePlugin.Capture(mount.transform))) continue;
                best = mount;
                slot = index;
                point = attach;
                rail = pos;
                flip = reversed;
                score = distance;
            }
            if (!best) return false;
            Restore(item,spare,false);
            if (!part.DirectAttach(best,slot,point,rail,flip,0)) return false;
            spare.Lease.Release();
            bodies.Remove(item);
            gun.Installed ??= new System.Collections.Generic.Dictionary<Attachment,uint>();
            gun.Installed[part] = spare.Lease.Id;
            weapon.grabAllowed = weapon.Root.grabAllowed = false;
            gun.Locked = weapon.Root;
            weapon.virtualRigidbody.IsKinematic = true;
            nextSend = 0;
            Debug.Log($"[Coop] Guest installed {part.name} on {best.name} id={spare.Lease.Id}");
            return true;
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
                if (gun.Auto && !gun.Gun.GetBarrel(0).chamber.Loaded())
                    foreach (var latch in gun.Auto.BoltCatches) latch.DisengageExternally();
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
