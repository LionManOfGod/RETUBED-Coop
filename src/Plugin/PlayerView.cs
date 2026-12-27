using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;
using Hand = Footlong.Input.XRHand;

namespace RetubedCoop
{
    // Reuse the mirror's render assets, never its local-player scripts or physical joints.
    internal sealed partial class PlayerView : IDisposable
    {
        private static Mesh bodyMesh;
        private static Material[] bodyMaterials;
        private static readonly Pose[] bind = new Pose[4];
        private readonly Transform root = new GameObject("Remote player").transform;
        private readonly Transform[] markers, bones = new Transform[4];
        private readonly CombatItems items;
        private readonly SosigSkeleton skeleton;
        private readonly MaterialPropertyBlock matrices = new MaterialPropertyBlock();
        private readonly List<Renderer> skins = new List<Renderer>();
        private readonly Part[] parts = new Part[FirstHeld + 2];
        private readonly Transform[][] fingers = new Transform[2][];
        private uint last;
        private uint lastRemoved;
        private readonly uint?[] droppedHand = new uint?[2];
        public bool HasBody { get; }
        public bool Dressed => HasBody && skins.Count > 1 && fingers.All(f => f != null);
        private bool built;
        private sealed class Part
        {
            public uint Id;
            public Transform Mount;
            public readonly List<GameObject> Visuals = new List<GameObject>();
            // Without the pouch marks.
            public readonly List<Renderer> Gear = new List<Renderer>();
            public readonly List<Object> Made = new List<Object>();
            public ObjectHandle<GameObject> Asset, Pouches;
            public int PouchCount;
            public readonly Stowed.View Shown = new Stowed.View();
            public readonly List<(Renderer Copy, ItemWearableDef.Slot Slot)> Occlusion =
                new List<(Renderer, ItemWearableDef.Slot)>();
        }

        // Native Subscribe reads the viewer's inventory. Evaluate the same rules on the sender's slots.
        private static readonly System.Reflection.FieldInfo CoveredRenderer =
            AccessTools.Field(typeof(PlayerWearableOccludable), "renderer");
        private static readonly System.Reflection.FieldInfo CoveringSlot =
            AccessTools.Field(typeof(PlayerWearableOccludable), "occludingSlot");

        private static void BindOcclusion(Part part, Transform template, Dictionary<Renderer, Renderer> copies)
        {
            foreach (var rule in template.GetComponentsInChildren<PlayerWearableOccludable>(true))
            {
                var source = (Renderer)CoveredRenderer.GetValue(rule);
                if (source && copies.TryGetValue(source, out var copy))
                    part.Occlusion.Add((copy, (ItemWearableDef.Slot)CoveringSlot.GetValue(rule)));
            }
        }

        private static bool Occupied(Appearance state, ItemWearableDef.Slot slot)
        {
            switch (slot)
            {
                case ItemWearableDef.Slot.Gloves: return state.Worn[7] != 0 || state.Worn[8] != 0;
                case ItemWearableDef.Slot.Outfit: return state.Worn[6] != 0;
                default: return (uint)slot < 6 && state.Worn[(int)slot] != 0;
            }
        }

        internal string TrialSkins() => string.Join(" ", bones.Select(b => b.position.ToString("F3"))) + " " + string.Join("; ", skins.Select(r => $"{r.name} on={r.enabled} {r.bounds.min:F2}..{r.bounds.max:F2} mesh={r.GetComponent<MeshFilter>().sharedMesh.bounds}"));
        internal static bool BodyKnown => bodyMesh && bodyMaterials[0];
        internal bool Alive => root;
        public static void CacheMirror()
        {
            if (bodyMesh && bodyMaterials[0]) return;
            foreach (var mirror in Resources.FindObjectsOfTypeAll<PlayerMirrorBody>())
            {
                var skin = mirror.GetComponentsInChildren<SosigSkinner>(true).FirstOrDefault(s => s.Mesh);
                if (!skin || !mirror.skeleton) continue;
                bodyMesh = skin.Mesh.GetMesh(false, false, false);
                bodyMaterials = skin.GetComponent<MeshRenderer>().sharedMaterials;
                for (int i=0; i<4; i++)
                    bind[i] = ((SosigSkeleton.Bone)AccessTools.Field(typeof(SosigSkeleton), "bone"+i)
                        .GetValue(mirror.skeleton)).bindPose;
                return;
            }
        }

