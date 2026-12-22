using System;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        private Interactable trialBelt;
        private ulong trialOwner;
        private bool retained, dropped;
        private long lastSeen;

        internal void CheckDisconnect(long now, ulong actor = 0)
        {
            if (dropped) return;
            if (trialOwner == 0)
            {
                var peer = session.Tracks.Single(p => actor == 0 || p.Key == actor);
                trialOwner = peer.Key;
                var fixture = Items.SpawnItem(items.TrialItem("extref://footlong.base/MetalContainer_Small"),
                    Position(peer.Value.Latest.Head),Quaternion.identity);
                trialBelt = fixture.GetComponent<Interactable>();
                if (!Deploy(trialBelt)) throw new InvalidOperationException("Failed to create belt fixture.");
                bodies[trialBelt].Lease.Resume(trialOwner,Side.LeftHip,now);
            }
            if (session.Tracks.TryGetValue(trialOwner,out var track)) lastSeen = track.ReceivedAt;
            var body = bodies[trialBelt];
            if (now-lastSeen < PoseSession.EquipmentGraceMs)
            {
                if (body.Lease.Owner != trialOwner || !body.Lease.Stored)
                    throw new InvalidOperationException("Premature release from disconnected belt.");
                if (now-lastSeen > 28000 && session.Parked(trialOwner) && body.Driven && body.OnBelt &&
                    trialBelt.Rigidbody.isKinematic && !targets[trialOwner].Active) retained = true;
                return;
            }
            if (!retained || body.Lease.Owner != 0 || body.Lease.Epoch != 2 || body.Driven ||
                trialBelt.Rigidbody.isKinematic || !trialBelt.grabAllowed || !session.Parked(trialOwner))
                throw new InvalidOperationException("Disconnect drop failed.");
            if (!States().Any(s => s.Owner == 0 && HandoffTrial.Equipped(s)))
            {
                if (now-lastSeen < PoseSession.EquipmentGraceMs+1000) return;
                throw new InvalidOperationException("No shared loaded pistol after disconnect.");
            }
            AvatarSource.VerifyPrimerDrop(this,items);
            dropped = true;
            Debug.Log("[Disconnect] PASS retained avatar and released physical belt item at 30 seconds.");
        }
    }
}
