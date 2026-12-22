using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class PrivateExtraction
    {
        private ExtractedItem guardedWeapon;

        // A full well or occupied mount can also refuse a second part. Check
        // the installed prefix independently of each native refusal.
        private static void RequireGridGuard(Component target, string method, Component part)
        {
            var patches = Harmony.GetPatchInfo(AccessTools.Method(target.GetType(),method));
            var prefix = patches?.Prefixes.SingleOrDefault(p => p.PatchMethod.DeclaringType == typeof(LevelRecycler));
            if (prefix == null || (bool)prefix.PatchMethod.Invoke(null,new object[] { target,part }))
                throw new InvalidOperationException("Missing preview refusal for " + method);
        }

        private void CheckGuardTrial(uint id, ExtractedItem snapshot)
        {
            if (!guest || id == 0 || id != trialGun || !session.Playing || session.Sandbox ||
                session.StageNumber != 0 || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GRID_GUARD") != "1" ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUN_GRID") != "1" ||
                !FieldVendos.TrialProfile("Guest")) return;
            var entry = local.Single(e => e.Id == id);
            if (entry.Spawned.Count != 3 || !entry.Item.IsInStorage ||
                entry.Container.GetStored().Single() != entry.Item || Extracted != baseline ||
                entry.Spawned.Any(o => !o || !IsPreview(o.GetComponent<Interactable>()) ||
                    (o.TryGetComponent<Throwable>(out var t) && (t.multiGrabProfile || t.parentMultiGrab))))
                throw new InvalidOperationException("The stored trial pistol is not an isolated preview.");
            if (drew)
            {
                if (!sawDraw || guardedWeapon == null || !SameWeapon(guardedWeapon,snapshot))
                    throw new InvalidOperationException("Grid withdrawal changed the guarded weapon.");
                Debug.Log($"[Tube] PASS recovered guarded pistol id={id} unchanged after withdrawal.");
                return;
            }

            var gun = entry.Primary.GetComponent<SelfLoadingFirearm>();
            var barrel = gun.GetBarrel(0);
            var chamber = barrel.chamber;
            if (!chamber.Loaded() || chamber.LoadedRound().fired)
                throw new InvalidOperationException("Guard trial requires a live chamber.");
            int shots = 0;
            void Observe(EventTracker.EventType kind,object source,object[] data)
            {
                if (kind == EventTracker.EventType.Shoot) shots++;
            }
            var tracker = Singleton<EventTracker>.I;
            tracker.OnEventTracked.AddListener(Observe);
            try { gun.Fire(chamber,barrel); }
            finally { tracker.OnEventTracked.RemoveListener(Observe); }
            var afterFire = Capture(entry.Primary.gameObject);
            if (shots != 0 || !chamber.Loaded() || chamber.LoadedRound().fired ||
                afterFire == null || !SameWeapon(snapshot,afterFire))
                throw new InvalidOperationException("Preview fired, changed ammunition or emitted a shooting event.");
            Debug.Log($"[Tube] PASS guarded pistol id={id} blocked fire with live chamber and zero Shoot events.");

            var well = gun.GetMagazineWell(0);
            var magazine = well.CurrentMagazine;
            var attachment = entry.Spawned.Select(o => o.GetComponent<Attachment>()).Single(a => a);
            var mount = attachment.AttachedMount;
            var disposable = new List<GameObject>();
            GameObject Spawn(string name)
            {
                var obj = Items.SpawnItem(items.TrialItem("extref://footlong.base/" + name),
                    point + Vector3.up,Quaternion.identity);
                if (!obj) throw new InvalidOperationException("Missing grid guard fixture " + name);
                disposable.Add(obj);
                return obj;
            }
            try
            {
                var spare = Spawn("M1911A1").GetComponent<SelfLoadingFirearm>();
                var spareWell = spare.GetMagazineWell(0);
                var spareMount = spare.GetComponentInChildren<AttachmentMount>();
                var spareMagazine = Spawn("M1911A1_7rd_Magazine").GetComponent<Magazine>();
                var sparePart = Spawn("Suppressor_Magma45").GetComponent<Attachment>();
                RequireGridGuard(well,nameof(MagazineWell.TryInsertMagazine),spareMagazine);
                RequireGridGuard(spareWell,nameof(MagazineWell.TryInsertMagazine),magazine);
                foreach (string method in new[] { nameof(Attachment.TryAttach),nameof(Attachment.DirectAttach) })
                {
                    RequireGridGuard(sparePart,method,mount);
                    RequireGridGuard(attachment,method,spareMount);
                }
                if (well.TryInsertMagazine(spareMagazine,1f,true) || spareWell.TryInsertMagazine(magazine,1f,true) ||
                    sparePart.TryAttach(mount) || attachment.TryAttach(spareMount) ||
                    sparePart.DirectAttach(mount,0,0,0,false,0) || attachment.DirectAttach(spareMount,0,0,0,false,0) ||
                    spareWell.CurrentMagazine || spareMagazine.currentMagazineWell || sparePart.Attached)
                    throw new InvalidOperationException("Preview exchanged parts with the spare pistol.");
                if (!spareWell.TryInsertMagazine(spareMagazine,1f,true) ||
                    !sparePart.DirectAttach(spareMount,0,0,0,false,0))
                    throw new InvalidOperationException("The compatible spare pistol could not be assembled.");
            }
            finally
            {
                foreach (var obj in disposable)
                    if (obj) { obj.SetActive(false); Object.Destroy(obj); }
            }
            var after = Capture(entry.Primary.gameObject);
            if (well.CurrentMagazine != magazine || attachment.AttachedMount != mount ||
                entry.Container.GetStored().Single() != entry.Item || after == null || !SameWeapon(snapshot,after))
                throw new InvalidOperationException("Guarded private pistol changed in storage.");
            guardedWeapon = snapshot;
            Debug.Log($"[Tube] PASS guarded pistol id={id} refused magazine and attachment swaps both ways.");
        }
    }
}