        private static Transform Child(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        public PlayerView(CombatItems items, Transform[] markers)
        {
            this.items = items;
            this.markers = markers;
            root.gameObject.SetActive(false);
            skeleton = root.gameObject.AddComponent<SosigSkeleton>();
            for (int i=0; i<4; i++)
            {
                bones[i] = Child(root, "Body "+i);
                AccessTools.Field(typeof(SosigSkeleton), "bone"+i).SetValue(skeleton,
                    new SosigSkeleton.Bone { transform = bones[i], bindPose = bind[i] });
            }
            if (bodyMesh)
            {
                HasBody = true;
                Skin(bodyMesh, bodyMaterials, "Mirror body");
                markers[0].GetChild(0).GetComponent<Renderer>().enabled = false;
            }
            root.gameObject.SetActive(true);
        }

        private GameObject Skin(Mesh mesh, Material[] materials, string label)
        {
            var t = Child(root, label);
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = t.gameObject.AddComponent<MeshRenderer>();
            r.sharedMaterials = materials;
            skins.Add(r);
            return t.gameObject;
        }

        private void Remove(int i)
        {
            var part = parts[i];
            if (part == null) return;
            part.Shown.Clear();
            foreach (var obj in part.Visuals)
            {
                if (!obj) continue;
                if (obj.TryGetComponent<Renderer>(out var r)) skins.Remove(r);
                Object.Destroy(obj);
            }
            foreach (var thing in part.Made) if (thing) Object.Destroy(thing);
            part.Asset?.Release();
            part.Pouches?.Release();
            parts[i] = null;
        }

        private bool Changed(Appearance state) =>
            !built || last != state.Sequence[0] || lastRemoved != state.RemovedGear;

        private List<GameObject> retiredVisuals;
        private int retiredFrame;

        internal void SyncParkedWear(Appearance look,HeldGunView[] hands)
        {
            if (retiredVisuals != null && retiredFrame != Time.frameCount)
            {
                if (retiredVisuals.Any(obj => obj)) throw new InvalidOperationException("Dropped avatar objects survived destruction.");
                Debug.Log($"[Look] PASS destroyed {retiredVisuals.Count} dropped avatar objects.");
                retiredVisuals = null;
            }
            if (!built || !Changed(look)) return;
            bool verify = look.RemovedGear != 0 && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REJOIN") == "write" &&
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_VERIFY_DROPS") == "1";
            if (verify)
            {
                retiredFrame = Time.frameCount;
                retiredVisuals = new List<GameObject>();
                CheckDropParts(look,true);
                if (retiredVisuals.Count == 0) throw new InvalidOperationException("Expected visible gear before transfer.");
            }
            uint removed = look.RemovedGear >> Appearance.PhysicalSlots;
            for (int side=0; side<2; side++)
                if ((removed & (1u << (Appearance.Capacity+side))) != 0) hands?[side].Dispose();
            // The final outfit can arrive after the avatar stops moving.
            // Rebuild its clothing and mounts against the frozen skeleton.
            SyncAppearance(look,1f,hands);
            if (verify)
            {
                CheckDropParts(look,false);
                // Same data the live pass can see before the next outfit arrives.
                SyncAppearance(look,1f,hands);
                CheckDropParts(look,false);
                Debug.Log($"[Look] PASS no dropped gear after two appearance passes mask={look.RemovedGear:X8}.");
            }
        }

        private void CheckDropParts(Appearance state,bool before)
        {
            void Check(int index,bool wearable = false)
            {
                var part = parts[index];
                if (before)
                {
                    if (part != null) retiredVisuals.AddRange(part.Visuals.Where(obj => obj));
                    return;
                }
                if (part != null && (!wearable || part.Id != 0 || part.Visuals.Count != 0 || part.Mount))
                    throw new InvalidOperationException($"Transferred gear reappeared at visual slot {index}.");
            }
            for (int i=0; i<Appearance.PhysicalSlots; i++)
                if ((state.RemovedGear & (1u << i)) != 0) Check(i,true);
            uint removed = state.RemovedGear >> Appearance.PhysicalSlots;
            for (int i=0; i<Appearance.Capacity; i++)
                if ((removed & (1u << i)) != 0) Check(Appearance.Slots+i);
            for (int side=0; side<2; side++)
                if ((removed & (1u << (Appearance.Capacity+side))) != 0) Check(FirstHeld+side);
            for (int i=0; i<state.FittingCount; i++)
                if ((removed & (1u << (int)state.Fittings[i].Parent)) != 0) Check(FirstFitting+i);
        }

        private void Put(int i, uint id)
        {
            Remove(i);
            var part = parts[i] = new Part { Id = id };
            if (i >= 7)
            {
                Glove(i-7, part);
                return;
            }
            if (id == 0 || !items.TryGetValue(id, out var item) || !item.HasProperty<ItemWearableDef>()) return;
            var def = item.GetProperty<ItemWearableDef>();
            part.Asset = def.sosigWornPrefab != null ? def.sosigWornPrefab.GetHandle() : item.Prefab.GetHandle();
            var prefab = part.Asset.Object;
            var copies = new Dictionary<Renderer, Renderer>();
            foreach (var s in prefab.GetComponentsInChildren<SosigSkinner>(true))
            {
                if (!s.Mesh) continue;
                var source = s.GetComponent<MeshRenderer>();
                var skin = Skin(s.Mesh.GetMesh(false,false,false), source.sharedMaterials, item.name);
                copies[source] = skin.GetComponent<Renderer>();
                part.Visuals.Add(skin);
            }
            var wearable = prefab.GetComponent<SosigWearable>();
            if (wearable && wearable.hardAttaches != null)
                foreach (var a in wearable.hardAttaches)
                {
                    if (!a.attachObject || (uint)a.link >= 4) continue;
                    var t = Child(bones[(int)a.link], item.name);
                    part.Visuals.Add(t.gameObject);
                    EnemyView.AddRigidMeshes(a.attachObject.transform, t, copies: copies);
                }
            BindOcclusion(part, prefab.transform, copies);
            if (i >= 2 && i <= 4 && part.Visuals.Count == 0)
            {
                if (def.wornPrefab != null)
                {
                    part.Asset.Release();
                    part.Asset = def.wornPrefab.GetHandle();
                }
                part.Mount = Child(root, item.name);
                part.Visuals.Add(part.Mount.gameObject);
                int count = EnemyView.AddRigidMeshes(part.Asset.Object.transform, part.Mount, true, copies);
                BindOcclusion(part, part.Asset.Object.transform, copies);
                Debug.Log($"[Look] Mounted {item.name} mesh count={count}");
            }
            foreach (var visual in part.Visuals) part.Gear.AddRange(visual.GetComponentsInChildren<Renderer>(true));
            if (i >= 2 && i <= 4) Pouches(part, item, def);
            Debug.Log($"[Look] Worn {item.name} parts={part.Visuals.Count} pouches={part.PouchCount}");
        }

        // The game marks each holster and pouch on a player's own gear. The same
        // marks, at the same places, show what the other player wears.
        private void Pouches(Part part, ItemDef item, ItemWearableDef def)
        {
            part.Pouches = def.wornPrefab != null ? def.wornPrefab.GetHandle() : item.Prefab.GetHandle();
            var template = part.Pouches.Object;
            if (!template) return;
            foreach (var pocket in template.GetComponentsInChildren<Pocket>(true))
            {
                var mark = (Renderer)EnemyView.PocketIndicator.GetValue(pocket);
                if (!mark || !mark.enabled || !mark.TryGetComponent<MeshFilter>(out var mesh) || !mesh.sharedMesh) continue;
                if (!part.Mount)
                {
                    part.Mount = Child(root, item.name);
                    part.Visuals.Add(part.Mount.gameObject);
                }
                var copy = Child(part.Mount, pocket.name);
                var place = template.transform.worldToLocalMatrix * mark.transform.localToWorldMatrix;
                copy.localPosition = place.GetColumn(3);
                copy.localRotation = place.rotation;
                copy.localScale = place.lossyScale;
                copy.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
                copy.gameObject.AddComponent<MeshRenderer>().sharedMaterials = mark.sharedMaterials;
                part.PouchCount++;
            }
        }

        private void Pocket(int index, Appearance state, float blend)
        {
            int i = index + Appearance.Slots;
            if (index >= state.VisibleCount) { Remove(i); return; }
            uint id = state.Items[index];
            if (parts[i]?.Id != id)
            {
                Remove(i);
                if (!items.TryGetValue(id, out var item) || !item.HasProperty<ItemStorableDef>()) return;
                var part = parts[i] = new Part { Id = id, Asset = item.Prefab.GetHandle() };
                var proxy = ProxyRendererCreator.Create(part.Asset.Object, null, false, true);
                proxy.transform.SetParent(root, false);
                part.Visuals.Add(proxy);
                blend = 1;
                Debug.Log("[Look] Holstered " + item.name);
            }
            var t = parts[i].Visuals[0].transform;
            int side = state.StackSide(index);
            var parent = side < 0 ? root : markers[side+1];
            if (t.parent != parent) { t.SetParent(parent,false); blend = 1; }
            t.localScale = Vector3.one * state.Scale[index];
            Local(t, state.Mounts[index], blend);
            var made = parts[i].Asset.Object;
            if (Id == 0 || !made || !made.TryGetComponent<Storable>(out var stored)) return;
            var origin = stored.PocketOrigin;
            var place = made.transform;
            parts[i].Shown.Show(Stowed.Of(Id, (uint)index, Stowed.Pocket, 0, id), items, t, made,
                new Pose(Quaternion.Inverse(place.rotation) * (origin.WorldPosition(place) - place.position), Quaternion.Inverse(place.rotation) * origin.WorldRotation(place)));
        }

        private const int FirstHeld = FirstFitting + Appearance.MaxFittings;
        public bool HasLooseMagazine => parts[FirstHeld]?.Mount &&
            parts[FirstHeld].Mount.childCount > 0 && IsMagazine(parts[FirstHeld].Asset.Object);
        // Two taped together, or five on a wheel, are one thing with a magazine on each part.
        private static bool IsMagazine(GameObject thing) => thing.GetComponent<Magazine>() || thing.GetComponent<CompoundMagazine>();

        internal ulong Owner;
        internal ulong Id; // Also in the Hub.
        private readonly HeldSolid[] solids = new HeldSolid[2];
        private readonly HeldRounds[] rounds = { new HeldRounds(), new HeldRounds() };
        private void PersonalItem(int side, Appearance state, float blend)
        {
            int index = FirstHeld + side;
            uint id = (side == 0 ? state.LeftStack : state.RightStack) > 0 ? 0 : state.HeldItems[side];
            if (id == 0) { rounds[side].Clear(); HeldSolid.Drop(ref solids[side]); Remove(index); return; }
            if (parts[index]?.Id != id)
            {
                HeldSolid.Drop(ref solids[side]);
                Remove(index);
                if (!items.TryGetValue(id, out var item) || !item.HasProperty<ItemStorableDef>() ||
                    item.HasProperty<ItemFirearmDef>()) return;
                var part = parts[index] = new Part { Id = id, Asset = item.Prefab.GetHandle() };
                part.Mount = Child(markers[side+1], item.name);
                part.Visuals.Add(part.Mount.gameObject);
                EnemyView.AddRigidMeshes(part.Asset.Object.transform, part.Mount, true);
                blend = 1;
            }
            Local(parts[index].Mount, state.HeldOffsets[side], blend);
            rounds[side].Show(items, Owner, side == 0 ? Side.Left : Side.Right, id, parts[index].Mount);
            if (Owner != 0 && !solids[side]) solids[side] = HeldSolid.Add(parts[index].Mount, parts[index].Asset.Object.transform, Owner, side == 0 ? Side.Left : Side.Right);
        }

        private void Glove(int side, Part part)
        {
            var which = side == 0 ? Hand.Left : Hand.Right;
            var parent = markers[side+1];
            fingers[side] = null;
            parent.GetChild(0).GetComponent<Renderer>().enabled = true;
            Gloves glove = null;
            if (items.TryGetValue(part.Id, out var item) && item.HasProperty<ItemWearableDef>())
            {
                var def = item.GetProperty<ItemWearableDef>();
                if (def.gloveWornPrefab != null)
                {
                    part.Asset = def.gloveWornPrefab.GetHandle();
                    glove = part.Asset.Object.GetComponent<Gloves>();
                }
            }
            if (!glove)
            {
                var sw = Singleton<Player>.I.GetComponentInChildren<GloveSwitcher>(true);
                if (sw) glove = (Gloves)AccessTools.Field(typeof(GloveSwitcher),"defaultGloves").GetValue(sw);
            }
            if (!glove) return;
            var hand = Child(parent, "Remote " + which);
            part.Visuals.Add(hand.gameObject);
            fingers[side] = CopyGlove(glove, which, hand);
            if (fingers[side] == null) return;
            parent.GetChild(0).GetComponent<Renderer>().enabled = false;
            Debug.Log($"[Look] Glove {which} {glove.name} bones={fingers[side].Length}");
        }

        internal static Transform[] CopyGlove(Gloves glove, Hand which, Transform hand)
        {
            var source = glove.GetRoot(which).transform;
            var map = new Dictionary<Transform,Transform> { [source] = hand };
            foreach (var original in source.GetComponentsInChildren<Transform>(true))
            {
                if (original == source) continue;
                var t = map[original] = Child(map[original.parent], original.name);
                t.SetLocalPositionAndRotation(original.localPosition, original.localRotation);
                t.localScale = original.localScale;
            }
            foreach (var r in source.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!r.sharedMesh || r.bones.Any(b => !b || !map.ContainsKey(b))) continue;
                var clone = map[r.transform].gameObject.AddComponent<SkinnedMeshRenderer>();
                clone.sharedMesh = r.sharedMesh;
                clone.sharedMaterials = r.sharedMaterials;
                clone.bones = r.bones.Select(b => map[b]).ToArray();
                clone.rootBone = r.rootBone && map.ContainsKey(r.rootBone) ? map[r.rootBone] : hand;
                clone.updateWhenOffscreen = true;
            }
            if (!hand.GetComponentInChildren<SkinnedMeshRenderer>(true) && EnemyView.AddRigidMeshes(source, hand) == 0) return null;
            return glove.GetBones(which).Select(b => b && b != source && map.TryGetValue(b,out var copy) ? copy : null).ToArray();
        }

