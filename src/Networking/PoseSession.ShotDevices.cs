namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Barrel.RecursiveSearchMuzzles follows one branch from the barrel.
        // Serialized mounts number the gun zero and each child by index + 1.
        internal static bool ContainsDeviceChain(ExtractedItem.Mount[] mounts, ShotModifiers devices)
        {
            bool Find(int parent, int depth)
            {
                if (depth == ShotModifiers.MaxDevices || devices[depth] == 0) return true;
                for (int i = parent; i < mounts.Length; ++i)
                    if (mounts[i].Parent == parent && mounts[i].Item == devices[depth] &&
                        Find(i + 1, depth + 1)) return true;
                return false;
            }
            return Find(0, 0);
        }

        // Called after OwnsShot. Equipment samples are about 100 ms apart.
        // A device can be fitted after the last sample, or detached before a
        // delayed shot arrives. Only a fresh pre-shot contradiction starts a
        // wait. Once waiting, require actual evidence before the shot expires.
        internal bool AwaitingShotDevices(ShotRequest shot, bool waiting)
        {
            if (shot.Modifiers[0] == 0) return false;
            if (!tracks.TryGetValue(shot.Player,out var track) ||
                !looks.TryGetValue(shot.Player,out var look) || !track.HasCurrentOutfit(look) ||
                !personalGear.TryGetValue(shot.Player,out var slots)) return waiting;
            var frame = track.Latest;
            int side = frame.LeftGun.Token == shot.Token ? 0 : 1;
            var item = slots[Appearance.Capacity + side];
            if (item.Token != shot.Token || item.Content != shot.Weapon || item.Snapshot?.Gun == null ||
                item.Sequence != look.Sequence[0] || item.Stamp != look.EquipmentStamp ||
                track.PredatesResume(item.Stamp)) return waiting;
            int age = unchecked((int)(shot.TimeMilliseconds - item.Stamp));
            if (age > 150 || age < (waiting ? -250 : 0)) return waiting;
            return !ContainsDeviceChain(item.Snapshot.Gun.Mounts,shot.Modifiers);
        }
    }
}
