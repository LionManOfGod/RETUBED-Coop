using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    // The guest takes a pistol out of the host's holster and the pack off the host's
    // back. The host takes both back off the guest the same way.
    internal sealed partial class GunTrial
    {
        private const string Pistol = "M1911A1", Belt = "Belt_Tac_Rookie";
        private readonly bool geared = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUNS") == "gear";

        private bool CheckGear(long now)
        {
            AvatarSource.PrepareDesktopHands(player);
            var hand = player.RightInteractionHand;
            var slots = player.wearableSlots;
            if (thingsAt == 0)
            {
                thingsAt = partAt = now;
                foreach (var each in new[] { player.LeftInteractionHand, hand }) { each.collider = null; Untrack(each); }
                foreach (var slot in new[] { slots.belt, slots.backpack }) if (slot.Occupied) { var old = slot.GetMainStored(); slot.Remove(old); UnityEngine.Object.Destroy(old.gameObject); }
                slots.belt.Store(Spawn(Belt), false);
                if (!guest)
                {
                    slots.backpack.Store(Spawn(Pack), false);
                    Holster(Spawn(Pistol));
                }
                return false;
            }
            string State() => $"part={part} sent={Handovers.Sent} returned={Handovers.Returned} passed={Handovers.Passed} off={Handovers.Undressed} pistol={Holds(hand, Pistol)} pack={Holds(hand, Pack)} holding={Handovers.Holding}";
            if (now >= noteAt) { noteAt = now + 3000; Debug.Log("[Gear] " + State()); }
            if (now - thingsAt > 60000) throw new TimeoutException("Gear trial stalled guest=" + guest + " " + State());
            var view = Handovers.Views.Values.FirstOrDefault();
            string name = part % 2 == 0 ? Pistol : Pack;
            bool mine = guest == part < 2;
            if (part >= 4) return CheckPile(now, view);
            if (mine)
            {
                if (Holds(hand, name))
                {
                    hand.doNotDrop.Set(3);
                    if (now - partAt < 2500) return false;
                    var item = SharedItems.Primary(hand.HoldingInteractable).GetComponent<Storable>();
                    Open(hand);
                    if (name == Pistol) Holster(item); else slots.backpack.Store(item, false);
                    if (!item.IsInStorage) throw new InvalidOperationException(name + " could not be put away.");
                    Went(now, $"this player took the {name} off the other and put it on");
                }
                else if (view != null && now - partAt > 2500 && view.TrialGear(player, name == Pistol, items, name, out var point)) Grip(Side.Right, point, now);
                return false;
            }
            int off = guest ? part - 1 : part + 1;
            if (Handovers.Undressed < off) return false;
            bool left = name == Pack ? !slots.backpack.Occupied : !player.wearableSlots.belt.GetComponentsInChildren<Pocket>(true).Any(p => p.GetMainStored() && p.GetMainStored().Def && p.GetMainStored().Def.Item.name == Pistol);
            if (!left) throw new InvalidOperationException(name + " is still on this player.");
            // The other one still has to put it on.
            if (view == null || !view.TrialGear(player, name == Pistol, items, name, out _)) return false;
            Went(now, $"the other player has the {name} now");
            return false;
        }

        // Both hold three loose rounds and look at the other's hand and belt.
        private bool pileMade, pileSeen;
        private long pileAt;
        private bool CheckPile(long now, PlayerView view)
        {
            var hand = player.LeftInteractionHand;
            if (!pileMade)
            {
                if (now - partAt < 1500) return false;
                pileMade = true;
                var rounds = Enumerable.Range(0, 3).Select(_ => Spawn("Round_357Magnum_JSP_158gr").GetComponent<Throwable>()).ToList();
                MultiGrabInstance.Create(rounds[0].multiGrabProfile, rounds, hand, false);
            }
            hand.doNotDrop.Set(1);
            int pile = view == null ? 0 : view.TrialPile(0) + shared.TrialPile(session.Tracks.Keys.First(), Side.Left);
            if (!pileSeen)
            {
                if (now - partAt > 12000) throw new TimeoutException($"The other player's rounds={pile} pouches={view?.TrialPouches} are not all shown. holding={hand.HoldingInteractable}");
                if (view == null || pile != 3 || view.TrialPouches == 0) return false;
                pileSeen = true;
                pileAt = now;
                Debug.Log($"[Hand] PASS the other player's pile of rounds and {view.TrialPouches} pouches are shown");
            }
            // Long enough for the other one to see this hand too.
            if (now - pileAt < 4000) return false;
            hand.doNotDrop.Set(0);
            Open(hand);
            return Done();
        }

        private bool Done()
        {
            Handovers.TrialGrip = Side.None;
            Handovers.TrialPoint = null;
            Debug.Log("[Hand] PASS players take gear off each other");
            return Older();
        }

        private Storable Spawn(string name) => Items.SpawnItem(Named(name), player.Head.position + Vector3.up, Quaternion.identity).GetComponent<Storable>();

        private void Holster(Storable gun)
        {
            var belt = player.wearableSlots.belt;
            var pocket = belt.GetComponentsInChildren<Pocket>(true).FirstOrDefault(p => p.name.Contains("Holster") && p.CanStore(gun)) ??
                throw new InvalidOperationException("No free holster.");
            pocket.Store(gun, false);
        }
    }
}