        internal bool EmptyHand(int side, PoseFrame frame, Appearance look, out Transform[] joints)
        {
            joints = fingers[side];
            return joints != null && look.Seen[side+1] && look.HeldItems[side] == 0 && (side == 0 ? look.LeftStack : look.RightStack) == 0 &&
                (side == 0 ? frame.LeftGrip.Id : frame.RightGrip.Id) == 0 && (side == 0 ? frame.LeftGun.Item : frame.RightGun.Item) == 0;
        }

        private RemoteTarget handTarget;
        internal void AlignHands(RemoteTarget target, PoseFrame frame, Appearance look, Side support)
        {
            handTarget = target;
            AlignHand(target.LeftBox, 0, frame.LeftGrip.Id != 0 || frame.LeftGun.Item != 0 || support == Side.Left, look);
            AlignHand(target.RightBox, 1, frame.RightGrip.Id != 0 || frame.RightGun.Item != 0 || support == Side.Right, look);
        }

        private void AlignHand(RemoteHitbox box, int side, bool gripping, Appearance look)
        {
            var joints = fingers[side];
            var anchor = markers[side+1];
            var center = anchor.position;
            bool stacked = (side == 0 ? look.LeftStack : look.RightStack) > 0;
            if ((gripping || stacked || look.HeldItems[side] != 0) && look.Seen[side+1] &&
                joints != null && joints.Length >= 2 && joints[0] && joints[1])
            {
                // HandPose.GetPalmPosition offsets bone zero in wrist space.
                var palm = joints[0].position + joints[0].rotation * new Vector3(0, -.024f, .0191f);
                if ((palm-center).sqrMagnitude <= .09f) center = palm;
            }
            box.transform.position = center;
        }

