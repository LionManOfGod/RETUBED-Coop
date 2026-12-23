using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.FirearmModules;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class PrivateExtraction
    {
        // The host owns the actual assembly. Only catalog IDs and bounded mount data
        // cross the network. The private preview never supplies the saved account record.
        private static ExtractedItem CaptureWeapon(FirearmBase gun, int seed, CombatItems items)
        {
            // An open bolt can hold a cartridge that belongs to no holder yet.
            if (!SharedTriggers.Supports(gun) || gun.GetMagazineWells().Length > 1 || ManualGun.InTransit(gun)) return null;
            var tubes = gun.GetInternalMagazines().Where(m => m?.Magazine).ToArray();
            if (tubes.Length > 1) return null;
            var weapon = new ExtractedItem.Weapon { Cocked = !(gun is SelfLoadingFirearm) && gun.IsCocked() };
            var chambers = Chambers(gun);
            if (chambers.Length > ExtractedItem.MaxMore+1) return null;
            weapon.More = new (uint,bool)[chambers.Length-1];
            for (int i=1; i<chambers.Length; i++)
                if (chambers[i].Loaded() && !Describe(chambers[i].LoadedRound(),items,out weapon.More[i-1])) return null;
            if (tubes.Length == 1)
            {
                if (gun is SelfLoadingFirearm auto && auto.GetBreechFromBarrelIndex(0) is var breech &&
                    (breech?.HasRound == true || breech?.ConnectedRoundCarrier?.HasRound() == true)) return null;
                var inside = tubes[0].Magazine.GetLoadedRounds();
                if (inside.Length > ExtractedItem.MaxInside) return null;
                weapon.Inside = new (uint,bool)[inside.Length];
                for (int i=0; i<inside.Length; i++) if (!Describe(inside[i],items,out weapon.Inside[i])) return null;
            }
            var chamber = chambers[0];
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

        private static Chamber[] Chambers(FirearmBase gun) =>
            gun is SelfLoadingFirearm ? new[] { gun.GetBarrel(0).chamber } : ManualGun.Chambers(gun);

        private static bool Describe(RoundData round, CombatItems items, out (uint,bool) entry)
        {
            entry = default;
            if (!round?.def || !items.TryGetId(round.def,out uint id)) return false;
            entry = (id,round.fired);
            return true;
        }

        // The empty chamber and round type are checked first. A spent case goes
        // in through the holder, because normal insertion refuses one.
        private static bool Fill(Chamber chamber, (uint Content, bool Fired) entry, CombatItems items)
        {
            if (chamber.Loaded()) return false;
            if (entry.Content == 0) return true;
            if (!items.TryGetValue(entry.Content,out var def) || !def.HasProperty<ItemRoundDef>()) return false;
            var round = new RoundData(def);
            if (!chamber.CanLoadRound(round)) return false;
            round.fired = entry.Fired;
            if (entry.Fired) chamber.roundHolder.LoadRound(round);
            else chamber.LoadRound(round,true);
            return chamber.Loaded() && ReferenceEquals(chamber.LoadedRound(),round) && round.fired == entry.Fired;
        }

        private static bool Fill(Magazine tube, (uint Content, bool Fired)[] entries, CombatItems items)
        {
            var rounds = new RoundData[entries.Length];
            int container = -1;
            float length = 0;
            for (int i=0; i<rounds.Length; i++)
            {
                if (!items.TryGetValue(entries[i].Content,out var def) || !def.TryGetProperty<ItemRoundDef>(out var ammo) ||
                    !tube.TryGetCompatibleRoundContainer(ammo.ParentType,out int index) || container >= 0 && container != index) return false;
                container = index;
                rounds[i] = new RoundData(def) { fired = entries[i].Fired };
                length += rounds[i].GetLength();
            }
            if (rounds.Length > 0)
            {
                var spec = tube.RoundContainers[container];
                if (spec.UseLengthBasedCapacity ? length > spec.CapacityLength : rounds.Length > spec.Capacity) return false;
            }
            tube.RoundHolder.SetRounds(rounds);
            return true;
        }

        private static AttachmentMount[] Sockets(GameObject obj) =>
            obj.GetComponentsInChildren<AttachmentMount>(true)
                .Where(m => m.GetComponentInParent<SerializableObjectRoot>(true)?.gameObject == obj).ToArray();

        internal static bool RestoreWeapon(GameObject root, ExtractedItem snapshot, List<GameObject> spawned, CombatItems items)
        {
            if (!root.TryGetComponent<FirearmBase>(out var gun) || !SharedTriggers.Supports(gun)) return false;
            var weapon = snapshot.Gun;
            var chambers = Chambers(gun);
            if (chambers.Length != weapon.More.Length+1 || !Fill(chambers[0],(weapon.Chamber,weapon.Fired),items)) return false;
            for (int i=1; i<chambers.Length; i++) if (!Fill(chambers[i],weapon.More[i-1],items)) return false;
            var tubes = gun.GetInternalMagazines().Where(m => m?.Magazine).ToArray();
            if (tubes.Length > 1 || tubes.Length == 0 && weapon.Inside.Length != 0 ||
                tubes.Length == 1 && !Fill(tubes[0].Magazine,weapon.Inside,items)) return false;
            if (weapon.Cocked) gun.SetHammerCocked(true);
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
