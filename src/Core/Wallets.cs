using System.Collections.Generic;

namespace RetubedCoop
{
    // The host supplies coin identities and denominations.
    public sealed class Wallets
    {
        private readonly Dictionary<ulong, int> balances = new Dictionary<ulong, int>();
        private readonly HashSet<uint> deposits = new HashSet<uint>();

        private readonly Dictionary<ulong, CampaignAccount> accounts = new Dictionary<ulong, CampaignAccount>();
        internal CampaignAccount Account(ulong player) => accounts.TryGetValue(player,out var account) ? account : null;

        private bool Blocked(ulong player) => Account(player)?.CheckoutBlocked == true;

        public void Bind(ulong player, CampaignAccount account)
        {
            if (player == 0 || account == null || balances.ContainsKey(player))
                throw new System.InvalidOperationException("Invalid wallet binding.");
            accounts.Add(player, account);
            balances.Add(player, account.Balance);
        }

        private readonly Dictionary<ulong,int> cashBases = new Dictionary<ulong,int>();
        internal void LinkCash(ulong player,int opened) => cashBases[player] = opened;
        internal int? CashTotal(ulong player) => cashBases.TryGetValue(player,out int opened)
            ? accounts[player].Balance - opened : (int?)null;

        internal void Refresh(ulong player) => balances[player] = accounts[player].Balance;

        private void Set(ulong player, int value)
        {
            if (accounts.TryGetValue(player, out var account)) account.Save(value);
            balances[player] = value;
        }

        // Keep the saved balance intact until the campaign has loaded. Held
        // funds are unavailable at an ATM, but deposits still count in full.
        private readonly Dictionary<ulong, int> reservations = new Dictionary<ulong, int>();
        private int Total(ulong player) => balances.TryGetValue(player, out var value) ? value : 0;
        private readonly Dictionary<ulong,int> payouts = new Dictionary<ulong,int>();
        public int Balance(ulong player) => Total(player) - (reservations.TryGetValue(player, out var held) ? held : 0)
            - (payouts.TryGetValue(player,out var cash) ? cash : 0);

        // Synchronous on the host game thread. No physics or network tick can
        // expose the staged coin before the durable balance change succeeds.
        internal bool PayCash(ulong player,int amount,System.Func<System.Action> stage,System.Func<bool> settle = null)
        {
            if (player == 0 || Blocked(player) || amount <= 0 || stage == null || payouts.ContainsKey(player) ||
                amount > Balance(player)) return false;
            payouts.Add(player,amount);
            try
            {
                var discard = stage();
                if (discard == null) return false;
                // Keep the reentry guard while the durable checkout rechecks the
                // available balance and debits it through Withdraw.
                bool paid = false;
                try
                {
                    if (settle == null) Set(player,Total(player)-amount);
                    else
                    {
                        payouts[player] = 0;
                        if (!settle()) return false;
                    }
                    return paid = true;
                }
                finally { if (!paid) discard(); }
            }
            finally { payouts.Remove(player); }
        }

        public bool Reserve(ulong player, int price)
        {
            if (player == 0 || Blocked(player) || price <= 0 || reservations.ContainsKey(player) || price > Balance(player)) return false;
            reservations.Add(player, price);
            return true;
        }

        public bool Commit(ulong player)
        {
            if (Blocked(player) || !reservations.TryGetValue(player, out int price)) return false;
            Set(player, Total(player) - price);
            reservations.Remove(player);
            return true;
        }

        public void Cancel(ulong player) => reservations.Remove(player);

        public bool Deposit(ulong player, uint item, int denomination) => Deposit(player,item,denomination,null);

        internal bool Deposit(ulong player, uint item, int denomination, System.Action staged)
        {
            if (player == 0 || Blocked(player) || item == 0 || denomination <= 0 ||
                Total(player) > int.MaxValue - denomination || !deposits.Add(item)) return false;
            int next = Total(player) + denomination;
            bool committed = false;
            try
            {
                if (accounts.TryGetValue(player,out var account)) account.CreditDeposit(next,staged,out committed);
                else committed = true;
                return true;
            }
            finally
            {
                // Only an unpublished decision leaves this coin transferable.
                if (committed) balances[player] = next;
                else deposits.Remove(item);
            }
        }

        public bool Withdraw(ulong player, int amount, System.Func<bool> spawn)
        {
            if (player == 0 || Blocked(player) || amount <= 0 || amount > Balance(player)) return false;
            Set(player, balances[player] - amount);
            bool paid = false;
            try { return paid = spawn(); }
            finally { if (!paid) Set(player, balances[player] + amount); }
        }
    }
}