        private bool checkedStacks;
        internal void CheckRemoteStacks(Appearance state,int stage,SharedItems shared,ulong owner,bool guest)
        {
            if (checkedStacks) return;
            if (guest)
            {
                if (!shared.HasTravelStackViews(owner)) return;
                if (state.LeftStack != 0 || state.RightStack != 0)
                    throw new System.InvalidOperationException("Duplicate public hand stacks.");
                checkedStacks = true;
                Debug.Log($"[TravelHand] PASS remote meshes on both hands stage={stage}");
                return;
            }
            if (state.LeftStack != 2 || state.RightStack != 2) return;
            for (int i=state.VisibleCount-4; i<state.VisibleCount; i++)
            {
                int side = state.StackSide(i);
                var part = parts[Appearance.Slots+i];
                if (part == null || part.Id != state.Items[i] || part.Visuals.Count != 1 ||
                    part.Visuals[0].transform.parent != markers[side+1] ||
                    !part.Visuals[0].GetComponentInChildren<Renderer>(true) || parts[FirstHeld+side] != null)
                    throw new System.InvalidOperationException("Incorrect remote stack visuals.");
            }
            checkedStacks = true;
            Debug.Log($"[TravelHand] PASS remote meshes on both hands stage={stage}");
        }

        internal bool TrialWrist(int side, GrabPoint point)
        {
            var joints = fingers[side];
            if (!point || !point.mainPose || joints == null || !joints[1]) return false;
            var pose = point.mainPose.GetHandPose(side == 0 ? Hand.Left : Hand.Right);
            var box = side == 0 ? handTarget.LeftBox : handTarget.RightBox;
            return Vector3.Distance(box.transform.position,point.transform.TransformPoint(pose.GetPalmPosition())) < .025f &&
                Vector3.Distance(joints[1].position,point.transform.TransformPoint(pose.bonePositions[1])) < .015f &&
                Quaternion.Angle(joints[1].rotation,point.transform.rotation*pose.boneRotations[1]) < 4;
        }

