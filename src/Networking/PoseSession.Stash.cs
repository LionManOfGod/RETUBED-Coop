using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        public const int Rows = 6;
        public const int Previous = Rows, Next = Rows + 1, Deposit = Rows + 2;
        private const int PageSize = 144, ChoiceSize = 52;
        private readonly byte[] page = new byte[PageSize + 4*TradeDetail.Limit*TradeDetail.Size], choice = new byte[ChoiceSize];
        private long nextPage, nextChoice;
        private uint choiceId;
        private bool pendingChoice;
        private readonly Dictionary<ulong, Plan> plans = new Dictionary<ulong, Plan>();
        public Func<ulong, uint[]> ReadStash;
        public readonly uint[] Visible = new uint[Rows];
        public int StashCount { get; private set; }
        public int PageStart { get; private set; }
        public bool HasPage { get; private set; }
        public bool Choosing => pendingChoice;
        public Func<ulong, int, uint, uint, long, bool> MoveStashItem;
        private sealed class Plan
        {
            public uint[] Contents;
            public uint Sequence, Revision;
            public Listing Sale;
            public TradeResult Result;
            public int Start;
        }

        private void PublishPage(ulong player, IPEndPoint endpoint)
        {
            if (!plans.TryGetValue(player, out var plan))
            {
                var entries = ReadStash(player);
                if (entries == null) return;
                plan = new Plan { Contents = entries };
                plans.Add(player, plan);
            }
            PosePacket.WriteHeader(page, session, room, 19, player);
            PosePacket.Write(page, 32, plan.Sequence);
            PosePacket.Write(page, 36, (uint)plan.Start);
            PosePacket.Write(page, 40, (uint)plan.Contents.Length);
            for (int i = 0; i < Rows; i++)
            {
                int index = plan.Start + i;
                PosePacket.Write(page, 56 + 4 * i, index < plan.Contents.Length ? plan.Contents[index] : 0);
            }
            int length = WriteOffers(player,plan);
            if (endpoint == null) DisplayPage(page,length);
            else Send(page, endpoint, length);
        }

        private bool DisplayPage(byte[] bytes,int length)
        {
            if (PosePacket.Read(bytes, 32) != choiceId || PosePacket.Read(bytes, 40) > 10000 ||
                PosePacket.Read(bytes, 36) > PosePacket.Read(bytes, 40) || !DisplayOffers(bytes,length))
                return false;
            pendingChoice = false;
            PageStart = (int)PosePacket.Read(bytes, 36);
            StashCount = (int)PosePacket.Read(bytes, 40);
            HasPage = true;
            for (int i = 0; i < Rows; i++) Visible[i] = PosePacket.Read(bytes, 56 + 4 * i);
            return true;
        }

        private bool ApplyChoice(ulong id, uint seq, uint action, uint item, uint epoch, uint revision, long now)
        {
            if (!plans.TryGetValue(id, out var plan) ||
                seq != unchecked(plan.Sequence + 1) || action > Unlist) return false;
            plan.Sequence = seq;
            plan.Result = TradeResult.None;
            if (revision != plan.Revision) plan.Result = TradeResult.Changed;
            else if (action >= ListItem) TradeChoice(id,plan,action,item,epoch);
            else if (action == Previous) plan.Start = Math.Max(0, plan.Start - Rows);
            else if (action == Next)
            {
                if (plan.Start + Rows < plan.Contents.Length) plan.Start += Rows;
            }
            else
            {
                int i = plan.Start + (int)action;
                bool deposit = action == Deposit;
                if ((deposit ? item != 0 && epoch != 0 : i < plan.Contents.Length && plan.Contents[i] != 0) &&
                    MoveStashItem?.Invoke(id, deposit ? -1 : i, item, epoch, now) == true)
                {
                    RefreshStash(id);
                }
            }
            nextPage = 0;
            return true;
        }

        public bool Choose(int action, long now, uint item = 0, uint epoch = 0)
        {
            if (CampaignSeed.HasValue || !HasPage || pendingChoice ||
                action < 0 || action > Unlist) return false;
            if (host == null)
            {
                if (!ApplyChoice(LocalId, choiceId + 1, (uint)action, item, epoch, StashRevision, now)) return false;
                choiceId++;
                PublishPage(LocalId, null);
                return true;
            }
            PosePacket.WriteHeader(choice, session, room, 20, LocalId);
            PosePacket.Write(choice, 32, ++choiceId);
            PosePacket.Write(choice, 36, (uint)action);
            PosePacket.Write(choice, 40, item);
            PosePacket.Write(choice, 44, epoch);
            PosePacket.Write(choice,48,StashRevision);
            if (action == BuyItem) Guard.Ask((int)epoch, now); // A purchase carries its price here.
            pendingChoice = true;
            nextChoice = 0;
            return true;
        }

        internal void RefreshStash(ulong id)
        {
            if (host != null || CampaignSeed.HasValue || ReadStash == null || !plans.TryGetValue(id, out var plan)) return;
            plan.Contents = ReadStash(id);
            plan.Revision++;
            if (plan.Sale != null && !ReferenceEquals(plan.Sale.Record,TradeRecord?.Invoke(id,plan.Sale.Index))) Delist(id);
            if (plan.Start >= plan.Contents.Length) plan.Start = Math.Max(0,(plan.Contents.Length-1)/Rows*Rows);
            nextPage = 0;
        }

        private void TickStash(long now)
        {
            if (CampaignSeed.HasValue) return;
            if (host != null)
            {
                if (!pendingChoice || now < nextChoice) return;
                Send(choice, host, ChoiceSize);
                nextChoice = now + 150;
            }
            else if (ReadStash != null && now >= nextPage)
            {
                nextPage = now + 200;
                PublishPage(LocalId, null);
                foreach (var route in routes)
                    if (profiles.ContainsKey(route.Key)) PublishPage(route.Key, route.Value);
            }
        }

        private bool ReceiveStash(IPEndPoint source, int length, long now)
        {
            if (!CampaignEnabled || CampaignSeed.HasValue) return false;
            if (host != null)
                return length >= PageSize && length <= page.Length && PosePacket.ReadHeader(incoming, length, session, room, 19, length,
                    out var player) && player == LocalId && DisplayPage(incoming,length);
            return PosePacket.ReadHeader(incoming, length, session, room, 20, ChoiceSize, out var id) &&
                routes.TryGetValue(id, out var endpoint) && endpoint.Equals(source) &&
                ApplyChoice(id, PosePacket.Read(incoming, 32), PosePacket.Read(incoming, 36), PosePacket.Read(incoming, 40), PosePacket.Read(incoming, 44), PosePacket.Read(incoming,48), now);
        }
    }
}
