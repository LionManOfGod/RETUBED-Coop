using System;
using System.Net;

namespace RetubedCoop
{
    // A guest pays for the loadout it picked with its own money. The host keeps the
    // wallets, so it answers once per run and repeats that answer if asked again.
    public sealed partial class PoseSession
    {
        private const int LoadoutAskSize = 44, LoadoutAnswerSize = 44;
        private readonly byte[] loadoutPacket = new byte[LoadoutAskSize];
        private readonly System.Collections.Generic.Dictionary<ulong, (int Seed, uint Loadout, bool Paid)> loadoutAnswers =
            new System.Collections.Generic.Dictionary<ulong, (int, uint, bool)>();
        internal bool DropKitRepliesForTrial { get; set; }
        internal int LostKitApprovals { get; private set; }
        private uint askedLoadout;
        private int askedPrice;
        private long nextLoadoutAsk;
        // Null while the host has not answered.
        internal bool? LoadoutPaid { get; private set; }
        internal Wallets LoadoutWallets;
        internal Func<uint, int, bool> ValidLoadoutPrice;
        internal Action<ulong,uint> GuestKitCommitted;
        private readonly System.Collections.Generic.HashSet<ulong> heldKits = new();

        private void CancelGuestKit(ulong id)
        {
            if (heldKits.Remove(id)) LoadoutWallets.Cancel(id);
        }

        internal void CancelGuestKits()
        {
            foreach (ulong id in heldKits) LoadoutWallets.Cancel(id);
            heldKits.Clear();
        }

        // An accepted gameplay pose proves this player reached the facility.
        // Layout agreement alone does not mean the Play reply reached them.
        private void EnterWithKit(ulong id)
        {
            if (!heldKits.Contains(id)) return;
            if (!LoadoutWallets.Commit(id)) throw new InvalidOperationException("Guest loadout reservation missing.");
            heldKits.Remove(id);
            GuestKitCommitted?.Invoke(id,loadoutAnswers[id].Loadout);
        }
        // Legacy queries about the leader's choice do not make a purchase.
        internal Func<uint> PickedLoadout;
        internal uint HostLoadout { get; private set; }
        private long nextPickAsk;
        private int pickSeed;

        internal bool AskHostLoadout(long now)
        {
            if (host == null || !CampaignSeed.HasValue) return true;
            if (pickSeed != CampaignSeed.Value) { HostLoadout = 0; pickSeed = CampaignSeed.Value; }
            if (HostLoadout != 0) return true;
            if (now < nextPickAsk) return false;
            nextPickAsk = now + 100;
            WriteLoadout(73, LocalId, CampaignSeed.Value, 0, 0, host);
            return false;
        }

        internal bool AskLoadout(uint loadout, int price, long now)
        {
            if (host == null || !CampaignSeed.HasValue || StageNumber != 0 || Sandbox || Playing || TravelFailed || layout != 0 ||
                askedLoadout != 0 || LoadoutPaid.HasValue || loadout == 0 || price <= 0 || price > LocalBalance) return false;
            askedLoadout = loadout;
            askedPrice = price;
            nextLoadoutAsk = now;
            LoadoutPaid = null;
            return true;
        }

        internal void CloseLoadout() => askedLoadout = 0;

        private void TickLoadout(long now)
        {
            if (host == null || askedLoadout == 0 || LoadoutPaid.HasValue || now < nextLoadoutAsk || !CampaignSeed.HasValue) return;
            nextLoadoutAsk = now + 100;
            WriteLoadout(73, LocalId, CampaignSeed.Value, askedLoadout, askedPrice, host);
        }

        private void WriteLoadout(byte kind, ulong player, int seed, uint loadout, int value, IPEndPoint route)
        {
            PosePacket.WriteHeader(loadoutPacket, session, room, kind, player);
            PosePacket.Write(loadoutPacket, 32, unchecked((uint)seed));
            PosePacket.Write(loadoutPacket, 36, loadout);
            PosePacket.Write(loadoutPacket, 40, (uint)value);
            Send(loadoutPacket, route, LoadoutAskSize);
        }

        private bool ReceiveLoadout(IPEndPoint source, int length)
        {
            if (Sandbox || !CampaignSeed.HasValue) return false;
            int seed = CampaignSeed.Value;
            if (host == null)
            {
                if (!PosePacket.ReadHeader(incoming, length, session, room, 73, LoadoutAskSize, out var player) ||
                    !party.TryGetValue(player, out var route) || !route.Equals(source)) return false;
                uint loadout = PosePacket.Read(incoming, 36), price = PosePacket.Read(incoming, 40);
                if (loadout == 0 && price == 0 && unchecked((int)PosePacket.Read(incoming, 32)) == seed)
                {
                    uint picked = PickedLoadout?.Invoke() ?? 0;
                    if (picked != 0) WriteLoadout(74, player, seed, picked, 2, route);
                    return true;
                }
                if (unchecked((int)PosePacket.Read(incoming, 32)) != seed || loadout == 0 || price == 0 || price > int.MaxValue) return false;
                if (!loadoutAnswers.TryGetValue(player, out var answer) || answer.Seed != seed)
                {
                    if (StageNumber != 0 || Playing || TravelFailed || layouts.ContainsKey(player)) return false;
                    bool held = ValidLoadoutPrice?.Invoke(loadout,(int)price) == true &&
                        LoadoutWallets?.Reserve(player,(int)price) == true;
                    if (held) heldKits.Add(player);
                    answer = (seed,loadout,held);
                    loadoutAnswers[player] = answer;
                }
                if (DropKitRepliesForTrial && answer.Paid && answer.Loadout == loadout)
                {
                    LostKitApprovals++;
                    return true;
                }
                WriteLoadout(74, player, seed, loadout, answer.Paid && answer.Loadout == loadout ? 1 : 0, route);
                return true;
            }
            if (!PosePacket.ReadHeader(incoming, length, session, room, 74, LoadoutAnswerSize, out var to) || to != LocalId ||
                unchecked((int)PosePacket.Read(incoming, 32)) != seed) return false;
            if (PosePacket.Read(incoming, 40) == 2)
            {
                if (pickSeed == seed && HostLoadout == 0) HostLoadout = PosePacket.Read(incoming, 36);
                return HostLoadout != 0;
            }
            if (layout != 0 || Playing || TravelFailed || askedLoadout == 0 ||
                PosePacket.Read(incoming, 36) != askedLoadout || PosePacket.Read(incoming, 40) > 1) return false;
            LoadoutPaid ??= PosePacket.Read(incoming, 40) == 1;
            return true;
        }
    }
}
