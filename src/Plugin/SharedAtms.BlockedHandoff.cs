using System;
using System.IO;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        internal bool IsBlockedHandoffReader(Guid id,bool guest) =>
            id == new Guid(session) && CampaignEnabled && !Playing && !Sandbox && !Returning &&
            LocalEndpoint.Address.Equals(System.Net.IPAddress.Loopback) &&
            (guest ? HostEndpoint?.Address.Equals(System.Net.IPAddress.Loopback) == true : HostEndpoint == null);
    }

    internal sealed partial class SharedAtms
    {
        private readonly bool blockedHandoff;
        private Machine firstSlot;
        private uint refusedId;
        private int refusedTicks;
        private float lastRefusal;
        private long priorCooldown;
        private bool verifyingRefusal;

        internal static bool BlockedHandoff => active?.blockedHandoff == true;
        internal static uint RefusedCoin => active.refusedId;

        private bool ValidateBlockedHandoff()
        {
            string Env(string name) => Environment.GetEnvironmentVariable("RETUBED_COOP_" + name);
            string token = Env("TRIAL_BLOCKED_HANDOFF");
            if (string.IsNullOrEmpty(token)) return false;
            if (!Guid.TryParseExact(token,"D",out var id) || id == Guid.Empty || token != id.ToString("D") ||
                token != Env("SESSION") || !session.IsBlockedHandoffReader(id,guest) ||
                !FieldVendos.TrialProfile(guest ? "Guest" : "Host") || trial || (!guest && hub == null) ||
                Env("SLOT") != "1" || Env("MENU") != "0" || Env("RESUME") != "0" ||
                Env("TRIAL_STORE") != "0" || Env("TRIAL_BUNDLE") != "1" || Env("TRIAL_CASH") != "1" ||
                !string.IsNullOrEmpty(Env("TRIAL_HUB_SHOPS")) ||
                new[] { "PARTIAL","SCOOP","SPLIT_PURCHASE","DEPOSIT","TRADE","MOVED_ATM","PRE_CREDIT" }
                    .Any(name => Env("TRIAL_" + name) != "0"))
                throw new InvalidOperationException("Blocked handoff requires a new isolated ATM reader.");
            var profile = new DirectoryInfo(Env("DATA"));
            for (var dir = profile; dir != null; dir = dir.Parent)
                if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Unexpected ATM profile.");
            var proof = new DirectoryInfo(Path.Combine(profile.Parent.Parent.Parent.FullName,"purchase-" + token));
            var committed = new FileInfo(Path.Combine(proof.FullName,"committed"));
            if (!string.Equals(Env("PURCHASE_LAB"),proof.FullName,StringComparison.OrdinalIgnoreCase) ||
                !proof.Exists || (proof.Attributes & FileAttributes.ReparsePoint) != 0 ||
                !committed.Exists || (committed.Attributes & FileAttributes.ReparsePoint) != 0 ||
                proof.GetFileSystemInfos().Any(f => f.Name != "committed"))
                throw new InvalidOperationException("Unexpected blocked handoff evidence.");
            return true;
        }

        // Stand in for a failed refund on the disposable guest binding. The
        // actual interruption and refund are covered by the core tests.
        private void BeforeRefusal(Machine machine,ulong holder,Interactable coin,int denomination)
        {
            if (verifyingRefusal) throw new InvalidOperationException("Previous blocked contact failed.");
            verifyingRefusal = true;
            var account = wallets.Account(holder);
            uint id = shared.LooseId(coin);
            if (!passed || contacts != 1 || firstSlot != machine || machine != test || denomination != 50 ||
                coin != remainder || id == 0 || holder != session.Tracks.Keys.Single() || guest ||
                wallets.Balance(session.LocalId) != 50 || wallets.Balance(holder) != 0 ||
                account == null || account.Balance != 0 || !account.Exists ||
                account.CheckoutBlocked != (refusedTicks != 0) || (refusedTicks != 0 && id != refusedId))
                throw new InvalidOperationException("Unexpected guest coin before blocked deposit.");
            if (refusedTicks == 0)
            {
                account.VerifyCheckout(0,false);
                account.BlockCheckout();
                refusedId = id;
                priorCooldown = machine.NextDeposit;
            }
        }

        private void AfterRefusal(Machine machine,ulong holder,Interactable coin)
        {
            if (!verifyingRefusal || !coin || !coin.isActiveAndEnabled || shared.CurrentHolder(coin,now) != holder ||
                shared.FindBody(refusedId) != coin || !wallets.Account(holder).CheckoutBlocked ||
                wallets.Account(holder).Balance != 0 || wallets.Balance(holder) != 0 ||
                machine.NextDeposit != priorCooldown || contacts != 1)
                throw new InvalidOperationException("Refusal changed the coin, wallet or cooldown.");
            // Several colliders can report the same physics step.
            if (refusedTicks == 0 || Time.fixedTime > lastRefusal)
            {
                lastRefusal = Time.fixedTime;
                if (refusedTicks < 2) refusedTicks++;
            }
            verifyingRefusal = false;
        }

        private bool VerifyRefusedHandoff(uint content,ulong holder)
        {
            if (verifyingRefusal || contacts != 1 || wallets.Balance(session.LocalId) != 50 ||
                wallets.Balance(holder) != 0 || wallets.Account(session.LocalId).CheckoutBlocked)
                throw new InvalidOperationException("Unexpected outcome of blocked ATM contact.");
            if (refusedTicks < 2) return false;
            var state = shared.States().Single(x => x.Content == content);
            if (!remainder || content != trialCoin || state.Id != refusedId || state.Owner != holder ||
                state.Hand != Side.Right || shared.FindBody(refusedId) != remainder ||
                shared.CurrentHolder(remainder,now) != holder || !wallets.Account(holder).CheckoutBlocked ||
                firstSlot.NextDeposit != priorCooldown)
                throw new InvalidOperationException("Blocked guest lost the remainder.");
            wallets.Account(session.LocalId).VerifyCheckout(50,false);
            wallets.Account(holder).VerifyCheckout(0,false);
            Debug.Log($"[ATM] PASS blocked checkout coin id={refusedId} content={content} refused=2 host=50 guest=0");
            return true;
        }

        internal static bool ConfirmBlockedCoin(uint id,uint content)
        {
            var bank = active;
            if (!bank.blockedHandoff || bank.verifyingRefusal || id == 0 || content != bank.trialCoin ||
                id != (bank.guest ? bank.firstCoin : bank.refusedId))
                throw new InvalidOperationException("Wrong blocked handoff identity.");
            if (!bank.guest) return true;
            if (bank.session.LocalBalance != 0) throw new InvalidOperationException("Blocked guest received cash.");
            var coins = bank.shared.States().Where(x => x.Content == content).ToArray();
            return coins.Length == 1 && coins[0].Id == id && coins[0].Owner == bank.session.LocalId &&
                coins[0].Hand == Side.Right;
        }
    }

    internal sealed partial class SharedStores
    {
        private bool FinishBlockedHandoff()
        {
            if (File.Exists(Proof("collected"))) throw new InvalidOperationException("Unexpected normal credit.");
            var values = File.ReadAllText(Proof("blocked")).Split(' ');
            if (values.Length != 2 || !uint.TryParse(values[0],out var id) || !uint.TryParse(values[1],out var content))
                throw new InvalidOperationException("Invalid blocked handoff.");
            if (!SharedAtms.ConfirmBlockedCoin(id,content)) return false;
            if (!guest) return File.Exists(Proof("finished"));
            Debug.Log($"[ATM] PASS held blocked coin id={id} content={content} hand=Right balance=0");
            Signal("finished","seen");
            return true;
        }
    }
}