        internal bool TrialFingers(int side, Appearance look)
        {
            var joints = fingers[side];
            if (joints == null || joints.Length != HandPose.boneCount) return false;
            for (int i = 2; i < joints.Length; i++)
            {
                var q = look.Hands[side][i+1];
                if (!joints[i] || Quaternion.Angle(joints[i].localRotation,
                    new Quaternion(q.Qx,q.Qy,q.Qz,q.Qw)) > 4) return false;
            }
            return true;
        }

        internal void CaptureGrip(Transform gun, string file = "grip.png", Attachment attachment = null)
        {
            var renderers = markers[2].GetComponentsInChildren<Renderer>()
                .Concat(file != "grip.png" ? markers[1].GetComponentsInChildren<Renderer>() : System.Array.Empty<Renderer>())
                .Concat(gun.GetComponentsInChildren<Renderer>())
                .Concat(attachment ? attachment.GetComponentsInChildren<Renderer>() : System.Array.Empty<Renderer>())
                .Distinct().ToArray();
            var layers = renderers.Select(r => r.gameObject.layer).ToArray();
            try
            {
                foreach (var r in renderers) r.gameObject.layer = 30;
                var cameraOffset = file == "rifle.png" || file == "magwell.png" || file == "vertical.png" || file == "reinstalled.png"
                    ? gun.right*.9f + gun.up*.16f + gun.forward*.19f
                    : gun.right*.39f + gun.up*.11f + gun.forward*.13f;
                StashPanel.Capture(gun.position + cameraOffset,
                    gun, file, 1 << 30);
            }
            finally
            {
                for (int i=0; i<renderers.Length; i++)
                    if (renderers[i]) renderers[i].gameObject.layer = layers[i];
            }
        }

