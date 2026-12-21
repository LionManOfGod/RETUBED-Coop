using System.Collections.Generic;

namespace RetubedCoop
{
    // The host supplies coin identities and denominations.
    public sealed class Wallets
    {
        private readonly Dictionary<ulong, int> balances = new Dictionary<ulong, int>();
        private readonly HashSet<uint> deposits = new HashSet<uint>();

        public int Balance(ulong player) => balances.TryGetValue(player, out var value) ? value : 0;

        public bool Deposit(ulong player, uint item, int denomination)
        {
            if (player == 0 || item == 0 || denomination <= 0 ||
                Balance(player) > int.MaxValue - denomination || !deposits.Add(item)) return false;
            balances[player] = Balance(player) + denomination;
            return true;
        }

        public bool Withdraw(ulong player, int amount, System.Func<bool> spawn)
        {
            if (player == 0 || amount <= 0 || amount > Balance(player)) return false;
            balances[player] -= amount;
            bool paid = false;
            try { return paid = spawn(); }
            finally { if (!paid) balances[player] += amount; }
        }
    }
}
