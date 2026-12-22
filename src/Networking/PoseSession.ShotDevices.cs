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
        internal bool AwaitingShotDevices(ShotRequest shot, bool waiting,
            System.Func<ShotRequest,ExtractedItem.Mount,bool?> directMuzzle = null)
        {
            bool bare = shot.Modifiers[0] == 0;
            if (bare && directMuzzle == null) return waiting;
            if (!tracks.TryGetValue(shot.Player,out var track) ||
                !looks.TryGetValue(shot.Player,out var look) || !track.HasCurrentOutfit(look) ||
                !personalGear.TryGetValue(shot.Player,out var slots)) return waiting;
            if (track.PredatesResume(look.EquipmentStamp)) return waiting;
            int age = unchecked((int)(shot.TimeMilliseconds - look.EquipmentStamp));
            if (age > 150 || age < (waiting ? -250 : 0)) return waiting;
            // A weapon can cross hands between equipment samples. Follow the
            // token across both slots, never a second gun of the same model.
            PersonalItem item = default;
            for (int i = Appearance.Capacity; i < Appearance.Capacity + 2; ++i)
            {
                var candidate = slots[i];
                if (candidate.Token != shot.Token || candidate.Sequence != look.Sequence[0] ||
                    candidate.Stamp != look.EquipmentStamp || candidate.Snapshot == null) continue;
                // Two current hands claiming one token need a clean sample.
                if (item.Snapshot != null) return true;
                item = candidate;
            }
            if (item.Content != shot.Weapon || item.Snapshot?.Gun == null) return waiting;
            var mounts = item.Snapshot.Gun.Mounts;
            if (!bare) return !ContainsDeviceChain(mounts,shot.Modifiers);
            // A bare claim contradicts a known device on this barrel. A
            // missing catalog entry cannot prove a detach once we are waiting.
            foreach (var part in mounts)
            {
                if (part.Parent != 0) continue;
                bool? device = directMuzzle(shot,part);
                if (device ?? waiting) return true;
            }
            return false;
        }
    }
}
