using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // This player's own clothes in the game's mirrors, as the others see them.
    internal static class MirrorClothes
    {
        // Follows a mirror's body the way the game's own clothes do.
        private sealed class Follower : MonoBehaviour
        {
            internal SosigSkeleton Skeleton;
            internal Renderer Shown;
            private MaterialPropertyBlock matrices;
            private void LateUpdate()
            {
                if (!Skeleton || !Shown) return;
                matrices ??= new MaterialPropertyBlock();
                Skeleton.ApplyToPropertyBlock(matrices);
                var bounds = Skeleton.GetBounds();
                bounds.Expand(.8f);
                Shown.bounds = bounds;
                Shown.SetPropertyBlock(matrices);
            }
        }

        private sealed class State
        {
            internal string Seen = "";
            internal readonly List<GameObject> Hidden = new List<GameObject>();
            internal readonly List<Object> Made = new List<Object>();
            internal readonly List<(MeshFilter Filter, Mesh Was)> Changed = new List<(MeshFilter, Mesh)>();
        }

        private static readonly System.Reflection.FieldInfo Dressers = AccessTools.Field(typeof(PlayerMirrorBody), "wearableRenderers");
        private static readonly Type Dresser = AccessTools.Inner(typeof(PlayerMirrorBody), "WearableRenderer");
        private static readonly System.Reflection.FieldInfo Slot = AccessTools.Field(Dresser, "slot"), Things = AccessTools.Field(Dresser, "gameObjects");
        private static readonly Dictionary<PlayerMirrorBody, State> states = new Dictionary<PlayerMirrorBody, State>();
        private static readonly List<GameObject> none = new List<GameObject>();
        private static float next;
        private static bool broken;
        internal static int Dressed, Forgotten;

        // Clothes that the game puts on a mirror body while its mirror is off never hear that they
        // are removed. They keep listening to the slots, and taking off a rig then fails.
        internal static void Guard(Harmony patches) => patches.Patch(AccessTools.Method(typeof(PlayerWearableOccludable), nameof(PlayerWearableOccludable.UpdateOcclusion)),
            prefix: new HarmonyMethod(typeof(MirrorClothes), nameof(StillThere)));
        private static bool StillThere(PlayerWearableOccludable __instance, Renderer ___renderer)
        {
            if (__instance && ___renderer) return true;
            Forgotten++;
            return false;
        }

        internal static void Update()
        {
            if (broken || Time.unscaledTime < next) return;
            next = Time.unscaledTime + 1;
            try
            {
                foreach (var gone in states.Keys.Where(m => !m).ToArray()) { Clear(states[gone]); states.Remove(gone); }
                foreach (var mirror in Present.All<PlayerMirrorBody>()) Dress(mirror);
            }
            catch (Exception error)
            {
                broken = true;
                Debug.LogWarning("[Clothes] The mirror shows the game's clothes only: " + error);
            }
        }

        private static void Clear(State state)
        {
            foreach (var thing in state.Hidden) if (thing) thing.SetActive(true);
            foreach (var (filter, was) in state.Changed) if (filter) filter.sharedMesh = was;
            foreach (var thing in state.Made) if (thing) Object.Destroy(thing);
            state.Hidden.Clear();
            state.Changed.Clear();
            state.Made.Clear();
        }

        private static void Dress(PlayerMirrorBody mirror)
        {
            if (!(Dressers.GetValue(mirror) is IEnumerable dressers) || !mirror.skeleton) return;
            var worn = new Dictionary<ItemWearableDef.Slot, List<GameObject>>();
            foreach (object dresser in dressers)
                if (dresser != null) worn[(ItemWearableDef.Slot)Slot.GetValue(dresser)] = (List<GameObject>)Things.GetValue(dresser);
            List<GameObject> On(ItemWearableDef.Slot slot) => worn.TryGetValue(slot, out var list) ? list : none;
            var outfit = On(ItemWearableDef.Slot.Outfit);
            var chest = On(ItemWearableDef.Slot.Chest);
            var pack = On(ItemWearableDef.Slot.Backpack);
            var hat = On(ItemWearableDef.Slot.Head);
            var face = On(ItemWearableDef.Slot.Face);
            if (!states.TryGetValue(mirror, out var state)) states.Add(mirror, state = new State());
            var wornNow = Singleton<Player>.I ? Singleton<Player>.I.wearableSlots.outfit.Worn?.Def?.Item : null;
            var look = Clothes.Own;
            string now = $"{Clothes.OwnVersion} {PlayerView.PrintGear} {wornNow?.name} " + string.Join(",", outfit.Concat(chest).Concat(pack).Concat(hat).Concat(face).Where(t => t).Select(t => t.GetInstanceID()));
            if (now == state.Seen) return;
            state.Seen = now;
            Clear(state);

            bool Skinned(GameObject thing, out SosigSkinner skin) => thing.TryGetComponent(out skin);
            void Hide(GameObject thing) { thing.SetActive(false); state.Hidden.Add(thing); }
            void Add(string name, Mesh mesh, Material[] materials)
            {
                var copy = new GameObject(name) { layer = mirror.GetComponentInChildren<Renderer>(true).gameObject.layer };
                copy.transform.SetParent(mirror.skeleton.transform, false);
                copy.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = copy.AddComponent<MeshRenderer>();
                r.sharedMaterials = materials;
                var follower = copy.AddComponent<Follower>();
                follower.Skeleton = mirror.skeleton;
                follower.Shown = r;
                state.Made.Add(copy);
            }

            if (look != null && (look.Shirt || look.Legs))
            {
                bool Is(GameObject thing, out Bounds size)
                {
                    bool good = thing && Skinned(thing, out var skin) && skin.Mesh;
                    size = good ? thing.GetComponent<SosigSkinner>().Mesh.GetMesh(false, false, false).bounds : default;
                    return good;
                }
                bool top = look.Shirt || outfit.Any(t => Is(t, out var b) && b.max.y >= PlayerView.Waist && b.min.y < PlayerView.Knee);
                foreach (var thing in outfit)
                    if (Is(thing, out var size) && (size.max.y >= PlayerView.Waist ? top : look.Legs)) Hide(thing);
                if (top) Add("Own shirt", GuideShirt.ShirtMesh, new[] { look.Shirt ? look.Shirt : GuideShirt.PlainShirt });
                if (look.Legs) Add("Own trousers", GuideShirt.LegsMesh, new[] { look.Legs });
                Dressed++;
            }
            var slots = Singleton<Player>.I ? Singleton<Player>.I.wearableSlots : null;
            if (slots != null)
                for (int i = 0; i < 2; i++)
                {
                    var worn1 = (i == 0 ? slots.head : slots.face)?.Worn?.Def?.Item;
                    var art = Clothes.OnHead(look, i, worn1);
                    if (art) Print(i == 0 ? hat : face, art, false, Clothes.HeadFit(i));
                }
            var (onRig, onPack) = Clothes.OnGear(look, wornNow);
            if (onRig) Print(chest, onRig, false);
            if (onPack) Print(pack, onPack, true);

            void Print(List<GameObject> gear, Texture2D picture, bool back, GearPrint.Fit fit = GearPrint.Fit.Outline)
            {
                var renderers = gear.Where(t => t).SelectMany(t => t.GetComponentsInChildren<Renderer>(true)).ToArray();
                Matrix4x4 Into(Renderer r) => r.GetComponent<SosigSkinner>() ? Matrix4x4.identity : r.transform.parent.worldToLocalMatrix * r.transform.localToWorldMatrix;
                GearPrint.Apply(renderers, Into, picture, back, (source, rest, printed, material) =>
                {
                    if (source.TryGetComponent<SosigSkinner>(out _))
                    {
                        Hide(source.gameObject);
                        Add("Rest of gear", rest, source.sharedMaterials);
                        Add("Printed gear", printed, new[] { material });
                        return;
                    }
                    var filter = source.GetComponent<MeshFilter>();
                    state.Changed.Add((filter, filter.sharedMesh));
                    filter.sharedMesh = rest;
                    state.Made.Add(PlayerView.Beside(source, printed, material).gameObject);
                }, state.Made, fit);
            }
        }
    }
}
