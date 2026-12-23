using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // The host lays out coins, a capsule, two grenades and a fuel cell. The guest pulls
    // each one in from a distance and uses it the way the game itself does.
    internal sealed partial class GunTrial
    {
        private const string Small = "Squoin_1", Big = "Squoin_1000", Pill = "PowerupCapsule_Health", Frag = "Grenade_M67",
            Tech = "Grenade_TechFrag", Cell = "PCG_Dstr_FuelCellA";
        private readonly bool things = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUNS") == "things";
        private int thing, blasts, shards;
        private long thingAt, thingsAt;
        private bool asked, given;
        private HandCollider thingSkin;
        private Interactable carried;

        private bool Take(string name, long now)
        {
            var hand = player.RightInteractionHand;
            if (given) { hand.doNotDrop.Set(3); return now - thingAt > 500; }
            if (!asked) { asked = FarGrab.TrialPull(player, name); thingAt = now; return false; }
            var item = SharedItems.Primary(hand.HoldingInteractable);
            if (!item || !item.TryGetComponent<Footlong.Serialization.SerializableObjectRoot>(out var root) || root.ItemDef.GetAsset().name != name)
            {
                if (now - thingAt > 3000) { asked = false; Debug.Log("[Hand] Pulling again: " + name); }
                return false;
            }
            carried = item;
            given = true;
            thingAt = now;
            hand.doNotDrop.Set(3);
            Debug.Log("[Hand] Guest holds the real " + item.name);
            return false;
        }

        private void LetGo()
        {
            var right = player.RightInteractionHand;
            right.doNotDrop.Set(0);
            var solid = right.collider;
            try { right.collider = null; right.ForceDrop(); }
            finally { right.collider = solid; }
        }

        private void Next(long now, string done)
        {
            Debug.Log("[Hand] PASS " + done);
            thing++;
            asked = given = false;
            carried = null;
            thingAt = now;
        }

        private int Blasts => BlastDisplay.Natives + BlastDisplay.StandIns;

        // The trials after this one move the host's items by gesture.
        private bool Older()
        {
            Handovers.All = false;
            SharedItems.Wide = false;
            return true;
        }

        private bool CheckThings(long now)
        {
            AvatarSource.PrepareDesktopHands(player);
            if (thingsAt == 0) thingsAt = now;
            if (now - thingsAt > 75000) throw new TimeoutException($"Things trial stalled guest={guest} step={thing} asked={asked} given={given} sent={Handovers.Sent} " +
                $"returned={Handovers.Returned} holding={Handovers.Holding} used={Handovers.UsedHere} paid={Doors.TrialPaid()} did={Handovers.Did}");
            if (!guest) return HostThings(now) && Older();
            // The desktop test hand has no body, and the game wants to move one when an item vanishes.
            var right = player.RightInteractionHand;
            if (thingSkin == null) { thingSkin = right.collider; right.collider = null; }
            if (!GuestThings(now)) return false;
            right.collider = thingSkin;
            return Older();
        }

        private bool GuestThings(long now)
        {
            var hand = player.RightInteractionHand;
            switch (thing)
            {
                case 0:
                    // Two more coins of the same kind lie beside the first.
                    Handovers.Scripted = true;
                    try { if (!Take(Small, now)) return false; }
                    finally { Handovers.Scripted = given; }
                    if (!hand.HoldingInteractable || !hand.HoldingInteractable.TryGetComponent<MultiGrabInstance>(out var stack) || stack.children.Count < 3)
                    {
                        if (now - thingsAt > 60000) Debug.Log($"[Hand] Hand={hand.HoverPosition} coin={carried.transform.position} grip={hand.transform.position}");
                        return false;
                    }
                    Handovers.Scripted = false;
                    LetGo();
                    Next(now, "guest gathered three real coins in one hand");
                    return false;
                case 1:
                    if (Handovers.Returned < 3 || !asked && !given && Handovers.Holding != 0 || Handovers.UsedHere == 0 && !Take(Big, now)) return false;
                    if (Handovers.UsedHere == 0)
                    {
                        AccessTools.Method(typeof(CoinSlot), "OnTriggerStay").Invoke(Doors.TrialSlot(), new object[] { carried.GetComponentInChildren<Collider>() });
                        if (Handovers.UsedHere != 1) throw new InvalidOperationException("The slot did not take the guest's coin.");
                        hand.doNotDrop.Set(0);
                    }
                    if (Doors.TrialPaid() != 1000) return false;
                    if (Handovers.Holding != 0) throw new InvalidOperationException("The paid coin is still counted.");
                    Next(now, "guest paid with a real coin");
                    return false;
                case 2:
                    if (!Take(Pill, now)) return false;
                    hand.doNotDrop.Set(0);
                    carried.GetComponent<PowerupCapsule>().Crush(Player.Handedness.Right);
                    if (Handovers.UsedHere != 2) throw new InvalidOperationException("The capsule was not reported.");
                    Next(now, "guest crushed a real capsule");
                    return false;
                case 3:
                    if (!Take(Frag, now)) return false;
                    blasts = Blasts;
                    Charge.TrialPull(carried.GetComponent<HandGrenade>());
                    if (!Charge.Live(carried.gameObject)) throw new InvalidOperationException("The pin is still in.");
                    LetGo();
                    Next(now, "guest let a live grenade go");
                    return false;
                case 4:
                    if (Blasts == blasts) return false;
                    if (!Take(Tech, now)) return false;
                    blasts = Blasts;
                    carried.GetComponent<TechGrenade>().Activate();
                    if (Charge.Save(carried.gameObject).Length != 6) throw new InvalidOperationException("The countdown is not known.");
                    carried.transform.position += Vector3.up * 40;
                    carried.GetComponent<TechGrenade>().Explode();
                    if (Handovers.UsedHere != 3) throw new InvalidOperationException("The explosion was not reported.");
                    Next(now, "guest saw the live grenade explode");
                    return false;
                case 5:
                    if (Blasts == blasts) return false;
                    if (!Take(Cell, now)) return false;
                    shards = shared.ShardsSeen;
                    carried.transform.position += Vector3.up * 40;
                    carried.GetComponentInChildren<SimpleDestructible>(true).Destruct(Vector3.up, 1);
                    if (Handovers.UsedHere != 4) throw new InvalidOperationException("The broken cell was not reported.");
                    Next(now, "guest's own grenade went off on the host");
                    return false;
                default:
                    if (shared.ShardsSeen == shards || Handovers.Holding != 0) return false;
                    Debug.Log("[Hand] PASS guest used coins, a capsule, grenades and a fuel cell for real");
                    return true;
            }
        }

        // The level has coins and capsules of its own.
        private bool Nearby(TrackedPose pose) => Vector3.Distance(new Vector3(pose.X, pose.Y, pose.Z), player.Head.position) < 6;

        private bool HostThings(long now)
        {
            // Under the hand that just closed on the first one.
            if (worked && !dropped && Handovers.Sent == 1)
            {
                dropped = true;
                var pose = session.Tracks.Values.First().Latest.RightHand;
                for (int i = 0; i < 2; i++)
                {
                    var coin = Items.SpawnItem(Named(Small), new Vector3(pose.X, pose.Y + i * .02f, pose.Z), Quaternion.identity).GetComponent<Interactable>();
                    coin.Rigidbody.useGravity = false;
                    coin.Rigidbody.isKinematic = true;
                    shared.Register(coin, true);
                }
            }
            if (!worked)
            {
                worked = true;
                Doors.TrialUnpaid();
                var at = player.Head.position + Vector3.up * .3f;
                void Put(string name, Vector3 offset)
                {
                    var item = Items.SpawnItem(Named(name), at + offset, Quaternion.identity).GetComponent<Interactable>();
                    item.Rigidbody.useGravity = false;
                    item.Rigidbody.isKinematic = true;
                    shared.Register(item, true);
                    if (!shared.RegisteredItem(item)) throw new InvalidOperationException(name + " was not shared.");
                }
                Put(Small, new Vector3(.35f, 0, 0));
                Put(Big, new Vector3(.35f, 0, .4f));
                Put(Pill, new Vector3(.35f, 0, -.4f));
                Put(Frag, new Vector3(-.35f, 0, .4f));
                Put(Tech, new Vector3(-.35f, 0, -.4f));
                Put(Cell, new Vector3(-.7f, 0, 0));
                return false;
            }
            // Not next to the players.
            if (Handovers.LastItem && Handovers.LastItem.TryGetComponent<HandGrenade>(out var live) && !broken)
            {
                if (!live.PinPulled()) throw new InvalidOperationException("The pin was back in on the host.");
                broken = true;
                live.transform.position += Vector3.up * 40;
                live.GetComponent<Rigidbody>().isKinematic = true;
                Debug.Log("[Hand] PASS host has the guest's live grenade");
            }
            if (Handovers.Did != 4 || !broken || Handovers.Breaking) return false;
            if (Doors.TrialPaid() != 1000) throw new InvalidOperationException("The host counted " + Doors.TrialPaid());
            foreach (var name in new[] { Big, Pill, Tech, Cell })
                if (shared.States().Any(s => shared.Catalog[s.Content].name == name && Nearby(s.Pose))) throw new InvalidOperationException(name + " is still there.");
            int coins = shared.States().Count(s => shared.Catalog[s.Content].name == Small && Nearby(s.Pose));
            if (coins != 3) throw new InvalidOperationException($"The host has {coins} small coins.");
            Debug.Log("[Hand] PASS host did what the guest's items do, once each");
            return true;
        }
    }
}
