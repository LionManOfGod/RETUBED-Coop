using System;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed class HeldGunView : IDisposable
    {
        private uint id;
        private ObjectHandle<GameObject> handle;
        private Transform root;
        public Transform RootFor(uint item) => id == item ? root : null;

        public static FirearmBase Held(InteractionHand hand) =>
            hand.IsHoldingSomething && hand.HoldingInteractable
                ? hand.HoldingInteractable.GetComponentInChildren<FirearmBase>() : null;

        public static HeldGun Capture(CombatItems items, FirearmBase gun, TrackedPose head, uint token = 0)
        {
            if (!gun || !gun.itemDef || !items.TryGetId(gun.itemDef, out uint item)) return default;
            var barrels = gun.GetBarrels();
            if (barrels.Length == 0 || !barrels[0].MuzzleTransform) return default;
            var state = new HeldGun(item, PresencePlugin.Capture(gun.transform),
                PresencePlugin.Capture(barrels[0].MuzzleTransform), token);
            return state.ValidFor(head) ? state : default;
        }

        public ArmedComp.FirearmAim Render(CombatItems items, HeldGun state, float blend)
        {
            if (id != state.Item)
            {
                Dispose();
                id = state.Item;
                if (id != 0 && items.TryGetValue(id, out var item) && item.HasProperty<ItemFirearmDef>())
                {
                    handle = item.Prefab.GetHandle();
                    var gun = handle.Object.GetComponentInChildren<FirearmBase>(true);
                    if (gun)
                    {
                        root = new GameObject("Remote " + item.name).transform;
                        int count = EnemyView.AddRigidMeshes(gun.transform, root);
                        if (count == 0)
                        {
                            UnityEngine.Object.Destroy(root.gameObject);
                            root = null;
                        }
                        else Debug.Log($"[Coop] Remote firearm {item.name}, meshes={count}");
                        blend = 1;
                    }
                }
            }
            if (!root) return default;
            PresencePlugin.Move(root, state.Root, blend);
            var m = state.Muzzle;
            return new ArmedComp.FirearmAim
            {
                present = true,
                position = new Vector3(m.X, m.Y, m.Z),
                direction = new Quaternion(m.Qx, m.Qy, m.Qz, m.Qw).normalized * Vector3.forward
            };
        }

        public void Dispose()
        {
            if (root) UnityEngine.Object.Destroy(root.gameObject);
            root = null;
            handle?.Release();
            handle = null;
            id = 0;
        }
    }
}
