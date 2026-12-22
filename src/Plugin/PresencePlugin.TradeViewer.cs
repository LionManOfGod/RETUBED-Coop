using System;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private ulong tradePeerLeader;
        private long tradePeerDeadline;
        private uint tradePeerId, tradePeerEpoch, tradePeerSequence;
        private bool TradePeerReady { get; set; } = true;

        // Use the validated guest ticket before RestoreRetained clears Rejoining.
        // Never replay the Hub trial or inspect the host's account on the reader.
        private void RememberTradePeer(GuestTicket ticket)
        {
            if (RejoinTrial != "read" || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE_PICKUP") != "1")
                return;
            if (!guest || !FieldVendos.TrialProfile("Guest") || ticket.Player != session.LocalId ||
                ticket.Leader == 0 || ticket.Leader == session.LocalId || CampaignStorage.TradeParkEnabled)
                throw new InvalidOperationException("Invalid guest takeover observation fixture.");
            tradePeerLeader = ticket.Leader;
            TradePeerReady = false;
        }

        private void ObserveTradePeer(long now)
        {
            if (TradePeerReady || !session.Playing || campaign.Rejoining != null) return;
            if (tradePeerDeadline == 0) tradePeerDeadline = now + 5000;
            if (now >= tradePeerDeadline)
                throw new TimeoutException("No confirmed host pistol view on the restarted guest.");
            if (!session.Tracks.TryGetValue(tradePeerLeader,out var hostTrack) || now - hostTrack.ReceivedAt > 350) return;

            // Inspect the accepted, rendered view. The separately dropped private
            // M1911A1 may have the same loadout but has no host hand lease.
            ItemState gun = default;
            foreach (var state in shared.States())
            {
                if (state.Owner != tradePeerLeader || state.Hand != Side.Right) continue;
                if (gun.Id != 0) throw new InvalidOperationException("Multiple shared items in host right hand.");
                gun = state;
            }
            if (gun.Id == 0) return;
            if (!HandoffTrial.Equipped(gun) || gun.Shots != 0 ||
                items[gun.Content].RefId.ToString() != "extref://footlong.base/M1911A1" ||
                items[gun.Magazine].RefId.ToString() != "extref://footlong.base/M1911A1_7rd_Magazine" ||
                items[gun.Parts[0].Item].RefId.ToString() != "extref://footlong.base/Suppressor_Magma45")
                throw new InvalidOperationException("Host pistol loadout changed on the restarted guest.");
            if (!shared.HasAttachmentView(gun.Id) || !shared.HasCartridge(gun.Id,true)) return;
            foreach (var round in gun.Displays)
                if (round.Fired || items[round.Item].RefId.ToString() != "extref://footlong.base/Round_45ACP_FMJ_M1911")
                    throw new InvalidOperationException("Host pistol cartridge changed on the restarted guest.");
            if (tradePeerId == 0)
            {
                tradePeerId = gun.Id;
                tradePeerEpoch = gun.Epoch;
                tradePeerSequence = gun.Sequence;
                return;
            }
            if (tradePeerId != gun.Id || tradePeerEpoch != gun.Epoch)
                throw new InvalidOperationException("Host pistol lease changed on the restarted guest.");
            if (unchecked((int)(gun.Sequence - tradePeerSequence)) <= 0) return;
            TradePeerReady = true;
            Debug.Log($"[Rejoin] PASS host pickup owner={gun.Owner} id={gun.Id} epoch={gun.Epoch} content={gun.Content} magazine={gun.Magazine} part={gun.Parts[0].Item}");
        }
    }
}