        private const int FirstFitting = Appearance.Slots + Appearance.Capacity;
        private bool TrialParts(Appearance state, Transform root)
        {
            if (!root || state.FittingCount != 2) return false;
            for (int i=0; i<2; i++)
            {
                var part = parts[FirstFitting+i];
                if (part == null || part.Mount != root || part.Visuals.Count != 1 ||
                    !part.Visuals[0].GetComponentInChildren<Renderer>()) return false;
            }
            return parts[FirstFitting].Asset.Object.GetComponent<Magazine>() &&
                items[state.Fittings[1].Item].name.Contains("Magma45");
        }

        public bool ChangedTrialGear(Appearance state) =>
            Dressed && parts[0].Visuals.Count == 0 && parts[Appearance.Slots] == null &&
            parts[3].Mount && parts[3].Mount.gameObject.activeInHierarchy && items[parts[3].Id].name.Contains("Belt_Tac_Rookie") &&
            parts[6].Visuals.Count > 0 && items.TryGetValue(parts[6].Id, out var outfit) &&
            outfit.name.Contains("Handy") && parts[7].Id == 0 && parts[8].Id == 0 &&
            state.Seen[1] && state.Seen[2];

        public bool HasHandMagazine(Appearance state, HeldGunView hand) =>
            state.Fittings[0].Parent == Appearance.Capacity+1 &&
            TrialParts(state, hand.RootFor(state.Fittings[0].ParentId));

        private void Fit(Appearance state, HeldGunView[] hands, uint removed = 0)
        {
            for (int i=0; i<Appearance.MaxFittings; i++)
            {
                int index = FirstFitting + i;
                if (i >= state.FittingCount || (removed & (1u << (int)state.Fittings[i].Parent)) != 0)
                { Remove(index); continue; }
                var f = state.Fittings[i];
                var parent = f.Parent < Appearance.Capacity ?
                    parts[Appearance.Slots + f.Parent]?.Visuals[0].transform :
                    hands?[f.Parent - Appearance.Capacity].RootFor(f.ParentId);
                if (!parent) { Remove(index); continue; }
                var part = parts[index];
                if (part == null || part.Id != f.Item || part.Mount != parent)
                {
                    Remove(index);
                    if (!items.TryGetValue(f.Item, out var item) || !item.HasProperty<ItemStorableDef>()) continue;
                    part = parts[index] = new Part { Id = f.Item, Asset = item.Prefab.GetHandle(), Mount = parent };
                    var template = part.Asset.Object;
                    if (!IsMagazine(template) && !template.GetComponent<Attachment>()) continue;
                    var child = Child(parent, item.name);
                    EnemyView.AddRigidMeshes(template.transform, child);
                    part.Visuals.Add(child.gameObject);
                }
                if (part.Visuals.Count == 0) continue;
                Local(part.Visuals[0].transform, f.Pose, 1);
                if (Id != 0) part.Shown.Show(Stowed.Of(Id, (uint)i, Stowed.Fitting, 0, f.Item), items, part.Visuals[0].transform, part.Asset.Object, Pose.identity);
            }
        }

