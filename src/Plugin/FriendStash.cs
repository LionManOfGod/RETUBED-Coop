using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace RetubedCoop
{
    // Another player's stash, in a copy of the game's own machine. What is in it comes from its owner's
    // game while somebody stands in front of it, and every item that goes in or out is asked for there.
    internal sealed class FriendStash
    {
        private static T Get<T>(InVentO from, string name) => (T)AccessTools.Field(typeof(InVentO), name).GetValue(from);

        private readonly PoseSession session;
        private readonly ulong owner;
        private readonly Func<Interactable, bool> borrowed;
        private readonly GameObject root;
        private readonly GridStorage grid;
        private readonly Animator animator;
        private readonly Canvas canvas;
        private readonly Button left, right;
        private readonly GameObject wheel;
        private readonly Volume place;
        private List<GridStorage.SavedState.SavedItem> known = new List<GridStorage.SavedState.SavedItem>();
        private readonly Queue<(StationDesk.ChangeOf Change, List<GridStorage.SavedState.SavedItem> Out)> changes = new Queue<(StationDesk.ChangeOf, List<GridStorage.SavedState.SavedItem>)>();
        private Awaitable loading;
        private bool open, asking, changing, reload;
        private int page, loaded = -1, tries;
        private uint seen;
        private long nextAsk, nextTry;

        internal string Note { get; private set; } = "";
        internal bool Ready => open && loaded == page && loading == null && !asking && !changing && changes.Count == 0;
        internal GridStorage Grid => grid;
        internal Transform Front => root.transform;
        internal int PageCount { get; private set; }

        // A copy without the part that knows this player's own stash.
        internal static GameObject Template(InVentO stash, Transform hidden)
        {
            var copy = UnityEngine.Object.Instantiate(stash.gameObject, hidden);
            copy.name = "Friend's stash";
            return copy;
        }

        internal FriendStash(GameObject template, PoseSession session, ulong owner, Vector3 at, Quaternion turn, Transform parent, Func<Interactable, bool> borrowed)
        {
            this.session = session;
            this.owner = owner;
            this.borrowed = borrowed;
            // The template's parent is off, so nothing in the copy starts before the game's own script is gone.
            root = UnityEngine.Object.Instantiate(template, template.transform.parent);
            var brain = root.GetComponent<InVentO>();
            grid = Get<GridStorage>(brain, "grid");
            animator = Get<Animator>(brain, "animator");
            canvas = Get<Canvas>(brain, "canvas");
            left = Get<Button>(brain, "buttonPageLeft");
            right = Get<Button>(brain, "buttonPageRight");
            wheel = Get<GameObject>(brain, "loadingWheel");
            place = Get<Volume>(brain, "openVolume");
            var spot = Get<LocalPoint>(brain, "gridPos");
            foreach (var off in new[] { "overflowLabel", "debugMenu", "pageMarker", "pageDotTemplate", "overflowPageDotTemplate" }) Get<GameObject>(brain, off)?.SetActive(false);
            wheel.SetActive(false);
            UnityEngine.Object.DestroyImmediate(brain);
            grid.transform.localPosition = spot.localPosition;
            grid.transform.localScale = spot.localScale;
            left.onClick = new Button.ButtonClickedEvent();
            right.onClick = new Button.ButtonClickedEvent();
            left.onClick.AddListener(() => Turn(-1));
            right.onClick.AddListener(() => Turn(1));
            grid.onPlayerStoreOrRemove = Moved;
            grid.canPlayerAddItems = grid.canPlayerRemoveItems = false;
            grid.gameObject.SetActive(false);
            canvas.gameObject.SetActive(false);
            root.transform.SetParent(parent, false);
            root.transform.SetPositionAndRotation(at, turn);
            root.SetActive(true);
        }

        internal void Turn(int by)
        {
            if (!Ready && loading != null) return;
            page = Mathf.Clamp(page + by, 0, Mathf.Max(0, PageCount - 1));
            nextAsk = 0;
        }

        internal void Update(Player player, long now, bool force = false)
        {
            if (!(session.CardOf(owner) is { } card)) return;
            string who = session.NameOf(owner) ?? "This player";
            var head = player.Head.position;
            bool near = force || (open ? place.DistanceToPoint(head) < 1f : place.ContainsPoint(head));
            PageCount = card.Pages;
            if (near != open)
            {
                open = near;
                animator.SetBool("Open", open);
                canvas.gameObject.SetActive(open);
                nextAsk = 0;
                if (!open) { grid.canPlayerAddItems = grid.canPlayerRemoveItems = false; Note = ""; }
            }
            if (loading != null)
            {
                if (!loading.IsCompleted) return;
                loading = null;
                wheel.SetActive(false);
                foreach (var item in Inside()) Mark(item);
                known = grid.SaveState().items;
                loaded = page;
                if (open) grid.gameObject.SetActive(true);
            }
            Send(now);
            if (!open)
            {
                if (loaded >= 0 && changes.Count == 0 && !changing)
                {
                    grid.gameObject.SetActive(false);
                    grid.ClearAllStored();
                    known.Clear();
                    loaded = -1;
                }
                return;
            }
            if (page >= PageCount) page = Mathf.Max(0, PageCount - 1);
            left.interactable = page > 0;
            right.interactable = page < PageCount - 1;
            bool may = card.Allows(Sharing.Stash, session.Station), ready = loaded == page && !reload;
            grid.canPlayerRemoveItems = may && ready;
            // Something that belongs to somebody else cannot be given away.
            grid.canPlayerAddItems = may && ready && page < card.Open && !Lent(player.LeftInteractionHand) && !Lent(player.RightInteractionHand);
            if (nextTry == 0 && !asking) Note = (PageCount > 1 ? $"Page {page + 1} / {PageCount}.  " : "") + (may ? "You can use this stash." : "Look only.");
            if (asking || changing || changes.Count != 0 || now < nextAsk || !reload && loaded == page && seen == card.Revision) return;
            Ask(card.Revision, who, now);
        }

        private bool Lent(InteractionHand hand)
        {
            var held = hand ? hand.HoldingInteractable : null;
            return held && (held.GetComponent<DoNotAutoStore>() || borrowed != null && borrowed(held));
        }

        private void Ask(uint revision, string who, long now)
        {
            int wanted = page;
            asking = session.Call(owner, new[] { StationDesk.Page, (byte)wanted }, answer =>
            {
                asking = false;
                if (!root || !open || wanted != page || changing || changes.Count != 0) return;
                try
                {
                    if (answer == null || answer[0] != StationDesk.Ok) throw new InvalidOperationException(answer == null ? "no answer" : "code " + answer[0]);
                    var state = StationDesk.Hear<GridStorage.SavedState>(answer);
                    state.items = (state.items ?? known).Where(StationDesk.Sound).ToList();
                    state.gridSize = InventoryManager.InventoryGridSize;
                    seen = revision;
                    bool same = !reload && loaded == wanted && state.items.Select(StationDesk.Key).OrderBy(k => k).SequenceEqual(known.Select(StationDesk.Key).OrderBy(k => k));
                    reload = false;
                    if (same) return;
                    grid.canPlayerAddItems = grid.canPlayerRemoveItems = false;
                    grid.gameObject.SetActive(false);
                    wheel.SetActive(true);
                    loading = grid.RestoreStateAsync(state);
                }
                catch (Exception error)
                {
                    Note = who + "'s stash did not answer. Trying again.";
                    nextAsk = PresencePlugin.Clock + 2500;
                    Debug.LogWarning("[Station] Could not read a stash page. " + error.Message);
                }
            }, now);
            nextAsk = now + 400;
        }

        private IEnumerable<GameObject> Inside() => grid.GetStored().Where(s => s).Select(s => s.gameObject);

        // The game would put what lies in here into this player's own save when the Hub closes.
        private static void Mark(GameObject item)
        {
            foreach (var part in item.GetComponentsInChildren<SerializableObjectRoot>(true).Select(r => r.gameObject).Append(item).Distinct())
            {
                DoNotAutoStore.AddTo(part);
                part.GetComponent<DoNotAutoStore>().DeleteOnGrab = false;
            }
        }

        // This player put something in or took something out.
        private void Moved()
        {
            if (loading != null || loaded < 0) return;
            var now = grid.SaveState().items;
            var had = known.ToDictionary(StationDesk.Key, i => i, null);
            var has = new HashSet<uint>(now.Select(StationDesk.Key));
            var change = new StationDesk.ChangeOf { Page = loaded };
            var gone = known.Where(i => !has.Contains(StationDesk.Key(i))).ToList();
            change.Out.AddRange(gone.Select(StationDesk.Key));
            change.In.AddRange(now.Where(i => !had.ContainsKey(StationDesk.Key(i))));
            known = now;
            if (change.Out.Count == 0 && change.In.Count == 0) return;
            foreach (var item in Inside()) Mark(item);
            changes.Enqueue((change, gone));
        }

        private void Send(long now)
        {
            if (changing || changes.Count == 0 || now < nextTry) return;
            var (change, gone) = changes.Peek();
            changing = session.Call(owner, StationDesk.Say(StationDesk.Change, StationDesk.Json(change)), answer =>
            {
                changing = false;
                if (answer != null && answer[0] == StationDesk.Busy && tries++ < 12) { nextTry = PresencePlugin.Clock + 300; return; }
                tries = 0;
                nextTry = 0;
                changes.Dequeue();
                Settle(change, gone, answer);
            }, now);
            // Its owner has left, and the stash with them.
            if (!changing) { changes.Dequeue(); Settle(change, gone, new[] { StationDesk.No }); }
        }

        private void Settle(StationDesk.ChangeOf change, List<GridStorage.SavedState.SavedItem> gone, byte[] answer)
        {
            var into = new HashSet<int>(change.In.SelectMany(StationDesk.Seeds));
            var from = new HashSet<int>(gone.SelectMany(StationDesk.Seeds));
            var mine = change.In.Where(i => !StationDesk.Seeds(i).Any(from.Contains)).ToList();
            var taken = new HashSet<int>(from.Where(s => !into.Contains(s)));
            if (answer != null && answer[0] == StationDesk.Ok)
            {
                foreach (var part in Out(taken)) if (part.TryGetComponent<DoNotAutoStore>(out var mark)) UnityEngine.Object.Destroy(mark);
                Reclaims.Took(taken);
                TakenItems.Home(gone.Where(i => StationDesk.Seeds(i).Any(taken.Contains)).SelectMany(i => ItemParts.Seeds(ItemParts.Json(i.contents))));
            }
            else
            {
                // Without an answer it may have happened, so it exists only once: with the owner, who can also get it back.
                Debug.LogWarning($"[Station] The stash's owner {(answer == null ? "did not answer" : "said no: " + answer[0])}. out={gone.Count} in={mine.Count}");
                foreach (var part in Out(taken).ToArray())
                {
                    var item = part.GetComponent<Interactable>();
                    if (item && item.Root.IsBeingHeld) item.Root.ForceDrop();
                    part.SetActive(false);
                    UnityEngine.Object.Destroy(part);
                }
                reload = true;
                nextAsk = 0;
                Note = answer == null ? "No answer. Look under Get back in the co-op settings." : answer[0] == StationDesk.Full ? "There is no room for that." : "Their game said no.";
                nextTry = PresencePlugin.Clock + 1500;
                if (answer != null) { foreach (var item in mine) OwnSaves.Store(Guid.NewGuid(), item.contents); return; }
            }
            if (mine.Count != 0)
            {
                string old = Sharing.With;
                Sharing.With = "With " + (session.NameOf(owner) ?? "another player");
                foreach (var item in mine) TakenItems.Add(item.contents, false);
                Sharing.With = old;
            }
            if (OwnSaves.Active) HubLoans.Forget();
        }

        private IEnumerable<GameObject> Out(HashSet<int> seeds)
        {
            if (seeds.Count == 0) return Enumerable.Empty<GameObject>();
            var inside = new HashSet<GameObject>(Inside());
            return UnityEngine.Object.FindObjectsByType<SerializableObjectRoot>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(r => seeds.Contains(r.InstanceSeed) && !inside.Contains(r.gameObject)).Select(r => r.gameObject);
        }

        internal void Dispose()
        {
            // What was on its way is decided by nobody now.
            while (changes.Count != 0) { var (change, gone) = changes.Dequeue(); if (root) Settle(change, gone, changing ? null : new[] { StationDesk.No }); changing = false; }
            if (root) UnityEngine.Object.Destroy(root);
        }
    }
}
