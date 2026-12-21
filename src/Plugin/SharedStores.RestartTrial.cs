using System;
using System.IO;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedStores
    {
        private static string Proof(string name) =>
            Path.Combine(Environment.GetEnvironmentVariable("RETUBED_COOP_PURCHASE_LAB"),name);

        private static void Signal(string name,string value)
        {
            File.WriteAllText(Proof(name+".tmp"),value);
            File.Move(Proof(name+".tmp"),Proof(name));
        }

        // Only the two disposable desktop peers share this directory. The file
        // rendezvous never carries any game state into the restored shop.
        internal bool CheckRestart(Player player,string phase)
        {
            if (phase == "write") return guest && File.Exists(Proof("committed"));
            if (File.Exists(Proof("collected")))
            {
                if (guest && !File.Exists(Proof("finished"))) Signal("finished","seen");
                return File.Exists(Proof("finished"));
            }
            if (!session.HasPage || !session.ProfilesReady || session.Tracks.Count != 1) return false;
            var proof = File.ReadAllText(Proof("committed")).Split(' ');
            uint content = uint.Parse(proof[1]);
            if (guest)
            {
                if (!File.Exists(Proof("observed")) && session.LocalBalance == 0 &&
                    shared.States().Count(x => x.Content == content && x.Owner == 0) == 1)
                    Signal("observed",content.ToString());
                return false;
            }
            if (!File.Exists(Proof("observed")) || parcels.Count == 0) return false;
            if (parcels.Count != 1 || parcels.Values.Single() != Guid.ParseExact(proof[0],"N") ||
                records.Deliveries.Single().Product != content || wallets.Balance(session.Tracks.Keys.Single()) != 0)
                throw new InvalidOperationException("Restored purchase or wallet changed.");
            var parcel = parcels.Keys.Single();
            var hand = player.RightInteractionHand;
            if (hand.IsHoldingSomething) return false;
            // Desktop hands lack the VR motion samples used by grip sounds.
            parcel.disableHandlingAudio.Set(20);
            using (records.LockPickupTrial())
            {
                hand.ForceGrab(parcel);
                if (hand.IsHoldingSomething || parcel.IsBeingHeld || parcels.Count != 1 ||
                    records.Reopen().Deliveries.Single().Id != parcels.Values.Single())
                    throw new InvalidOperationException("Pickup escaped a failed save.");
            }
            Debug.Log("[Store] PASS host pickup blocked while save locked.");
            hand.ForceGrab(parcel);
            if (hand.HoldingInteractable != parcel || parcels.Count != 0 || records.Reopen().Deliveries.Count != 0)
                throw new InvalidOperationException("Host pickup retry did not commit.");
            var collider = hand.collider;
            try
            {
                hand.collider = null;
                parcel.ForceDrop();
            }
            finally { hand.collider = collider; }
            Debug.Log($"[Store] PASS restored public product={content} collected once.");
            Signal("collected",content.ToString());
            return false;
        }
    }
}
