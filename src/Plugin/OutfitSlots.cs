using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Marks a slot at the mirror that is for one piece of an outfit. It keeps an outfit's shirt in a store of its own.
    internal sealed class OutfitSlot : MonoBehaviour
    {
        internal int Piece;
        internal WearableSlot Store;
        internal RawImage Art;

        private static Harmony patch;
        internal static void Patch()
        {
            if (patch != null) return;
            patch = new Harmony("lionmanofgod.coop.outfitslots");
            HarmonyMethod Own(string name) => new HarmonyMethod(typeof(OutfitSlot), name);
            patch.Patch(AccessTools.Method(typeof(WearableMenuSlot), "Start"), prefix: Own(nameof(BeforeStart)));
            patch.Patch(AccessTools.Method(typeof(WearableMenuSlot), "UpdateVisuals"), postfix: Own(nameof(AfterVisuals)));
            patch.Patch(AccessTools.Method(typeof(WearableMenuSlot), "IsCompatible"), postfix: Own(nameof(AfterCompatible)));
        }

        // The game would tie the slot to what the player wears.
        private static bool BeforeStart(WearableMenuSlot __instance)
        {
            if (!__instance.TryGetComponent<OutfitSlot>(out var own)) return true;
            __instance.hoverReaction = __instance.GetComponent<HoverReaction>();
            __instance.vuiElement = __instance.GetComponent<VolumetricUIElement>();
            var click = AccessTools.Method(typeof(WearableMenuSlot), "Clicked");
            __instance.vuiElement.OnClick.AddListener(hand => click.Invoke(__instance, new object[] { hand }));
            AccessTools.Field(typeof(WearableMenuSlot), "playerSlot").SetValue(__instance, own.Store);
            var show = AccessTools.Method(typeof(WearableMenuSlot), "UpdateVisuals");
            own.Store.OnStorageChanged += () => { if (__instance) show.Invoke(__instance, null); };
            show.Invoke(__instance, null);
            return false;
        }

        // The picture of the piece takes the place of the folded shirt.
        private static readonly AccessTools.FieldRef<WearableMenuSlot, GameObject> model = AccessTools.FieldRefAccess<WearableMenuSlot, GameObject>("uiProxy");
        private static void AfterVisuals(WearableMenuSlot __instance)
        {
            if (__instance && __instance.TryGetComponent<OutfitSlot>(out _) && model(__instance)) model(__instance).SetActive(false);
        }

        private static void AfterCompatible(WearableMenuSlot __instance, Storable storable, ref bool __result)
        {
            if (!__result || !__instance.TryGetComponent<OutfitSlot>(out var own)) return;
            __result = storable.TryGetComponent<OutfitShirt>(out var shirt) && Clothes.HasPiece(shirt.Id, own.Piece);
        }
    }

    // More slots on the clothes panel at the Hub's mirror, which has the gloves and the outfit. Above them the helmet and the
    // face, the same slots as in the wrist menu. To the right the pictures: each can come from another outfit.
    internal sealed class OutfitSlots : IDisposable
    {
        private readonly WearableMenu menu;
        private readonly VolumetricUI ui;
        private readonly BoxCollider box;
        private readonly Vector3 menuStood, boxCenter, boxSize;
        private readonly Bounds uiBounds;
        private static readonly AccessTools.FieldRef<VolumetricUI, Bounds> boundsOf = AccessTools.FieldRefAccess<VolumetricUI, Bounds>("bounds");
        private readonly List<GameObject> made = new List<GameObject>();
        private readonly List<Object> kept = new List<Object>();
        private readonly OutfitSlot[] slots = new OutfitSlot[6];
        private readonly string[] known = new string[6], drawn = new string[6];
        private readonly Image[] signs = new Image[6];
        private readonly Storable[] held = new Storable[6];
        // Column and row, counted from the left glove.
        private static readonly Vector2Int[] places = { new Vector2Int(1, -2), new Vector2Int(1, -1), new Vector2Int(1, 2), new Vector2Int(2, 2), new Vector2Int(1, 3), new Vector2Int(2, 3) };
        private static readonly string[] words = { "DECAL", "DECAL", "FRONT", "BACK", "FRONT", "BACK" };

        internal Vector3 Middle { get; }
        internal WearableMenuSlot Slot(int i) => slots[i].GetComponent<WearableMenuSlot>();
        internal WearableMenuSlot Head { get; }
        internal WearableMenuSlot Face { get; }
        internal Storable Trial(int i) => slots[i].Store.Occupied ? slots[i].Store.Storage.storable : null;

        internal OutfitSlots(PlayerMirror mirror, Vector3 front, Vector3 right)
        {
            menu = mirror.transform.parent.GetComponentInChildren<WearableMenu>(true);
            var own = menu ? menu.GetComponentsInChildren<WearableMenuSlot>(true) : new WearableMenuSlot[0];
            var outfit = own.FirstOrDefault(s => s.slot == ItemWearableDef.Slot.Outfit);
            var gloves = own.Where(s => s.slot == ItemWearableDef.Slot.Gloves).OrderByDescending(s => s.transform.position.y).ToArray();
            if (!outfit || gloves.Length != 2) throw new InvalidOperationException("The mirror's clothes panel is another one.");
            OutfitSlot.Patch();
            ui = menu.GetComponentInChildren<VolumetricUI>(true);
            box = menu.GetComponent<BoxCollider>();
            menuStood = menu.transform.position;
            uiBounds = boundsOf(ui);
            if (box) { boxCenter = box.center; boxSize = box.size; }
            try
            {
                float step = gloves[0].transform.position.y - gloves[1].transform.position.y;
                // In front of the frame that the game's panel has.
                var frame = mirror.transform.parent.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r => r.name == "CosmeticMenu");
                float Depth(Vector3 at) => Vector3.Dot(at, front);
                float depth = Depth(gloves[0].transform.position);
                if (frame) depth = Mathf.Max(depth, Depth(frame.bounds.center) + Mathf.Abs(front.x) * frame.bounds.extents.x + Mathf.Abs(front.z) * frame.bounds.extents.z);
                // How far back the slot's own frame and icon lie.
                float deep = 0;
                var corners = new Vector3[4];
                foreach (var part in outfit.GetComponentsInChildren<Graphic>(true))
                {
                    part.rectTransform.GetWorldCorners(corners);
                    foreach (var corner in corners) deep = Mathf.Max(deep, Depth(outfit.transform.position) - Depth(corner));
                }
                menu.transform.position += front * (depth + deep + .012f - Depth(gloves[0].transform.position));
                var start = gloves[0].transform.position;
                Vector3 At(float column, float row) => start + right * column * step - Vector3.up * row * step;
                Middle = At(1, .5f);

                Material Paint(string name, Color color)
                {
                    var paint = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Sprites/Default")) { name = name, color = color };
                    if (paint.HasProperty("_BaseColor")) paint.SetColor("_BaseColor", color);
                    if (paint.HasProperty("_Smoothness")) paint.SetFloat("_Smoothness", .2f);
                    kept.Add(paint);
                    return paint;
                }
                Material rim = Paint("Mirror slots rim", new Color(.36f, .35f, .33f)), dark = Paint("Mirror slots back", new Color(.06f, .06f, .062f));
                // The outline goes around all of them together, so no plate lies on another.
                var areas = new[] { new RectInt(0, -2, 0, 4), new RectInt(0, -2, 1, 1), new RectInt(0, 2, 2, 0), new RectInt(1, 2, 1, 1) };
                bool Within(float x, float y, float edge) => areas.Any(a => x > a.x - edge && x < a.xMax + edge && y > a.y - edge && y < a.yMax + edge);
                const float Inner = .57f, Outer = .72f;
                float[] Cuts(IEnumerable<int> from) => from.SelectMany(n => new[] { n - Outer, n - Inner, n + Inner, n + Outer }).Distinct().OrderBy(n => n).ToArray();
                float[] across = Cuts(areas.SelectMany(a => new[] { a.x, a.xMax }).Distinct()), down = Cuts(areas.SelectMany(a => new[] { a.y, a.yMax }).Distinct());
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                var block = cube.GetComponent<MeshFilter>().sharedMesh;
                Object.DestroyImmediate(cube);
                List<CombineInstance> rims = new List<CombineInstance>(), backs = new List<CombineInstance>();
                for (int x = 1; x < across.Length; x++)
                    for (int y = 1; y < down.Length; y++)
                    {
                        float cx = (across[x] + across[x - 1]) / 2, cy = (down[y] + down[y - 1]) / 2;
                        bool inner = Within(cx, cy, Inner);
                        if (!inner && !Within(cx, cy, Outer)) continue;
                        float thick = inner ? .006f : .014f;
                        (inner ? backs : rims).Add(new CombineInstance
                        {
                            mesh = block,
                            transform = Matrix4x4.TRS(At(cx, cy) - start - front * (deep + (inner ? .011f : .003f) + thick / 2), Quaternion.LookRotation(front), new Vector3((across[x] - across[x - 1]) * step, (down[y] - down[y - 1]) * step, thick))
                        });
                    }
                foreach (var (blocks, paint) in new[] { (rims, rim), (backs, dark) })
                {
                    var plate = new GameObject("Mirror slots plate");
                    made.Add(plate);
                    plate.transform.position = start;
                    var mesh = new Mesh { name = "Mirror slots plate" };
                    kept.Add(mesh);
                    mesh.CombineMeshes(blocks.ToArray(), true, true);
                    plate.AddComponent<MeshFilter>().sharedMesh = mesh;
                    plate.AddComponent<MeshRenderer>().sharedMaterial = paint;
                }

                // The pictures of a head and a face are in the wrist menu.
                var wrist = Singleton<Player>.I ? Singleton<Player>.I.GetComponentsInChildren<WearableMenuSlot>(true) : new WearableMenuSlot[0];
                WearableMenuSlot New(string name, Vector3 at)
                {
                    var slot = Object.Instantiate(outfit.gameObject, outfit.transform.parent).GetComponent<WearableMenuSlot>();
                    made.Add(slot.gameObject);
                    slot.name = "slot " + name;
                    // The game's own three stand in a column by themselves.
                    (slot.TryGetComponent<LayoutElement>(out var layout) ? layout : slot.gameObject.AddComponent<LayoutElement>()).ignoreLayout = true;
                    slot.transform.position = at;
                    // What the player wears came along as a picture.
                    var shown = (RectTransform)AccessTools.Field(typeof(WearableMenuSlot), "uiModelPosition").GetValue(slot);
                    for (int c = shown.childCount - 1; c >= 0; c--) Object.DestroyImmediate(shown.GetChild(c).gameObject);
                    return slot;
                }
                Image Sign(WearableMenuSlot slot) => slot.GetComponentsInChildren<Image>(true).FirstOrDefault(image => image.name == "icon");
                WearableMenuSlot Same(ItemWearableDef.Slot what, int row, int icon)
                {
                    var slot = New(what.ToString(), At(0, row));
                    slot.slot = what;
                    var model = wrist.FirstOrDefault(s => s.slot == what);
                    var sign = Sign(slot);
                    if (sign) sign.sprite = model && Sign(model) ? Sign(model).sprite : Draw(icon);
                    return slot;
                }
                Head = Same(ItemWearableDef.Slot.Head, -2, 0);
                Face = Same(ItemWearableDef.Slot.Face, -1, 1);
                for (int i = 0; i < slots.Length; i++)
                {
                    var slot = New(Clothes.MixNames[i], At(places[i].x, places[i].y));
                    var mark = slots[i] = slot.gameObject.AddComponent<OutfitSlot>();
                    mark.Piece = i;
                    var store = new GameObject("Store");
                    store.transform.SetParent(slot.transform, false);
                    mark.Store = store.AddComponent<WearableSlot>();
                    mark.Store.slot = ItemWearableDef.Slot.Outfit;
                    var point = AccessTools.Field(typeof(WearableSlot), "wearPoint");
                    if (point.GetValue(mark.Store) == null) point.SetValue(mark.Store, new LocalPoint());
                    var place = (RectTransform)AccessTools.Field(typeof(WearableMenuSlot), "uiModelPosition").GetValue(slot);
                    mark.Art = new GameObject("Picture", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
                    mark.Art.rectTransform.SetParent(place, false);
                    mark.Art.raycastTarget = false;
                    mark.Art.enabled = false;
                    var sign = signs[i] = Sign(slot);
                    mark.Art.transform.position += Vector3.up * step * .05f;
                    // As small as the L and the R of the gloves.
                    float side = step / slot.transform.lossyScale.x;
                    if (sign)
                    {
                        sign.sprite = Draw(i);
                        sign.preserveAspect = true;
                        sign.rectTransform.localScale *= .74f;
                        sign.transform.position += Vector3.up * step * .05f;
                    }
                    var word = HubStyle.Label(slot.transform, 0, -side * .325f, side * .8f, side * .14f, words[i], side * .115f, new Color(.78f, .66f, 1), true);
                    word.transform.localPosition += slot.transform.InverseTransformVector(front * .002f);
                }

                var reach = uiBounds;
                foreach (var one in made.Where(m => m.GetComponent<WearableMenuSlot>()))
                    reach.Encapsulate(new Bounds(ui.transform.InverseTransformPoint(one.transform.position), Vector3.one * step * 1.2f / ui.transform.lossyScale.x));
                boundsOf(ui) = reach;
                if (box)
                {
                    var area = new Bounds(box.center, box.size);
                    foreach (var one in made.Where(m => m.GetComponent<WearableMenuSlot>())) area.Encapsulate(box.transform.InverseTransformPoint(one.transform.position + front * -.006f));
                    box.center = new Vector3(area.center.x, area.center.y, box.center.z);
                    box.size = new Vector3(area.size.x, area.size.y, box.size.z);
                }
                Listen();
                Debug.Log($"[Clothes] The mirror has {menu.GetComponentsInChildren<WearableMenuSlot>(true).Length} slots, {step:F3} apart, {deep:F3} deep, icons {wrist.Count(s => s.slot == ItemWearableDef.Slot.Head || s.slot == ItemWearableDef.Slot.Face)}, reach {reach.center:F1} {reach.size:F1}.");
            }
            catch { Dispose(); throw; }
        }

        // The game's menu asks all its slots where a thing fits, and each slot knows its menu.
        private void Listen()
        {
            AccessTools.Method(typeof(WearableMenu), "FindSlots").Invoke(menu, null);
            AccessTools.Method(typeof(WearableMenu), "Awake").Invoke(menu, null);
        }

        // A helmet, a mask, a shirt and trousers, for the empty slots.
        private Sprite Draw(int piece)
        {
            var art = Icon(piece);
            var sprite = Sprite.Create(art, new Rect(0, 0, art.width, art.height), new Vector2(.5f, .5f));
            kept.Add(art);
            kept.Add(sprite);
            return sprite;
        }
        private static Texture2D Icon(int piece)
        {
            const int side = 128, fine = 3;
            bool In(float x, float y)
            {
                float a = Mathf.Abs(x);
                bool Oval(float cx, float cy, float w, float h) => (x - cx) * (x - cx) / (w * w) + (y - cy) * (y - cy) / (h * h) < 1;
                if (piece == 2 || piece == 3) return y < .7f - a * .25f && !Oval(0, .78f, .2f, .2f) && (a < .45f && y > -.75f || a < .92f && y > .12f + (a - .45f) * .35f && y < .82f - a * .45f);
                if (piece > 3) return y > -.85f && y < .85f && a < .38f + (.85f - y) * .1f && (y > .32f || a > .05f + (.32f - y) * .06f) && !(y > .62f && y < .67f);
                if (piece == 0) return Oval(0, -.2f, .78f, .85f) && y > -.12f || a < .88f && y > -.3f && y < -.17f || a > .56f && a < .7f && y > -.7f && y <= -.3f;
                return Oval(0, .05f, .62f, .85f) && !(Oval(.27f, .2f, .17f, .13f) || Oval(-.27f, .2f, .17f, .13f)) && !(a < .24f && y > -.42f && y < -.36f) && !(a < .24f && y > -.56f && y < -.5f);
            }
            var dots = new Color32[side * side];
            for (int i = 0; i < dots.Length; i++)
            {
                int hits = 0;
                for (int f = 0; f < fine * fine; f++)
                    if (In(((i % side) + (f % fine + .5f) / fine) / side * 2 - 1, ((i / side) + (f / fine + .5f) / fine) / side * 2 - 1)) hits++;
                dots[i] = new Color32(255, 255, 255, (byte)(255 * hits / (fine * fine)));
            }
            var icon = new Texture2D(side, side, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            icon.SetPixels32(dots);
            icon.Apply(true);
            return icon;
        }

        private static string In(Storable item) => item && item.TryGetComponent<OutfitShirt>(out var shirt) ? shirt.Id : null;

        internal void Update()
        {
            for (int i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                var item = slot.Store.Occupied ? slot.Store.Storage.storable : null;
                if (item != held[i])
                {
                    // It is out again, and counts among the twelve.
                    if (held[i] && !held[i].IsInStorage) OutfitStash.Note(held[i].GetComponent<Interactable>());
                    held[i] = item;
                }
                // The shirt stays here when the Hub closes. The slot remembers its outfit.
                if (item && !item.TryGetComponent<DoNotAutoStore>(out _)) DoNotAutoStore.AddTo(item.gameObject);
                string id = In(item), wanted = Clothes.MixOf(i);
                if (id != known[i]) { Clothes.SetMix(i, id); known[i] = id; }
                else if (wanted != known[i])
                {
                    held[i] = null;
                    if (item) { slot.Store.RemoveFromSlot(null); Object.Destroy(item.gameObject); }
                    if (wanted != null)
                    {
                        held[i] = OutfitStash.Make(wanted, slot.transform.position, slot.transform.rotation).GetComponent<Storable>();
                        slot.Store.Store(held[i], false, true);
                    }
                    known[i] = wanted;
                }
            }
            // An empty slot shows what comes from the outfit this player wears, but fainter. One a frame, because each has to be unpacked.
            string worn = Clothes.Wearing ?? Clothes.MineId;
            for (int i = 0; i < slots.Length; i++)
            {
                string id = known[i] ?? (Clothes.HasPiece(worn, i) ? worn : null);
                var color = new Color(1, 1, 1, known[i] == null ? .4f : 1);
                if (slots[i].Art.color != color) slots[i].Art.color = color;
                if (id == drawn[i]) continue;
                drawn[i] = id;
                Show(i, id);
                break;
            }
        }

        private void Show(int i, string id)
        {
            var art = slots[i].Art;
            if (art.texture) Object.Destroy(art.texture);
            art.texture = id == null ? null : Clothes.PieceArt(id, i);
            art.enabled = art.texture;
            if (signs[i]) signs[i].enabled = !art.enabled;
            if (!art.enabled) return;
            var room = ((RectTransform)art.transform.parent).rect.size * .86f;
            float shape = art.texture.width / (float)art.texture.height;
            art.rectTransform.sizeDelta = new Vector2(Mathf.Min(room.x, room.y * shape), Mathf.Min(room.y, room.x / shape));
        }

        public void Dispose()
        {
            foreach (var slot in slots) if (slot && slot.Art && slot.Art.texture) Object.Destroy(slot.Art.texture);
            foreach (var thing in made) if (thing) Object.DestroyImmediate(thing);
            foreach (var thing in kept) if (thing) Object.Destroy(thing);
            if (!menu) return;
            menu.transform.position = menuStood;
            if (ui) boundsOf(ui) = uiBounds;
            if (box) { box.center = boxCenter; box.size = boxSize; }
            Listen();
        }
    }
}
