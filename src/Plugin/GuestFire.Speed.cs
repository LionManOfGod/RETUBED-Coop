using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Ballistics.Content;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class PrivateExtraction
    {
        // Use exactly the same socket ordering as the private weapon snapshot.
        internal static int MuzzleSocketIndex(GameObject root,AttachmentMount mount) =>
            Array.IndexOf(Sockets(root),mount);
    }

    internal sealed partial class GuestFire
    {
        private readonly uint[] devices = new uint[ShotModifiers.MaxDevices];

        private bool ReadDevices(MuzzleDevice[] mounted, float roll, out ShotModifiers result)
        {
            result = default;
            if (mounted.Length > devices.Length) return false;
            Array.Clear(devices, 0, devices.Length);
            for (int i = 0; i < mounted.Length; i++)
                if (!mounted[i] || !mounted[i].TryGetComponent<SerializableObjectRoot>(out var root) ||
                    !items.TryGetId(root.ItemDef.GetAsset(), out devices[i])) return false;
            result = new ShotModifiers(roll, devices[0], devices[1], devices[2], devices[3]);
            return true;
        }

        // Cache only the data needed by subsequent shots, never live guest objects.
        private sealed class Profile
        {
            internal float Length;
            internal int MuzzleSocket = -1;
            internal readonly HashSet<RoundTypeDef> Rounds = new HashSet<RoundTypeDef>();
            internal MuzzleDeviceProperties Properties;
            internal readonly HashSet<MountTypeDef> Accepts = new HashSet<MountTypeDef>();
            internal readonly HashSet<MountTypeDef> Fits = new HashSet<MountTypeDef>();

            internal void AddMount(AttachmentMount mount)
            {
                if (mount)
                    foreach (var socket in mount.Mounts)
                        if (socket.MountType) Accepts.Add(socket.MountType);
            }
        }

        private readonly Dictionary<ulong, Profile> weapons = new Dictionary<ulong, Profile>();
        private readonly Dictionary<ulong, Profile> accessories = new Dictionary<ulong, Profile>();

        private Profile Resolve(uint id, bool gun, byte index = 0)
        {
            ulong key = ((ulong)id << 8) | index;
            var cache = gun ? weapons : accessories;
            if (cache.TryGetValue(key, out var known)) return known;
            if (!items.TryGetValue(id, out var def) || (!gun && !def.HasProperty<ItemStorableDef>())) return null;
            ObjectHandle<GameObject> handle = null;
            try
            {
                handle = def.Prefab.GetHandle();
                var profile = new Profile();
                if (gun)
                {
                    var barrels = handle.Object.GetComponentInChildren<FirearmBase>(true)?.GetBarrels();
                    if (barrels == null || index >= barrels.Length) return cache[key] = null;
                    var barrel = barrels[index];
                    foreach (var type in barrel.chamber.compatibleRoundTypes)
                        if (type.TryGetAsset(out var asset) && asset) profile.Rounds.Add(asset);
                    profile.Length = barrel.Length();
                    profile.AddMount(barrel.muzzleAttachmentMount);
                    if (barrels.Length == 1 && barrel.muzzleAttachmentMount &&
                        handle.Object.TryGetComponent<SelfLoadingFirearm>(out _))
                        profile.MuzzleSocket = PrivateExtraction.MuzzleSocketIndex(handle.Object,barrel.muzzleAttachmentMount);
                    if (barrel.hasDefaultMuzzle) profile.Properties = barrel.defaultMuzzle;
                }
                else
                {
                    if (!handle.Object.TryGetComponent<MuzzleDevice>(out var device) ||
                        !handle.Object.TryGetComponent<Attachment>(out var part)) return cache[key] = null;
                    profile.Properties = device.MuzzleProperties;
                    foreach (var point in part.AttachPoints)
                        foreach (var type in point.CompatibleMounts)
                            if (type.TryGetAsset(out var asset) && asset) profile.Fits.Add(asset);
                    foreach (var mount in part.SubMounts) profile.AddMount(mount);
                }
                return cache[key] = profile;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Coop] Cannot resolve firing data for {def.name}: {e.Message}");
                return cache[key] = null;
            }
            finally { handle?.Release(); }
        }

        private bool? IsDirectMuzzle(ShotRequest shot,ExtractedItem.Mount part)
        {
            var barrel = Resolve(shot.Weapon,true,shot.Barrel);
            if (barrel == null || barrel.MuzzleSocket < 0) return null;
            if (part.Socket != barrel.MuzzleSocket) return false;
            // Resolve only recognizes an Attachment with a native MuzzleDevice.
            // A sight or support on a different socket never enters this path.
            var device = Resolve(part.Item,false);
            if (device == null) return null;
            return barrel.Accepts.Overlaps(device.Fits);
        }

        private float Speed(ShotRequest shot, ItemRoundDef round)
        {
            var profile = Resolve(shot.Weapon, true, shot.Barrel);
            if (profile == null || !profile.Rounds.Contains(round.ParentType) || !(profile.Length > 0 && profile.Length < float.MaxValue)) return 0;
            var mods = shot.Modifiers;
            var curve = round.VelMultCurve == null ? null : round.VelMultCurve.VelMultCurve;
            float length = profile.Length;
            float baseline = round.BaseProjectileVelocity * (curve?.Evaluate(length) ?? 1f) *
                (1f + round.VelocityVariance * (mods.Roll * 2f - 1f));
            float speed = baseline, factor = 1f;
            for (int i = -1; i < ShotModifiers.MaxDevices; i++)
            {
                if (i >= 0)
                {
                    if (mods[i] == 0) break;
                    var next = Resolve(mods[i], false);
                    if (next == null || !profile.Accepts.Overlaps(next.Fits)) return 0;
                    profile = next;
                }
                var p = profile.Properties;
                if (p == null || (i < 0 && mods[0] != 0 && p.propertiesOverridenBySubmount)) continue;
                // FirearmBase.Fire attenuates only subsequent barrel extensions.
                if (curve != null && p.barrelLengthAddMuzzleVelocity > 0)
                {
                    length += p.barrelLengthAddMuzzleVelocity;
                    float extended = round.BaseProjectileVelocity * curve.Evaluate(length);
                    speed += factor * (extended - baseline);
                    baseline = extended;
                }
                if (p.acceleratorMomentum > 0 && round.ProjectileDef.Shape.MassKg > 0)
                    speed += p.acceleratorMomentum / round.ProjectileDef.Shape.MassKg;
                factor *= p.velocityFactorPastThisMuzzle;
            }
            return speed;
        }
    }
}
