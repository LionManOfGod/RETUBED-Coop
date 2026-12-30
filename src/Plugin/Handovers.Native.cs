using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Some things act on the level when a guest uses them: a capsule, a coin, a
    // grenade, a fuel cell. The guest's game does the handling. The host's does the rest.
    internal sealed partial class Handovers
    {
        private const byte Used = 205, Blown = 206, Broken = 207, Paid = 208, Asked = 209, Shown = 210;
        private const byte Scoop = 16, Yours = 32, HandBits = 7;
        private static Handovers active;
        private readonly Harmony native = new Harmony("lionmanofgod.coop.handovers");
        private readonly bool wide;
        // Set while the game opens a box here, so that its contents are shared again.
        private static List<GameObject> unboxed;
        private static bool crushing, restoring;
        internal SharedAtms Atms;
        internal int UsedHere { get; private set; }
        internal int Did { get; private set; }
        internal bool Breaking => breaking.Count != 0;
        // Null while guests still show items by gesture.
        internal Action<ulong, Side, Func<ItemDef, bool>, long> Asks => wide && !guest ? AskFor : null;

        private void PatchNative()
        {
            active = this;
            void Patch(Type type, string name, string prefix = null, string postfix = null, string finalizer = null, Type[] args = null)
            {
                HarmonyMethod Hook(string n) => n == null ? null : new HarmonyMethod(typeof(Handovers), n);
                native.Patch(AccessTools.Method(type, name, args) ?? throw new MissingMethodException(type.Name, name),
                    prefix: Hook(prefix), postfix: Hook(postfix), finalizer: Hook(finalizer));
            }
            native.Patch(AccessTools.Method(typeof(TechGrenade), "Activate"), postfix: new HarmonyMethod(typeof(Charge), nameof(Charge.Started)));
            Patch(typeof(TippyTerminal), "Update", nameof(BeforeTerminal));
            Patch(typeof(TippyTerminal), "UpdatePhys", nameof(BeforeTerminalPhysics));
            Patch(typeof(TippyTerminal), "SpawnRoundForSelectedLoadable", nameof(BeforeDispense), null, nameof(AfterDispense));
            Patch(typeof(TippyTerminal), "RoundSelectorKnobIncrement", null, nameof(AfterKnobUp));
            Patch(typeof(TippyTerminal), "RoundSelectorKnobDecrement", null, nameof(AfterKnobDown));
            Patch(typeof(Items), "SpawnItem", null, nameof(Spawned), null, new[] { typeof(ItemDef), typeof(Vector3), typeof(Quaternion) });
            if (!guest) return;
            Patch(typeof(PowerupCapsule), "Crush", nameof(BeforeCrush), null, nameof(AfterCrush));
            Patch(typeof(StatusEffectCollection), "AddEffect", nameof(HereOnly));
            Patch(typeof(StatusEffectCollection), "Clear", nameof(HereOnly));
            Patch(typeof(HandGrenade), "Explode", nameof(BeforeBlast));
            Patch(typeof(TechGrenade), "Explode", nameof(BeforeBlast));
            Patch(typeof(SimpleDestructible), "Destruct", nameof(BeforeBreak));
            Patch(typeof(CoinSlot), "Deposit", nameof(BeforeDeposit), null, nameof(AfterDeposit));
            Patch(typeof(CoinSlot), "DepositAnim", nameof(BeforeCoinGoes));
            Patch(typeof(StoreBox), "Open", nameof(BeforeOpen), null, nameof(AfterOpen));
            Patch(typeof(EventTracker), "Track", nameof(NotBoughtAgain));
        }

        private void UnpatchNative()
        {
            native.UnpatchSelf();
            if (active == this) active = null;
        }

        private void Tell(byte command, Interactable item, byte[] body)
        {
            var data = new byte[HeaderSize + body.Length];
            data[PoseSize] = command;
            if (item && mine.TryGetValue(item, out var entry)) entry.Gift.ToByteArray().CopyTo(data, GiftAt);
            body.CopyTo(data, HeaderSize);
            receipts.Enqueue((Guid.NewGuid(), data));
        }

        // Sends the whole item with what happened to it. It is gone here.
        private void Spend(byte command, Interactable item)
        {
            var data = Write(item, command, item.Rigidbody ? item.Rigidbody.linearVelocity : Vector3.zero);
            bool own = hub && !Borrowed(item);
            if (data != null)
            {
                if (mine.TryGetValue(item, out var entry)) entry.Gift.ToByteArray().CopyTo(data, GiftAt);
                receipts.Enqueue((Guid.NewGuid(), data));
            }
            mine.Remove(item);
            if (item.Root.IsBeingHeld) item.Root.ForceDrop();
            Remove(Everything(item));
            if (own) HubLoans.Forget();
        }

        private bool OnItsWay(Interactable item) => item && mine.TryGetValue(item, out var entry) && entry.Loan != Guid.Empty;

        // The effect belongs to the host's copy of this player. In the Hub nobody
        // keeps count, and the game simply runs.
        private static void BeforeCrush(PowerupCapsule __instance)
        {
            if (active == null || active.hub) return;
            crushing = true;
            if (__instance.TryGetComponent<SerializableObjectRoot>(out var root) && active.shared.Catalog.TryGetId(root.ItemDef.GetAsset(), out uint content))
                active.Tell(Used, __instance.GetComponent<Interactable>(), BitConverter.GetBytes(content));
            active.UsedHere++;
        }
        private static void AfterCrush() => crushing = false;
        private static bool HereOnly() => !crushing;

        private static bool BeforeBlast(Component __instance)
        {
            if (active == null || !__instance.TryGetComponent<Interactable>(out var item)) return true;
            // The host has this one already and its copy goes off there.
            if (!active.OnItsWay(item)) { active.Spend(Blown, item); active.UsedHere++; }
            else __instance.gameObject.SetActive(false);
            return false;
        }

        private static bool BeforeBreak(SimpleDestructible __instance)
        {
            var item = active == null ? null : __instance.GetComponentInParent<Interactable>();
            if (!item || !active.mine.ContainsKey(item)) return true;
            if (!active.OnItsWay(item)) { active.Spend(Broken, item); active.UsedHere++; }
            return false;
        }

        // Locks and cash machines are the host's. Any other slot stays the game's own.
        private static bool Known(CoinSlot slot, out byte kind, out uint id)
        {
            kind = 0;
            id = 0;
            if (active == null) return false;
            int gate = active.doors?.LockIndex(slot) ?? -1;
            if (gate >= 0) { id = (uint)gate; return true; }
            kind = 1;
            return active.Atms != null && active.Atms.Find(slot, out id);
        }

        // The slot swallows the coin here. The host counts it.
        private static void BeforeDeposit(CoinSlot __instance, out Action<ItemMoneyDef> __state)
        {
            __state = __instance.onDeposit;
            if (Known(__instance, out _, out _)) __instance.onDeposit = null;
        }
        private static void AfterDeposit(CoinSlot __instance, Action<ItemMoneyDef> __state) => __instance.onDeposit = __state;

        private static void BeforeCoinGoes(CoinSlot __instance, GameObject __0)
        {
            if (active == null || !__0 || !__0.TryGetComponent<Interactable>(out var coin) || !__0.TryGetComponent<SerializableObjectRoot>(out var root) ||
                !active.shared.Catalog.TryGetId(root.ItemDef.GetAsset(), out uint content)) return;
            if (!Known(__instance, out byte kind, out uint id)) return;
            var data = new byte[13];
            data[0] = kind;
            PosePacket.Write(data, 1, id);
            PosePacket.Write(data, 5, content);
            BitConverter.GetBytes(Seed(__0)).CopyTo(data, 9);
            active.Tell(Paid, coin, data);
            active.UsedHere++;
            bool own = active.hub && !active.Borrowed(coin);
            active.mine.Remove(coin);
            coin.gameObject.AddComponent<DoNotAutoStore>();
            if (own) HubLoans.Forget();
        }

        // Whether the game's own slot may take what touches it on a guest's side.
        internal static bool TakesCoin(Rigidbody body) => active != null && active.guest && body && active.session.CanLend &&
            (body.TryGetComponent<MultiGrabInstance>(out var stack) ? stack.children.Count != 0 && Ready(stack.children[0].interactable) :
            body.TryGetComponent<Interactable>(out var coin) && Ready(coin));

        // As on the host, a coin that nobody holds is no payment.
        private static bool Ready(Interactable coin) => coin && coin.TryGetComponent<SerializableObjectRoot>(out var root) && root.enabled &&
            (coin.IsBeingHeld || coin.throwable && coin.throwable.parentMultiGrab && coin.throwable.parentMultiGrab.GetComponent<Interactable>().IsBeingHeld) &&
            !active.OnItsWay(coin);

        private static void BeforeOpen() => unboxed = active == null ? null : new List<GameObject>();
        private static void Spawned(GameObject __result) { if (unboxed != null && __result) unboxed.Add(__result); }
        private static void AfterOpen(StoreBox __instance)
        {
            var made = unboxed;
            unboxed = null;
            if (active == null || made == null) return;
            foreach (var part in made)
            {
                if (!part || !part.TryGetComponent<Interactable>(out var item)) continue;
                if (active.hub) active.loans.TrialOffer(item);
                else if (!active.mine.ContainsKey(item)) active.mine.Add(item, new Mine());
            }
            active.UsedHere++;
            Debug.Log($"[Hand] Opened a box, items={made.Count}");
        }

        private static bool NotBoughtAgain(EventTracker.EventType __0) => !restoring || __0 != EventTracker.EventType.PurchaseFromStore;

        // Coins and rounds gather in the hand like the game's own, by touch or by
        // closing the hand over a pile.
        private readonly Dictionary<uint, long> gathering = new Dictionary<uint, long>();
        private long nextGather, leftGot, rightGot;

        private void Gather(InteractionHand hand, Side side, long now)
        {
            var held = hand ? hand.HoldingInteractable : null;
            if (!held || !held.throwable || !hand.GripInput && !Scripted) return;
            held.TryGetComponent<MultiGrabInstance>(out var stack);
            var profile = stack ? stack.profile : held.throwable.multiGrabProfile;
            if (!profile) return;
            float reach = now - (side == Side.Left ? leftGot : rightGot) < 400 ? .2f : .07f;
            int room = profile.maxItemCount - (stack ? stack.children.Count : 1) - gathering.Count;
            foreach (var (id, epoch) in shared.Near(held.transform.position, reach, profile.idHash)
                .Concat(shared.Near(hand.HoverPosition, reach, profile.idHash)).Distinct().ToArray())
            {
                if (room-- <= 0) break;
                if (gathering.ContainsKey(id)) continue;
                gathering.Add(id, now);
                Want(id, epoch, side, Scoop);
            }
        }

        private void GatherBoth(long now)
        {
            if (!wide || now < nextGather) return;
            nextGather = now + 50;
            foreach (uint id in gathering.Keys.ToArray()) if (now - gathering[id] > 1500) gathering.Remove(id);
            Gather(player.LeftInteractionHand, Side.Left, now);
            Gather(player.RightInteractionHand, Side.Right, now);
        }

        private static bool Join(InteractionHand hand, Interactable item)
        {
            var held = hand.HoldingInteractable;
            var next = item.throwable;
            if (!held || !next || !next.multiGrabProfile) return false;
            if (held.TryGetComponent<MultiGrabInstance>(out var stack))
            {
                if (stack.profile.idHash != next.multiGrabProfile.idHash || stack.children.Count >= stack.profile.maxItemCount) return false;
                stack.AddChild(next);
                return true;
            }
            if (!held.throwable || !held.throwable.multiGrabProfile || held.throwable.multiGrabProfile.idHash != next.multiGrabProfile.idHash) return false;
            // A desktop test hand has no body that could be moved.
            var skin = hand.collider;
            if (Scripted) hand.collider = null;
            try { MultiGrabInstance.Create(next.multiGrabProfile, new List<Throwable> { held.throwable, next }, hand); }
            finally { hand.collider = skin; }
            return true;
        }

        // Host: what a guest's own game reported.
        private readonly List<(Interactable Item, long At, ulong Owner)> breaking = new List<(Interactable, long, ulong)>();

        private bool Reported(Guid id, ulong owner, byte[] data, Guid gift, long now)
        {
            byte command = data[PoseSize];
            if (command >= GripOn && command <= LoadYes && data.Length == GripSize)
            {
                session.AnswerLoan(id, LoanState.Settled);
                Relay(owner, data, now);
                return true;
            }
            if (command == TerminalAsk && data.Length == AskSize)
            {
                session.AnswerLoan(id, LoanState.Settled);
                WorkTerminal(owner, data);
                return true;
            }
            if (command is AskFrom or Stripped or AskGear or PutIn)
            {
                session.AnswerLoan(id, LoanState.Settled);
                Reaching(owner, data, now);
                return true;
            }
            if (command is not (Used or Blown or Broken or Paid or Shown)) return false;
            if (command == Shown) { ShowItem(id, owner, data, gift, now); return true; }
            session.AnswerLoan(id, LoanState.Settled);
            Did++;
            try
            {
                if (command == Used && data.Length == HeaderSize + 4)
                    shared.UseCapsule(owner, PosePacket.Read(data, HeaderSize), now);
                else if (command == Paid && data.Length == HeaderSize + 13)
                    Pay(id, owner, data[HeaderSize], PosePacket.Read(data, HeaderSize + 1), PosePacket.Read(data, HeaderSize + 5));
                else if (command is Blown or Broken) Spent(owner, command, data, gift, now);
            }
            catch (Exception error) { Debug.LogWarning("[Hand] Could not repeat what a guest did. " + error); }
            // Its hidden original in the Hub is used up as well.
            if (hub && command == Paid && escrows.TryGetValue(gift, out var escrow) && escrow.Owner == owner)
                Leave(gift, Seeds(data, HeaderSize + 9));
            return true;
        }

        private void Pay(Guid id, ulong owner, byte kind, uint slot, uint content)
        {
            if (!shared.Catalog.TryGetValue(content, out var coin) || !coin.TryGetProperty<ItemMoneyDef>(out var money)) return;
            Transform at = null;
            bool paid = kind == 0 ? doors != null && doors.PayFor((int)slot, money, owner, out at) :
                Atms != null && Atms.PayFor(slot, money, owner, (uint)id.GetHashCode() | 1, out at);
            Debug.Log($"[Hand] Player={owner} paid {money.Denomination} accepted={paid}");
            if (paid || !at || !session.Tracks.TryGetValue(owner, out var track)) return;
            // Closed in the meantime. The coin drops back out.
            var head = new Vector3(track.Latest.Head.X, at.position.y, track.Latest.Head.Z);
            var out1 = Items.SpawnItem(coin, Vector3.MoveTowards(at.position, head, .3f), Quaternion.identity);
            if (out1 && out1.TryGetComponent<Interactable>(out var item)) shared.Register(item, true);
        }

        private void Spent(ulong owner, byte command, byte[] data, Guid gift, long now)
        {
            data[PoseSize] = 0;
            var item = Read(data, null, out _, out var velocity, out _);
            if (!item) return;
            int seed = Seed(item.gameObject);
            if (hub && escrows.TryGetValue(gift, out var escrow) && escrow.Owner == owner) Leave(gift, new HashSet<int> { seed });
            if (command == Blown)
            {
                Debug.Log($"[Hand] Player={owner} set off {item.name}.");
                Charge.Explode(item.gameObject, shared.SourceOf(owner));
                return;
            }
            // Everybody has to see it before it goes to pieces.
            shared.Register(item, true);
            if (item.Rigidbody) item.Rigidbody.linearVelocity = velocity;
            breaking.Add((item, now + 250, owner));
        }

        private void UpdateBreaking(long now)
        {
            for (int i = breaking.Count - 1; i >= 0; i--)
            {
                var (item, at, owner) = breaking[i];
                if (item && now < at) continue;
                breaking.RemoveAt(i);
                var part = item ? item.GetComponentInChildren<SimpleDestructible>(true) : null;
                if (!part) continue;
                Debug.Log($"[Hand] Player={owner} broke {item.name}.");
                AccessTools.Field(typeof(SimpleDestructible), "lastHitSource").SetValue(part, shared.SourceOf(owner));
                part.Destruct(Vector3.up, 0);
            }
        }

        // An NPC on the host waits for an item. It can only take one the host has, so
        // the guest shows what is in the hand and holds the host's copy meanwhile.
        private readonly Dictionary<(ulong Owner, Side Hand), (long At, Func<ItemDef, bool> Fits)> asked =
            new Dictionary<(ulong, Side), (long, Func<ItemDef, bool>)>();
        private readonly Dictionary<Guid, long> questions = new Dictionary<Guid, long>();
        internal int TakenBack { get; private set; }

        internal void AskFor(ulong owner, Side hand, Func<ItemDef, bool> fits, long now)
        {
            if (asked.TryGetValue((owner, hand), out var last) && now - last.At < 2500) return;
            var data = new byte[HeaderSize];
            data[PoseSize] = Asked;
            data[PoseSize + 1] = (byte)hand;
            var id = Guid.NewGuid();
            if (!session.Give(owner, id, data)) return;
            asked[(owner, hand)] = (now, fits);
            questions.Add(id, now);
        }

        private void UpdateQuestions(long now)
        {
            foreach (var id in questions.Keys.ToArray())
                if (session.Given(id) != GiftState.Sending || now - questions[id] > 3000) { questions.Remove(id); session.CloseGift(id); }
        }

        private void ShowNpc(Side side)
        {
            var hand = side == Side.Left ? player.LeftInteractionHand : player.RightInteractionHand;
            var held = hand.HoldingInteractable;
            var item = SharedItems.Primary(held);
            if (!item || held.GetComponent<MultiGrabInstance>() || OnItsWay(item) || !SharedItems.Movable(item) && !SharedItems.Holds(item)) return;
            var data = Write(item, Shown, Vector3.zero);
            if (data == null || data.Length > PoseSession.MaxLoan) return;
            data[PoseSize + 1] = (byte)side;
            bool known = mine.TryGetValue(item, out var entry);
            if (known) entry.Gift.ToByteArray().CopyTo(data, GiftAt);
            var id = Guid.NewGuid();
            if (!session.Lend(id, data)) return;
            if (!known) mine.Add(item, entry = new Mine { Own = hub });
            entry.Loan = id;
            entry.Shown = true;
            entry.Sent = Everything(item);
        }

        private void ShowItem(Guid id, ulong owner, byte[] data, Guid gift, long now)
        {
            var side = (Side)data[PoseSize + 1];
            data[PoseSize] = 0;
            Array.Clear(data, PoseSize + 1, 12);
            Interactable item = null;
            try
            {
                if (asked.TryGetValue((owner, side), out var question) && now - question.At < 3000)
                {
                    var state = OwnSaves.Unpack(data.Skip(HeaderSize + data[HeaderSize - 1]).ToArray());
                    var def = state != null && state.Objects.Count != 0 ? state.Objects[0].ItemDef.GetAsset() as ItemDef : null;
                    if (def && question.Fits(def)) item = Read(data, null, out _, out _, out _);
                }
                if (item)
                {
                    shared.Register(item, true);
                    if (shared.RegisteredItem(item))
                    {
                        shared.Show(item, owner, side, now);
                        if (hub)
                        {
                            var parts = Everything(item);
                            if (escrows.TryGetValue(gift, out var escrow) && escrow.Owner == owner) Leave(gift, new HashSet<int>(parts.Select(Seed).Where(s => s != 0)));
                            else loans.Owe(item, owner);
                        }
                        session.AnswerLoan(id, LoanState.Settled);
                        TakenBack++;
                        Debug.Log($"[Hand] Player={owner} holds {item.name} out to an NPC.");
                        return;
                    }
                }
            }
            catch (Exception error) { Debug.LogWarning("[Hand] Could not show an item to an NPC. " + error.Message); }
            if (item) Remove(Everything(item));
            session.AnswerLoan(id, LoanState.Returned);
        }
    }
}
