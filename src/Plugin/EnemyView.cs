using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Use only local rendering data. No prefab behaviour, colliders or AI are instantiated.
    internal sealed partial class EnemyView : IDisposable
    {
        private readonly CombatItems items;
        private readonly GameObject root = new GameObject("Co-op enemy");
        private readonly Transform[] bones = new Transform[EnemySnapshot.LinkCount];
        private readonly List<Renderer> skins = new List<Renderer>();
        private readonly MaterialPropertyBlock matrices = new MaterialPropertyBlock();
        private readonly List<IDisposable> handles = new List<IDisposable>();
        private readonly uint[] outfit = new uint[EnemySnapshot.OutfitSlots];
        private readonly List<GameObject> clothing = new List<GameObject>();
        private SosigSkeleton skeleton;
        private WoundPainter wounds;
        private SosigBody template;
        internal int Wounds { get; private set; }
        internal float Marks => wounds?.Marks ?? 0;
        internal string TrialWounds => $"wounds={Wounds} marks={Marks:F1} skin={(skins.Count > 0 ? skins[0].name : "none")} {wounds?.TrialState}";
        private ObjectHandle<GameObject> weaponHandle;
        private Transform weapon;
        private SosigGun gun;
        private uint weaponId;
        private ObjectHandle<GameObject> spareHandle;
        private Transform spare;
        private uint spareId;
        internal static int Blades;
        internal int BotNumber { get; private set; }
        internal int BotKind { get; private set; }
        internal uint BotLook { get; private set; }
        internal BotGear.Figure Figure { get; private set; }
        internal bool OwnShirt { get; private set; }
        private Light flash;
        private float flashEnd;
        private uint shots;
        private Vector3 initialHead;
        private bool moved;
        public bool FiredWithWeapon { get; private set; }
        public bool ReadyForCapture => FiredWithWeapon && weapon && weaponMeshes > 0;
        private int weaponMeshes;
        private uint severed;
        private int bodyMeshes;
        private readonly List<SosigSkinnedMesh> meshes = new List<SosigSkinnedMesh>();

        public bool Verified => moved && FiredWithWeapon && bodyMeshes > 0 &&
            skins[0].enabled && skins[0].gameObject.activeInHierarchy && skins[0].bounds.size.sqrMagnitude > 0;

        private readonly ulong target;
        private readonly Solid[] limbs = new Solid[EnemySnapshot.LinkCount];
        private readonly List<GameObject> armor = new List<GameObject>();

        public EnemyView(CombatItems items, uint initialShots, ulong target)
        {
            this.target = target;
            this.items = items;
            shots = initialShots;
            root.SetActive(false);
            for (int i = 0; i < bones.Length; i++)
                bones[i] = Child(root.transform, "Link " + i);
            flash = Child(root.transform, "Muzzle flash").gameObject.AddComponent<Light>();
            flash.color = new Color(1f, .65f, .23f);
            flash.range = 2.5f;
            flash.intensity = 4;
            flash.enabled = false;
        }

        private static Transform Child(Transform parent, string label)
        {
            var t = new GameObject(label).transform;
            t.SetParent(parent, false);
            return t;
        }

        private void CreateBody(EnemySnapshot state)
        {
            body = state.Body;
            var handle = items[state.Body].Prefab.GetHandle();
            handles.Add(handle);
            this.template = handle.Object.GetComponent<Sosig>().body;
            var template = this.template.skeleton;
            skeleton = root.AddComponent<SosigSkeleton>();
            for (int i = 0; i < bones.Length; i++)
            {
                var field = AccessTools.Field(typeof(SosigSkeleton), "bone" + i);
                var source = (SosigSkeleton.Bone)field.GetValue(template);
                field.SetValue(skeleton, new SosigSkeleton.Bone { transform = bones[i], bindPose = source.bindPose });
            }
            AddSkins(handle.Object, false);
            for (int i = 0; i < bones.Length; i++) PresencePlugin.Move(bones[i], state.Links[i], 1);
            AddLimbs(handle.Object.GetComponent<Sosig>().body);
            bodyMeshes = skins.Count;
            WoundPainter.Prepare();
            if (bodyMeshes == 0) throw new InvalidOperationException("Missing enemy body mesh.");
            root.SetActive(true);
            Debug.Log($"[CoopTrial] Guest enemy body {items[state.Body].name}, meshes={bodyMeshes}");
        }

        internal Transform Limb(int i) => bones[i];

        // What the host's game painted on the real one.
        internal void Wound(Gash gash, bool fresh)
        {
            if (!skeleton || bodyMeshes == 0 || !Singleton<Settings>.I) return;
            wounds ??= new WoundPainter(skins[0].gameObject, skeleton, template);
            Wounds++;
            if (fresh && guesses.Known(ref gash)) return;
            wounds.Paint(gash, bones, fresh);
        }

        private readonly HitGuess guesses = new HitGuess();
        internal void Guess(byte link, in Footlong.Ballistics.HitSummary hit)
        {
            if (!skeleton || bodyMeshes == 0 || !Singleton<Settings>.I) return;
            if (!(guesses.Hit(items[body], link, bones, hit) is { } gash)) return;
            if (HitGuess.Told) Debug.Log($"[Wounds] shown at once link={gash.Link} at=({gash.X:F2},{gash.Y:F2},{gash.Z:F2}) radius={gash.Radius:F3} damage={gash.Damage:F2}");
            wounds ??= new WoundPainter(skins[0].gameObject, skeleton, template);
            wounds.Paint(gash, bones, true);
        }

        internal void Nudge(byte link, Vector3 by, Vector3 inward)
        {
            if (Vector3.Dot(by, inward) < 0) by = -by;
            guesses.Push(link, by);
        }
        private uint body;

        // Packs and hats that the game lets a player pull off an enemy.
        private readonly List<(uint Id, Transform Shown)> loot = new List<(uint, Transform)>();
        internal Vector3? TrialLoot => loot.Count == 0 ? null : HeldSolid.Middle(loot[0].Shown);
        internal float Worn(Vector3 point, float within, out uint id)
        {
            id = 0;
            if ((bones[1].position - point).sqrMagnitude > 1.5f * 1.5f) return float.MaxValue;
            foreach (var (item, shown) in loot)
            {
                if (!shown || !shown.gameObject.activeInHierarchy) continue;
                float distance = HeldSolid.Distance(shown, point);
                if (distance >= within) continue;
                within = distance;
                id = item;
            }
            return id == 0 ? float.MaxValue : within;
        }

        // Something for this player's hands, weapons and bullets to meet.
        private void AddLimbs(Footlong.AI.SosigBody body)
        {
            for (int i = 0; i < limbs.Length; i++)
            {
                var link = body.links[i];
                if (!link || !link.collider) continue;
                var limb = Solid.Follow(bones[i], "Co-op enemy limb", link.gameObject.layer);
                limb.gameObject.AddComponent<VirtualRigidbody>().IsKinematic = true;
                var shape = new GameObject("Shape") { layer = link.collider.gameObject.layer };
                Solid.Copy(link.collider, shape);
                shape.transform.SetParent(limb.transform, false);
                var part = shape.AddComponent<EnemyPart>();
                part.Target = target;
                part.View = this;
                part.Link = (byte)i;
                part.Radius = link.collider.radius;
                var shove = limb.gameObject.AddComponent<EnemyShove>();
                shove.Target = target;
                shove.Link = (byte)i;
                Solid.Coat(shape, Solid.Surface(link.gameObject));
                limb.gameObject.SetActive(true);
                limbs[i] = limb;
            }
        }

        private void AddSkins(GameObject prefab, bool wearable)
        {
            foreach (var source in prefab.GetComponentsInChildren<SosigSkinner>(true))
            {
                if (!source.Mesh || !source.TryGetComponent<MeshRenderer>(out var renderer)) continue;
                var skin = Child(root.transform, source.name).gameObject;
                if (wearable) clothing.Add(skin);
                skin.AddComponent<MeshFilter>().sharedMesh = source.Mesh.GetMesh(false, false, false);
                var visual = skin.AddComponent<MeshRenderer>();
                visual.sharedMaterials = renderer.sharedMaterials;
                if (wearable && BotNumber != 0 && BotGear.IsShirt(source)) { visual.sharedMaterial = BotGear.Shirt(BotKind, BotNumber); OwnShirt = true; }
                skins.Add(visual);
                meshes.Add(source.Mesh);
            }
        }

        internal static readonly System.Reflection.FieldInfo PocketIndicator =
            AccessTools.Field(typeof(Pocket), "pocketRenderer");

        private static readonly AccessTools.FieldRef<Bag,GameObject> BagOpen = AccessTools.FieldRefAccess<Bag,GameObject>("openObject");
        private static readonly AccessTools.FieldRef<Bag,GameObject> BagClosed = AccessTools.FieldRefAccess<Bag,GameObject>("closedObject");

        private static bool Visible(Transform part, Transform template, GameObject opened, GameObject closed)
        {
            for (; part && part != template; part = part.parent)
            {
                if (part.gameObject == opened) return false;
                if (part.gameObject != closed && !part.gameObject.activeSelf) return false;
            }
            return true;
        }

        internal static int AddRigidMeshes(Transform template, Transform parent, bool worn = false,
            Dictionary<Renderer, Renderer> copies = null, bool shownOnly = false)
        {
            int count = 0;
            var bag = shownOnly ? template.GetComponent<Bag>() : null;
            var opened = bag ? BagOpen(bag) : null;
            foreach (var renderer in template.GetComponentsInChildren<MeshRenderer>(true))
            {
                // A prefab keeps its broken pieces and other states switched off.
                if (shownOnly && !Visible(renderer.transform,template,opened,bag ? BagClosed(bag) : null)) continue;
                if (!renderer.enabled || renderer.GetComponent<SosigSkinner>() ||
                    !renderer.TryGetComponent<MeshFilter>(out var mesh) || !mesh.sharedMesh) continue;
                if (worn)
                {
                    var pocket = renderer.GetComponentInParent<Pocket>(true);
                    if (pocket && (renderer.name == "Sphere" || renderer == (Renderer)PocketIndicator?.GetValue(pocket))) continue;
                }
                var child = Child(parent, renderer.name);
                var matrix = template.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                child.localPosition = matrix.GetColumn(3);
                child.localRotation = matrix.rotation;
                child.localScale = matrix.lossyScale;
                child.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
                var copy = child.gameObject.AddComponent<MeshRenderer>();
                copy.sharedMaterials = renderer.sharedMaterials;
                if (copies != null) copies[renderer] = copy;
                count++;
            }
            return count;
        }

        private void UpdateOutfit(EnemySnapshot state)
        {
            bool changed = false;
            for (int i = 0; i < outfit.Length; i++) changed |= outfit[i] != state.Outfit[i];
            if (!changed) return;
            foreach (var part in clothing) Object.Destroy(part);
            clothing.Clear();
            foreach (var part in armor) Object.Destroy(part);
            armor.Clear();
            loot.Clear();
            skins.RemoveRange(bodyMeshes, skins.Count - bodyMeshes);
            meshes.RemoveRange(bodyMeshes, meshes.Count - bodyMeshes);
            while (handles.Count > 1)
            {
                handles[handles.Count - 1].Dispose();
                handles.RemoveAt(handles.Count - 1);
            }
            Array.Copy(state.Outfit, outfit, outfit.Length);
            foreach (uint id in outfit)
            {
                if (id == 0 || !items.TryGetValue(id, out var item)) continue;
                var handle = item.Prefab.GetHandle();
                handles.Add(handle);
                if (BotNumber != 0) BotGear.Keep(item);
                // The folded shirt is another object than the one that is worn.
                var look = BotNumber != 0 && item == GuideShirt.Item && GuideShirt.Worn ? GuideShirt.Worn : handle.Object;
                AddSkins(look, true);
                var wearable = look.GetComponent<SosigWearable>();
                if (!wearable || wearable.hardAttaches == null) continue;
                foreach (var part in wearable.hardAttaches)
                {
                    if (!part.attachObject) continue;
                    var mount = Child(bones[(int)part.link], item.name);
                    clothing.Add(mount.gameObject);
                    AddRigidMeshes(part.attachObject.transform, mount);
                    if (item.TryGetProperty<ItemSosigWearableDef>(out var worn) && worn.canPlayerSteal) loot.Add((id, mount));
                    if (!limbs[(int)part.link]) continue;
                    // A helmet takes the blow, as it does for the host.
                    var plate = new GameObject("Armor");
                    plate.transform.SetParent(limbs[(int)part.link].transform, false);
                    Solid.CopyColliders(part.attachObject.transform, plate.transform, true);
                    armor.Add(plate);
                }
            }
            severed = uint.MaxValue;
            Debug.Log($"[CoopTrial] Guest outfit parts={clothing.Count}");
        }

        private void ChangeWeapon(uint id)
        {
            if (weapon) Object.Destroy(weapon.gameObject);
            weaponHandle?.Release();
            weaponHandle = null;
            weapon = null;
            weaponId = id;
            weaponMeshes = 0;
            gun = null;
            Figure?.Dispose();
            Figure = null;
            if (id == 0 || !items.TryGetValue(id, out var item)) return;
            if (BotNumber != 0)
            {
                weapon = Child(root.transform, "Bot's hands");
                Figure = BotGear.Build(item, weapon, RaidBots.HasTwo(BotKind, BotNumber));
                weaponMeshes = Figure?.Meshes ?? 0;
                Debug.Log($"[Bots] Sees {BotNumber} with {item.name}, meshes={weaponMeshes} hands={Figure?.Hands}");
                return;
            }
            weaponHandle = item.Prefab.GetHandle();
            weapon = Child(root.transform, "Held weapon");
            gun = weaponHandle.Object.GetComponent<SosigGun>();
            weaponMeshes = AddRigidMeshes(weaponHandle.Object.transform, weapon, shownOnly: !gun);
            if (!gun && weaponMeshes > 0) Blades++;
            Debug.Log($"[CoopTrial] Guest weapon {item.name}, meshes={weaponMeshes} gun={(bool)gun}");
        }

        internal BotGear.Figure Second { get; private set; }
        private void ChangeSpare(uint id)
        {
            Second?.Dispose();
            Second = null;
            if (spare) Object.Destroy(spare.gameObject);
            spareHandle?.Release();
            spareHandle = null;
            spare = null;
            spareId = id;
            if (id == 0 || !items.TryGetValue(id, out var item)) return;
            spare = Child(root.transform, "Held in the other hand");
            if (BotNumber != 0) { Second = BotGear.Build(item, spare, true, true); return; }
            spareHandle = item.Prefab.GetHandle();
            int meshes = AddRigidMeshes(spareHandle.Object.transform, spare, shownOnly: !spareHandle.Object.GetComponent<SosigGun>());
            Debug.Log($"[CoopTrial] Guest second weapon {item.name}, meshes={meshes}");
        }

        // The state is the newest one. The places are from a moment before, between two that came.
        public void Apply(EnemySnapshot state, TrackedPose[] places)
        {
            bool initial = !skeleton;
            BotLook = state.Bot;
            BotNumber = state.BotNumber;
            BotKind = state.BotKind;
            if (initial) CreateBody(state);
            float blend = initial ? 1 : 1 - Mathf.Exp(-Time.unscaledDeltaTime * 70);
            guesses.Before(bones);
            for (int i = 0; i < bones.Length; i++)
            {
                PresencePlugin.Move(bones[i], places[i], blend);
                bool here = (state.Hidden & (1u << i)) == 0;
                bones[i].gameObject.SetActive(here);
                if (limbs[i] && limbs[i].gameObject.activeSelf != here) limbs[i].gameObject.SetActive(here);
            }
            guesses.After(bones);
            if (initial) initialHead = bones[3].position;
            if ((bones[3].position - initialHead).sqrMagnitude > .0001f) moved = true;
            Walk(state.Dead);
            UpdateOutfit(state);
            var bounds = skeleton.GetBounds();
            bounds.Expand(.6f);
            skeleton.ApplyToPropertyBlock(matrices);
            if (wounds != null) { wounds.Show(skins, matrices); wounds.Tick(state.Mustard <= 0); }
            for (int i = 0; i < skins.Count; i++)
            {
                if (state.Severed != severed)
                    skins[i].GetComponent<MeshFilter>().sharedMesh = meshes[i].GetMesh(
                        (state.Severed & 1) != 0, (state.Severed & 2) != 0, (state.Severed & 4) != 0);
                skins[i].bounds = bounds;
                skins[i].SetPropertyBlock(matrices);
            }
            severed = state.Severed;
            bool snapWeapon = state.Weapon != weaponId && (state.Weapon == 0 || Heavy.Room());
            if (snapWeapon) ChangeWeapon(state.Weapon);
            if (weapon) PresencePlugin.Move(weapon, places[EnemySnapshot.LinkCount], snapWeapon ? 1 : blend);
            bool snapSpare = state.Spare != spareId && (state.Spare == 0 || Heavy.Room());
            if (snapSpare) ChangeSpare(state.Spare);
            if (spare) PresencePlugin.Move(spare, places[EnemySnapshot.LinkCount + 1], snapSpare ? 1 : blend);
            if (state.Shots != shots)
            {
                shots = state.Shots;
                PresencePlugin.Move(flash.transform, state.Muzzle, 1);
                // Whichever gun it came from.
                float From(in TrackedPose gun) => (new Vector3(gun.X, gun.Y, gun.Z) - flash.transform.position).sqrMagnitude;
                bool second = Second != null && spare && From(state.SparePose) < From(state.WeaponPose);
                var weapon = second ? spare : this.weapon;
                var pose = second ? state.SparePose : state.WeaponPose;
                if (weapon && pose.IsValid)
                {
                    // On the gun as it is shown here, which is a moment behind.
                    var turn = weapon.rotation * Quaternion.Inverse(new Quaternion(pose.Qx, pose.Qy, pose.Qz, pose.Qw));
                    var at = weapon.position + turn * (flash.transform.position - new Vector3(pose.X, pose.Y, pose.Z));
                    if ((at - flash.transform.position).sqrMagnitude < 4) flash.transform.SetPositionAndRotation(at, turn * flash.transform.rotation);
                }
                flashEnd = Time.unscaledTime + .065f;
                if ((gun || Figure != null) && Singleton<global::Audio>.I)
                    Singleton<global::Audio>.I.PlaySound(gun ? gun.ShotSound : Figure.Shot,
                        new SoundParamsGunshot { Transform = flash.transform, OcclusionGroup = AudioOcclusionGroup.Far });
                if (!FiredWithWeapon && weapon && weaponMeshes > 0)
                {
                    FiredWithWeapon = true;
                    Debug.Log($"[CoopTrial] Guest muzzle flash on held weapon, shot={shots}");
                }
            }
            flash.enabled = Time.unscaledTime < flashEnd;
            dead = state.Dead;
        }

        private bool dead;
        private BotTag tag;
        internal bool Tagged => tag != null && tag.Shown;
        internal void ShowTag(Vector3 eye, Color32 color)
        {
            if (dead || !bones[3].gameObject.activeSelf || (bones[3].position - eye).sqrMagnitude > NameTag.Readable * NameTag.Readable) { tag?.Hide(); return; }
            tag ??= new BotTag();
            tag.Show(bones[3], skeleton, () => skins[0], outfit[1], () => clothing.Where(c => c && c.transform.parent == bones[3]).SelectMany(c => c.GetComponentsInChildren<Renderer>()), RaidBots.NameOf(BotKind, BotNumber), eye, color);
        }

        // Only the isolated desktop pair test creates this off-screen camera.
        public void CaptureTrialView(Vector3 eye, string path)
        {
            var camera = new GameObject("Co-op trial view").AddComponent<Camera>();
            camera.enabled = false;
            var texture = RenderTexture.GetTemporary(800, 600, 24);
            var previous = RenderTexture.active;
            var frame = new Texture2D(800, 600, TextureFormat.RGB24, false);
            try
            {
                camera.nearClipPlane = .05f;
                camera.farClipPlane = 60;
                camera.fieldOfView = 68;
                camera.targetTexture = texture;
                Vector3 center = (bones[1].position + bones[3].position) * .5f;
                Debug.Log($"[CoopTrial] Remote eye={eye}, center={center}, muzzle={flash.transform.position}, weapon={weapon.position}");
                foreach (var renderer in weapon.GetComponentsInChildren<MeshRenderer>())
                    Debug.Log($"[CoopTrial] Weapon mesh {renderer.name} bounds={renderer.bounds} shader={renderer.sharedMaterial.shader.name}");
                void Capture(Vector3 position, string output)
                {
                    camera.transform.position = position;
                    camera.transform.LookAt(center);
                    camera.Render();
                    RenderTexture.active = texture;
                    frame.ReadPixels(new Rect(0, 0, 800, 600), 0, 0);
                    frame.Apply();
                    System.IO.File.WriteAllBytes(output, frame.EncodeToPNG());
                }
                Capture(eye, path);
                Capture(eye + camera.transform.right * .85f, System.IO.Path.ChangeExtension(path, "side.png"));
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(texture);
                Object.Destroy(frame);
                Object.Destroy(camera.gameObject);
            }
        }

        public void Dispose()
        {
            wounds?.Dispose();
            root.SetActive(false);
            Object.Destroy(root);
            foreach (var limb in limbs) if (limb) Object.Destroy(limb.gameObject);
            tag?.Dispose();
            Figure?.Dispose();
            Second?.Dispose();
            weaponHandle?.Release();
            spareHandle?.Release();
            foreach (var handle in handles) handle.Dispose();
        }
    }
}