        public void Update(Appearance state, float blend, HeldGunView[] hands, TrackedPose[] fallen = null, IEnumerable<Transform> held = null)
        {
            var head = markers[0];
            var yaw = Quaternion.Euler(0, head.eulerAngles.y, 0);
            root.SetPositionAndRotation(head.position, yaw);
            if (fallen == null) Stand(head, state.Height);
            else
            {
                posture.Reset();
                var chest = fallen[2];
                var orientation = new Quaternion(chest.Qx,chest.Qy,chest.Qz,chest.Qw);
                root.SetPositionAndRotation(new Vector3(chest.X,chest.Y,chest.Z) +
                    orientation * new Vector3(0,.5f,.1f), orientation);
                for (int i = 0; i < 4; i++) PresencePlugin.Move(bones[i],fallen[i],1);
                for (int side=0; side<2; side++)
                {
                    var at = bones[1];
                    markers[side+1].SetPositionAndRotation(at.position + at.right*(side == 0 ? -.27f : .27f),
                        at.rotation * Quaternion.Euler(90,0,0));
                }
            }
            Walk(fallen == null && !posture.Down);
            if (fallen != null) outlet = null;
            ComeOut();
            Chatter();
            SyncAppearance(state,blend,hands);
            Cover(hands,held);
        }

