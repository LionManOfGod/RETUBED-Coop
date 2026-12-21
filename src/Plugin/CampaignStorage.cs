using System;
using System.Collections.Generic;
using System.IO;
using Footlong;
using Footlong.Serialization;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed class CampaignStorage : IDisposable
    {
        private static CampaignStorage active;
        private readonly Harmony patch = new Harmony("org.retubed.coop.stash");
        private readonly Dictionary<ulong, CampaignAccount> accounts = new Dictionary<ulong, CampaignAccount>();
        private readonly Dictionary<ulong, Guid> owners = new Dictionary<ulong, Guid>();
        private readonly PoseSession session;
        private readonly Wallets wallets;
        private readonly string slot;
        private readonly bool trial;

        public CampaignStorage(PoseSession session, Wallets wallets, string directory, bool trial)
        {
            this.session = session;
            this.wallets = wallets;
            this.trial = trial;
            slot = directory;
            session.ProfileJoined += Bind;
        }

        private string Folder(ulong player) => Path.Combine(slot, player == session.LocalId ? "host" : "guests");

        private void Bind(ulong player, Guid profile)
        {
            var account = new CampaignAccount(Folder(player), profile);
            wallets.Bind(player, account);
            accounts.Add(player, account);
            owners.Add(player, profile);
            Debug.Log($"[Stash] Loaded host={player == session.LocalId} items={account.Stash.Count}");
        }

        public void BeginFacility()
        {
            active = this;
            patch.Patch(AccessTools.Method(typeof(Facility), "ExtractLoot"),
                prefix: new HarmonyMethod(typeof(CampaignStorage), nameof(Before)),
                postfix: new HarmonyMethod(typeof(CampaignStorage), nameof(After)));
        }

        private static void Before(List<CompoundObjectState> ___extractedLoot, out int __state)
        {
            __state = ___extractedLoot.Count;
        }

        private static void After(List<CompoundObjectState> ___extractedLoot, int __state)
        {
            if (active == null || __state >= ___extractedLoot.Count) return;
            var added = ___extractedLoot.GetRange(__state, ___extractedLoot.Count - __state);
            active.Append(active.session.LocalId, added);
        }

        public void ExtractGuest(ulong player, Interactable item)
        {
            // Save the original host object, never a serialized graph supplied by a peer.
            var state = ObjectSerialization.SaveObjectState(item.gameObject, true);
            if (state == null || state.Objects.Count != 1) throw new InvalidDataException("Invalid guest extraction.");
            Append(player, new List<CompoundObjectState> { state });
        }

        private void Append(ulong player, List<CompoundObjectState> added)
        {
            var account = accounts[player];
            var records = new string[added.Count];
            for (int i = 0; i < records.Length; i++)
                records[i] = JsonConvert.SerializeObject(added[i], SaveManager.GetJsonSettings());
            account.Save(account.Balance, records);
            if (!trial) return;
            var reopened = new CampaignAccount(Folder(player), owners[player]);
            if (reopened.Balance != account.Balance || reopened.Stash.Count != account.Stash.Count)
                throw new InvalidDataException("Co-op account reload mismatch.");
            for (int i = 0; i < records.Length; i++)
            {
                var json = reopened.Stash[reopened.Stash.Count - records.Length + i];
                var saved = JsonConvert.DeserializeObject<CompoundObjectState>(json, SaveManager.GetJsonSettings());
                if (json != records[i] || saved.Objects.Count != added[i].Objects.Count ||
                    saved.Objects[0].InstanceSeed != added[i].Objects[0].InstanceSeed ||
                    saved.Objects[0].ItemDef.GetAsset() != added[i].Objects[0].ItemDef.GetAsset())
                    throw new InvalidDataException("Co-op stash item reload mismatch.");
            }
            Debug.Log($"[Stash] PASS reload host={player == session.LocalId} items={reopened.Stash.Count}");
        }

        public void VerifyHost(CombatItems items, Vector3 position)
        {
            if (!trial) throw new InvalidOperationException("Account fixture requires a disposable profile.");
            var id = session.LocalId;
            var host = accounts[id];
            if (host.Stash.Count != 0 || host.Balance != 0) throw new InvalidOperationException("Unexpected host state.");
            var fixture = Items.SpawnItem(items.TrialItem("extref://footlong.base/MetalContainer_Small"),
                position, Quaternion.identity);
            try
            {
                Singleton<Facility>.I.ExtractLoot(new List<Storable> { fixture.GetComponent<Storable>() });
                if (host.Stash.Count != 1 || !wallets.Deposit(id, uint.MaxValue, 50) ||
                    wallets.Withdraw(id, 30, () => false) || !wallets.Withdraw(id, 10, () => true))
                    throw new InvalidOperationException("Host storage fixture failed.");
                var reopened = new CampaignAccount(Folder(id), owners[id]);
                if (reopened.Balance != 40 || reopened.Stash.Count != 1 || reopened.Stash[0] != host.Stash[0])
                    throw new InvalidDataException("Host wallet changed stash.");
                Debug.Log("[Stash] PASS native host extraction and saved wallet=40");
            }
            finally { UnityEngine.Object.Destroy(fixture); }
        }

        public void Dispose()
        {
            session.ProfileJoined -= Bind;
            if (active != this) return;
            active = null;
            patch.UnpatchSelf();
        }
    }
}
