using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class PrivateExtraction
    {
        // The host owns the actual assembly. Only catalog IDs and bounded mount data
        // cross the network. The private preview never supplies the saved account record.
        private static ExtractedItem CaptureWeapon(SelfLoadingFirearm gun, int seed, CombatItems items)
        {
            if (gun.GetBarrels().Length != 1 || gun.GetMagazineWells().Length > 1 ||
                gun.GetInternalMagazines().Any(m => m != null)) return null;
            var weapon = new ExtractedItem.Weapon();
            var chamber = gun.GetBarrel(0).chamber;
            if (chamber.Loaded())
            {
                var round = chamber.LoadedRound();
                if (!items.TryGetId(round.def, out weapon.Chamber)) return null;
                weapon.Fired = round.fired;
            }
            ExtractedItem ammo = null;
            var well = gun.GetMagazineWell(0);
            if (well && well.CurrentMagazine)
            {
                var mag = well.CurrentMagazine;
                if (!well.HasLockedMagazine || !mag.TryGetComponent<SerializableObjectRoot>(out var serial) ||
                    !items.TryGetId(serial.ItemDef.GetAsset(),out weapon.Magazine)) return null;
                ammo = Capture(mag.gameObject,items);
                if (ammo == null) return null;
                weapon.MagazineSeed = ammo.Seed;
            }

            var parents = new List<GameObject> { gun.gameObject };
            var parts = new List<ExtractedItem.Mount>();
            for (int parent=0; parent<parents.Count; parent++)
            {
                var sockets = Sockets(parents[parent]);
                for (int socket=0; socket<sockets.Length; socket++)
                foreach (var a in sockets[socket].MountedAttachments)
                {
                    if (!a || parents.Contains(a.gameObject) || socket > 255 ||
                        (uint)a.AttachedMountIndex > 255 || (uint)a.AttachedAttachPointIndex > 127 ||
                        parts.Count >= 24 || !a.TryGetComponent<SerializableObjectRoot>(out var root) ||
                        !items.TryGetId(root.ItemDef.GetAsset(), out var item)) return null;
                    parents.Add(a.gameObject);
                    parts.Add(new ExtractedItem.Mount {
                        Item = item, Seed = root.InstanceSeed, Parent = (byte)parent, Socket = (byte)socket,
                        Slot = (byte)a.AttachedMountIndex, Point = (byte)a.AttachedAttachPointIndex,
                        Rail = a.AttachedRailPosition, Flipped = a.AttachedRailFlipped, Turns = a.ThreadedTurns
                    });
                }
            }
            weapon.Mounts = parts.ToArray();
            if (!CampaignStorage.Complete(gun.GetComponent<Interactable>(),parents.Count + (ammo != null ? 1 : 0))) return null;
            try { return new ExtractedItem(seed,ammo?.Rounds,weapon); }
            catch (System.ArgumentException) { return null; }
        }

        private static AttachmentMount[] Sockets(GameObject obj) =>
            obj.GetComponentsInChildren<AttachmentMount>(true)
                .Where(m => m.GetComponentInParent<SerializableObjectRoot>(true)?.gameObject == obj).ToArray();

        internal static bool RestoreWeapon(GameObject root, ExtractedItem snapshot, List<GameObject> spawned, CombatItems items)
        {
            if (!root.TryGetComponent<SelfLoadingFirearm>(out var gun) || gun.GetBarrels().Length != 1) return false;
            var weapon = snapshot.Gun;
            var chamber = gun.GetBarrel(0).chamber;
            if (chamber.Loaded()) return false;
            if (weapon.Chamber != 0)
            {
                if (!items.TryGetValue(weapon.Chamber, out var def) || !def.HasProperty<ItemRoundDef>()) return false;
                var round = new RoundData(def);
                if (!chamber.CanLoadRound(round)) return false;
                round.fired = weapon.Fired;
                // Normal insertion rejects spent rounds outside native deserialization.
                // The empty chamber and type were checked above. Restore the casing
                // through its holder so observers see the spent primer immediately.
                if (weapon.Fired) chamber.roundHolder.LoadRound(round);
                else chamber.LoadRound(round,true);
                if (!chamber.Loaded() || !ReferenceEquals(chamber.LoadedRound(),round) ||
                    round.fired != weapon.Fired) return false;
            }
            var parents = new List<GameObject> { root };
            foreach (var m in weapon.Mounts)
            {
                var sockets = Sockets(parents[m.Parent]);
                if (m.Socket >= sockets.Length || m.Slot >= sockets[m.Socket].Mounts.Length ||
                    !items.TryGetValue(m.Item,out var def) || !def.HasProperty<ItemStorableDef>()) return false;
                var obj = Items.SpawnItem(def,root.transform.position,root.transform.rotation);
                spawned.Add(obj);
                if (!obj || !obj.TryGetComponent<Attachment>(out var part) ||
                    !part.DirectAttach(sockets[m.Socket],m.Slot,m.Point,m.Rail,m.Flipped,m.Turns)) return false;
                obj.GetComponent<SerializableObjectRoot>().InstanceSeed = m.Seed;
                parents.Add(obj);
            }
            if (weapon.Magazine != 0)
            {
                var well = gun.GetMagazineWell(0);
                if (!well || !items.TryGetValue(weapon.Magazine,out var def) ||
                    !def.TryGetProperty<ItemRoundContainerDef>(out var container) || !well.CompatibleType(container.Type))
                    return false;
                var obj = Items.SpawnItem(def,root.transform.position,root.transform.rotation);
                spawned.Add(obj);
                if (!obj || !obj.TryGetComponent<Magazine>(out var mag) ||
                    !Restore(obj,new ExtractedItem(weapon.MagazineSeed,snapshot.Rounds),items) ||
                    !well.TryInsertMagazine(mag,1f,true)) return false;
                // A linear well normally locks on the next physics tick. The grid
                // deactivates the assembly immediately, so finish the native load now.
                if (!well.HasLockedMagazine &&
                    !(bool)AccessTools.Method(typeof(MagazineWell),"LockMagazine").Invoke(well,new object[] { true }))
                    return false;
            }
            var actual = CaptureWeapon(gun,snapshot.Seed,items);
            return actual != null && SameWeapon(actual,snapshot);
        }

        private static bool SameWeapon(ExtractedItem actual, ExtractedItem snapshot)
        {
            var a = new byte[ExtractedItem.Maximum];
            var b = new byte[ExtractedItem.Maximum];
            return actual.Write(a) == snapshot.Write(b) && a.SequenceEqual(b);
        }
    }
}