        // Through the player's own eyes: the body and what it wears, without a head and without the gear
        // that the game itself shows on them.
        internal void ShowOwn(Appearance state, Pose[] limbs, Vector3 head, Quaternion turn)
        {
            shown = state;
            root.SetPositionAndRotation(head, turn);
            for (int i = 0; i < 4; i++) bones[i].SetPositionAndRotation(limbs[i].position, limbs[i].rotation);
            // The head sits inside the chest. Its round top closes the neck. A hidden one would leave a hole to look through.
            bones[3].SetPositionAndRotation(limbs[2].position - limbs[2].up * .12f, limbs[2].rotation);
            if (Refit() || Changed(state))
            {
                Dress(Outfit, state.Worn[Outfit]);
                foreach (var rule in parts[Outfit].Occlusion) rule.Copy.enabled = !Occupied(state, rule.Slot);
                foreach (var r in bones[3].GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                last = state.Sequence[0];
                built = true;
            }
            skeleton.ApplyToPropertyBlock(matrices);
            ShowWounds();
            var bounds = skeleton.GetBounds();
            bounds.Expand(.8f);
            foreach (var r in skins)
            {
                r.bounds = bounds;
                r.SetPropertyBlock(matrices);
            }
        }

        private void SyncAppearance(Appearance state, float blend, HeldGunView[] hands)
        {
            shown = state;
            if (Refit() || Changed(state))
            {
                for (int i=0; i<Appearance.Slots; i++) Dress(i, state.Worn[i]);
                for (int i=0; i<7; i++)
                    foreach (var rule in parts[i].Occlusion)
                        rule.Copy.enabled = !Occupied(state, rule.Slot);
                last = state.Sequence[0];
                lastRemoved = state.RemovedGear;
                built = true;
            }
            for (int i=0; i<3; i++)
            {
                var mount = parts[i+2].Mount;
                if (!mount) continue;
                mount.gameObject.SetActive(!state.Gear[i].Empty);
                if (mount.gameObject.activeSelf) Local(mount, state.Gear[i], blend);
            }
            // The first live pose can precede the replacement outfit. Keep
            // transferred pockets and their fittings hidden across that gap.
            uint removed = state.RemovedGear >> Appearance.PhysicalSlots;
            for (int i=0; i<Appearance.Capacity; i++)
            {
                if ((removed & (1u << i)) != 0) Remove(Appearance.Slots+i);
                else Pocket(i,state,blend);
            }
            Fit(state,hands,removed);
            for (int side=0; side<2; side++)
            {
                // Hand snapshots advance independently of the outfit. A new
                // outfit alone cannot restore an old dropped hand item.
                bool dropped = (removed & (1u << (Appearance.Capacity+side))) != 0;
                if (dropped) droppedHand[side] ??= state.Sequence[side+1];
                if (dropped || droppedHand[side] == state.Sequence[side+1]) Remove(FirstHeld+side);
                else
                {
                    droppedHand[side] = null;
                    PersonalItem(side,state,blend);
                }
                var joints = fingers[side];
                if (joints == null || !state.Seen[side+1]) continue;
                var poses = state.Hands[side];
                Local(parts[side+7].Visuals[0].transform, poses[0], blend);
                for (int b=0; b<joints.Length && b<Appearance.Fingers; b++)
                    if (joints[b]) Local(joints[b], poses[b+1], blend);
            }
            skeleton.ApplyToPropertyBlock(matrices);
            ShowWounds();
            var bounds = skeleton.GetBounds();
            bounds.Expand(.8f);
            foreach (var r in skins)
            {
                r.bounds = bounds;
                r.SetPropertyBlock(matrices);
            }
        }

        internal void CaptureFall()
        {
            var focus = Child(root,"Fallen focus");
            focus.position = (bones[1].position + bones[2].position)*.5f;
            var renderers = root.GetComponentsInChildren<Renderer>().Concat(markers[1].GetComponentsInChildren<Renderer>())
                .Concat(markers[2].GetComponentsInChildren<Renderer>()).ToArray();
            var layers = renderers.Select(r => r.gameObject.layer).ToArray();
            try
            {
                if (!HasBody || bones[3].position.y - bones[0].position.y > .85f)
                    throw new InvalidOperationException("Fallen mirror body did not topple.");
                foreach (var r in renderers) r.gameObject.layer = 30;
                StashPanel.Capture(focus.position + root.right*1.55f + Vector3.up*1.5f,focus,"fallen.png",1<<30);
                Debug.Log("[CoopTrial] PASS fallen mirror body and sustained grab.");
            }
            finally
            {
                for (int i=0; i<renderers.Length; i++) renderers[i].gameObject.layer = layers[i];
                Object.Destroy(focus.gameObject);
            }
        }

        public void Capture(Appearance state, bool guest)
        {
            var renderers = root.GetComponentsInChildren<Renderer>().Concat(markers[1].GetComponentsInChildren<Renderer>())
                .Concat(markers[2].GetComponentsInChildren<Renderer>()).ToArray();
            var layers = renderers.Select(r => r.gameObject.layer).ToArray();
            Debug.Log($"[Look] Trial capture skins={skins.Count} renderers={renderers.Length} hands={state.Seen[1]}/{state.Seen[2]} pockets={state.Count} height={state.Height}");
            if (!Dressed || (!guest && (parts[2].Visuals.Count == 0 || !items[parts[2].Id].name.Contains("OperatorLightRig"))) ||
                parts[Appearance.Slots] == null ||
                !TrialParts(state, parts[Appearance.Slots].Visuals[0].transform) ||
                !parts[Appearance.Slots].Visuals[0].GetComponentInChildren<Renderer>() ||
                !items[state.Worn[6]].name.Contains(guest ? "Handy" : "Security") || !state.Seen[1] || !state.Seen[2] || state.Count != 1 ||
                !items[state.Items[0]].name.Contains("M1911") || fingers.Any(f => f == null || f.Length != 26) ||
                (state.Worn[7] != state.Worn[8]) == guest || !parts[3].Mount ||
                !items[state.Worn[0]].name.Contains(guest ? "LightHelmet" : "HardHat"))
                throw new InvalidOperationException("Missing mirror, clothing, gloves or holster.");
            Debug.Log("[Look] PASS remote outfit, gloves, headwear and holstered pistol.");
            var focus = Child(root, "Portrait focus");
            focus.localPosition = new Vector3(0,-.6f,0);
            try
            {
                foreach (var r in renderers) r.gameObject.layer = 30;
                StashPanel.Capture(focus.position + root.forward*2.25f + root.right*1.04f, focus, "avatar.png", 1 << 30);
            }
            finally
            {
                for (int i=0; i<renderers.Length; i++) renderers[i].gameObject.layer = layers[i];
                Object.Destroy(focus.gameObject);
            }
        }

        public void Dispose()
        {
            for (int i=0; i<parts.Length; i++) Remove(i);
            DropWounds();
            tag?.Dispose();
            HeldSolid.Drop(ref solids[0]);
            HeldSolid.Drop(ref solids[1]);
            if (root) Object.Destroy(root.gameObject);
        }

        private static void Local(Transform t, TrackedPose p, float blend)
        {
            t.localPosition = Vector3.Lerp(t.localPosition, new Vector3(p.X,p.Y,p.Z), blend);
            t.localRotation = Quaternion.Slerp(t.localRotation, new Quaternion(p.Qx,p.Qy,p.Qz,p.Qw), blend);
        }
    }
}
