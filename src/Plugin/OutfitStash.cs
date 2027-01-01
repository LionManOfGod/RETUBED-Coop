using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Serialization;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // A folded shirt that shows the outfit its number stands for.
    internal sealed class OutfitShirt : MonoBehaviour
    {
        private static readonly Dictionary<string, (Material Cloth, int Users)> cloths = new Dictionary<string, (Material, int)>();
        private string shown;
        private float next;
        internal string Id { get; private set; }
        // On a copy of a shirt that another PC has.
        internal int? Seed;

        private void Start() => Look();
        private void Update() { if (Time.unscaledTime >= next) Look(); }
        private void Look()
        {
            next = Time.unscaledTime + 1.5f;
            if (Seed is { } seed) Show(Clothes.BySeed(seed));
            else if (TryGetComponent<SerializableObjectRoot>(out var root)) Show(Clothes.BySeed(root.InstanceSeed));
        }

        internal void Show(string id)
        {
            Id = id;
            // An outfit that this player did not approve lies there as a blank shirt.
            string wanted = id == null ? Seed.HasValue ? "" : null : Clothes.MayShow(id) ? id : "";
            if (wanted == shown) return;
            var pile = GetComponentInChildren<MeshRenderer>(true);
            if (!pile) return;
            Material cloth = null;
            if (wanted != null)
            {
                try
                {
                    cloth = cloths.TryGetValue(wanted, out var known) ? known.Cloth : GuideShirt.FoldFor(wanted == "" ? null : wanted);
                    cloths[wanted] = (cloth, known.Users + 1);
                }
                catch (Exception error) { Debug.LogWarning("[Clothes] Cannot show an outfit: " + error.Message); return; }
            }
            pile.sharedMaterial = cloth ? cloth : GuideShirt.UsualFold;
            Leave();
            shown = wanted;
        }

        private void Leave()
        {
            if (shown == null || !cloths.TryGetValue(shown, out var known)) return;
            if (known.Users > 1) cloths[shown] = (known.Cloth, known.Users - 1);
            else { cloths.Remove(shown); GuideShirt.Drop(known.Cloth); }
        }
        private void OnDestroy() => Leave();
    }

    // The outfits this player has, in a copy of the game's own stash. Taking one out leaves it in there.
    internal sealed class OutfitStash
    {
        internal const int MostOut = 12;
        private static readonly List<Interactable> taken = new List<Interactable>(); // The oldest first.
        internal static bool IsOut(Interactable item) => taken.Contains(item);
        internal static int Out => taken.Count;
        internal static HubLoans Loans;
        internal static SharedItems Shared;

        private static T Get<T>(InVentO from, string name) => (T)AccessTools.Field(typeof(InVentO), name).GetValue(from);
        private readonly GameObject root;
        private readonly GridStorage grid;
        private readonly Animator animator;
        private readonly Canvas canvas;
        private readonly Button left, right;
        private readonly Volume place;
        private readonly RectTransform sign;
        private readonly TextMeshProUGUI note;
        private readonly Dictionary<string, Storable> inside = new Dictionary<string, Storable>();
        private static readonly System.Random random = new System.Random();
        private bool open;
        private int page, filled = -1, fits;

        internal GridStorage Grid => grid;
        internal Transform Front => root.transform;
        internal bool TrialOpen;
        internal int Pages { get; private set; } = 1;
        internal bool Ready => open && filled == page && inside.Count == Page(Ids()).Count;
        internal string[] Shown => inside.Keys.ToArray();

        // The corner is on the wall, at the height of the floor.
        internal OutfitStash(InVentO model, Vector3 corner, Vector3 front, Vector3 aside)
        {
            var hidden = new GameObject("Outfit stash");
            hidden.SetActive(false);
            // Nothing in the copy may start before the script that knows this player's real stash is gone.
            root = Object.Instantiate(model.gameObject, hidden.transform);
            root.name = "Outfit stash";
            var brain = root.GetComponent<InVentO>();
            grid = Get<GridStorage>(brain, "grid");
            animator = Get<Animator>(brain, "animator");
            canvas = Get<Canvas>(brain, "canvas");
            left = Get<Button>(brain, "buttonPageLeft");
            right = Get<Button>(brain, "buttonPageRight");
            place = Get<Volume>(brain, "openVolume");
            var spot = Get<LocalPoint>(brain, "gridPos");
            foreach (var off in new[] { "overflowLabel", "debugMenu", "pageMarker", "pageDotTemplate", "overflowPageDotTemplate", "loadingWheel" }) Get<GameObject>(brain, off)?.SetActive(false);
            Object.DestroyImmediate(brain);
            grid.transform.localPosition = spot.localPosition;
            grid.transform.localScale = spot.localScale;
            // The page of the real one that was open came along.
            foreach (var item in grid.GetComponentsInChildren<Storable>(true)) Object.DestroyImmediate(item.gameObject);
            left.onClick = new Button.ButtonClickedEvent();
            right.onClick = new Button.ButtonClickedEvent();
            left.onClick.AddListener(() => Turn(-1));
            right.onClick.AddListener(() => Turn(1));
            grid.onPlayerStoreOrRemove = Moved;
            grid.canPlayerAddItems = grid.canPlayerRemoveItems = false;
            grid.gameObject.SetActive(false);

            var looks = Vector3.ProjectOnPlane(-canvas.transform.forward, Vector3.up).normalized;
            root.transform.SetParent(null, false);
            root.transform.rotation = Quaternion.FromToRotation(looks, front) * root.transform.rotation;
            root.transform.position = corner;
            root.SetActive(true);
            canvas.gameObject.SetActive(false);
            Object.Destroy(hidden);
            // Its back goes to the wall, its left side to the corner and its foot on the floor.
            var bounds = root.GetComponentsInChildren<MeshRenderer>().Where(r => !r.transform.IsChildOf(grid.transform)).Select(r => r.bounds).ToArray();
            var all = bounds[0];
            foreach (var one in bounds) all.Encapsulate(one);
            float Least(Vector3 way) => Vector3.Dot(all.center, way) - Mathf.Abs(way.x) * all.extents.x - Mathf.Abs(way.z) * all.extents.z;
            root.transform.position += front * (Vector3.Dot(corner, front) + .02f - Least(front)) + aside * (Vector3.Dot(corner, aside) - Least(aside)) + Vector3.up * (corner.y - all.min.y);
            Debug.Log($"[Clothes] The outfit stash is {all.size:F2} and stands at {root.transform.position:F2}.");

            sign = HubStyle.Screen("Outfit stash sign");
            sign.sizeDelta = new Vector2(1000, 170);
            sign.localScale = Vector3.one * .0014f;
            var middle = corner + aside * (all.size.x * Mathf.Abs(aside.x) + all.size.z * Mathf.Abs(aside.z)) / 2;
            sign.SetPositionAndRotation(middle + front * .06f + Vector3.up * (all.size.y + .17f), Quaternion.LookRotation(-front));
            HubStyle.Label(sign, 0, 36, 940, 80, "OUTFITS", 62, Color.white, true);
            note = HubStyle.Label(sign, 0, -38, 940, 70, "", 32, HubStyle.Soft);
            note.textWrappingMode = TextWrappingModes.Normal;
        }

        private static List<string> Ids() => Clothes.Saved.ToList();
        private List<string> Page(List<string> ids) => fits == 0 ? ids.Take(1).ToList() : ids.Skip(page * fits).Take(fits).ToList();

        internal void Turn(int by) { page = Mathf.Clamp(page + by, 0, Pages - 1); }

        internal void Update()
        {
            Prune();
            var player = Singleton<Player>.I;
            if (!player || !player.Head) return;
            var head = player.Head.position;
            bool near = TrialOpen || (open ? place.DistanceToPoint(head) < 1f : place.ContainsPoint(head));
            var ids = Ids();
            Pages = Mathf.Max(1, fits == 0 ? 1 : (ids.Count + fits - 1) / fits);
            page = Mathf.Clamp(page, 0, Pages - 1);
            string text = ids.Count == 0 ? "Outfits you create or get from other players are kept here." :
                "Take one out and put it on. It stays in here too." + (Pages > 1 ? $"  Page {page + 1} / {Pages}" : "");
            if (note.text != text) note.text = text;
            if (near != open)
            {
                open = near;
                animator.SetBool("Open", open);
                canvas.gameObject.SetActive(open);
                grid.gameObject.SetActive(open);
                if (!open) Empty();
            }
            if (!open) return;
            left.interactable = page > 0;
            right.interactable = page < Pages - 1;
            var wanted = Page(ids);
            if (filled != page || inside.Keys.Any(id => !wanted.Contains(id)))
            {
                Empty();
                filled = page;
            }
            grid.canPlayerRemoveItems = true;
            // One a frame, because each has to be printed.
            string missing = wanted.FirstOrDefault(id => !inside.ContainsKey(id));
            if (missing != null) Fill(missing);
        }

        private void Empty()
        {
            grid.canPlayerRemoveItems = false;
            inside.Clear();
            grid.RestoreState(new GridStorage.SavedState { gridSize = InventoryManager.InventoryGridSize, items = new List<GridStorage.SavedState.SavedItem>() });
            filled = -1;
        }

        internal static GameObject Make(string id, Vector3 at, Quaternion turn)
        {
            var made = Items.SpawnItem(GuideShirt.OwnItem, at, turn);
            made.GetComponent<SerializableObjectRoot>().InstanceSeed = OutfitList.Seed(id, random.Next());
            made.GetComponent<OutfitShirt>().Show(id);
            // The stash keeps the outfit, so this shirt need not go home when the Hub closes.
            DoNotAutoStore.AddTo(made);
            made.GetComponent<DoNotAutoStore>().DeleteOnGrab = false;
            return made;
        }

        internal static void Note(Interactable item)
        {
            if (!item || taken.Contains(item)) return;
            if (!item.TryGetComponent<DoNotAutoStore>(out _)) DoNotAutoStore.AddTo(item.gameObject);
            item.GetComponent<DoNotAutoStore>().DeleteOnGrab = false;
            taken.Add(item);
        }

        // One that lies somewhere else. It counts among the twelve.
        internal static GameObject PutOut(string id, Vector3 at, Quaternion turn)
        {
            var made = Make(id, at, turn);
            taken.Add(made.GetComponent<Interactable>());
            return made;
        }

        private void Fill(string id)
        {
            var made = Make(id, grid.transform.position, grid.transform.rotation);
            var item = made.GetComponent<Storable>();
            if (fits == 0)
            {
                var one = item.GetGridSize();
                var all = InventoryManager.InventoryGridSize;
                fits = Mathf.Max(1, Mathf.Max(all.x / one.x * (all.y / one.y), all.x / one.y * (all.y / one.x)));
                Debug.Log($"[Clothes] An outfit takes {one} of {all}, {fits} a page.");
            }
            if (grid.DumpStore(item, false, 0, 0)) { inside[id] = item; return; }
            // Less fits than it should.
            Object.Destroy(made);
            fits = Mathf.Max(1, inside.Count);
        }

        // Somebody took one out. The next frames put another in its place.
        private void Moved()
        {
            foreach (var pair in inside.ToArray())
            {
                if (pair.Value && pair.Value.IsInStorage) continue;
                inside.Remove(pair.Key);
                if (!pair.Value || !pair.Value.TryGetComponent<Interactable>(out var item)) continue;
                taken.Add(item);
                Debug.Log($"[Clothes] Took out outfit {OutfitList.Code(pair.Key)}. out={taken.Count}");
            }
        }

        // More than twelve at a time: the one that was taken out first goes.
        private static void Prune()
        {
            foreach (var item in taken.ToArray())
            {
                if (!item) { taken.Remove(item); continue; }
                if (!item.TryGetComponent<Storable>(out var place) || !place.IsInStorage) continue;
                // Worn or kept, so it is this player's like any other thing.
                if (item.TryGetComponent<DoNotAutoStore>(out var mark)) Object.Destroy(mark);
                taken.Remove(item);
            }
            int over = taken.Count - MostOut;
            foreach (var item in taken.ToArray())
            {
                if (over <= 0) return;
                if (item.Root.IsBeingHeld) continue;
                over--;
                // The host's game has it. It comes back first.
                if (Loans != null && Loans.Away(item)) { Loans.AskBack(item); continue; }
                if (Shared != null && Shared.RegisteredItem(item)) Shared.ConsumeAssembly(item);
                taken.Remove(item);
                item.gameObject.SetActive(false);
                Object.Destroy(item.gameObject);
                Debug.Log("[Clothes] More than twelve outfits are out. The oldest is gone.");
            }
        }

        internal void Dispose()
        {
            taken.Clear();
            if (root) Object.Destroy(root);
            if (sign) Object.Destroy(sign.gameObject);
        }
    }
}
