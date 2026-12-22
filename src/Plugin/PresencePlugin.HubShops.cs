using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Save;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // One observation after host order restoration / guest local capture,
        // before trial flags, shared stock, tills or co-op actor projections.
        private void InspectHubShops(int? nativeScene = null)
        {
            string token = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HUB_SHOPS");
            string role = guest ? "Guest" : "Host";
            if (string.IsNullOrEmpty(token) || token != Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION") ||
                !FieldVendos.TrialProfile(role) || campaign.Transit.Requested || campaign.Rejoining != null ||
                session.CampaignSeed.HasValue || session.Sandbox) return;

            int sceneHandle = nativeScene ?? this.sceneHandle;
            void Log(string text) => Debug.Log($"[HubShops] role={role} {text}");
            string Id(Component component) => component ? component.GetInstanceID().ToString() : "none";
            string State(Behaviour item) => item
                ? $"self={item.gameObject.activeSelf} hierarchy={item.gameObject.activeInHierarchy} enabled={item.enabled}"
                : "missing";
            T[] All<T>() where T : Component =>
                Object.FindObjectsByType<T>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                    .Where(item => item && item.gameObject.scene.handle == sceneHandle).ToArray();

            var shops = All<Store>();
            var tills = All<StoreCheckOut>();
            var boxes = All<StoreBox>();
            var npcs = All<SosigNPCSpawner>();
            var definitions = ContentLoadManager.GetAssetsOfType<StoreDef>().Where(x => x).ToArray();
            var flags = ContentLoadManager.GetAssetsOfType<FacilityFlagDef>().Where(x => x).ToArray();
            var manager = Object.FindFirstObjectByType<FlagManager>();
            FlagManager.FlagsSaveData data = null;
            if (manager)
            {
                var location = manager.SaveDataLocation;
                SaveManager.CurrentProfile.TryGetComponent<FlagManager.FlagsSaveData>(location.Namespace,location.Name,out data);
            }
            Log($"session={token} scene={sceneHandle} stores={shops.Length} defs={definitions.Length} " +
                $"tills={tills.Length} boxes={boxes.Length} spawners={npcs.Length} flagsLoaded={data != null}");
            foreach (var def in definitions.OrderBy(x => x.RefId.RefId,StringComparer.Ordinal))
            {
                string flagId = def.facilityFlag.RefId;
                var flag = flags.FirstOrDefault(x => x.RefId.RefId == flagId);
                string raw = "none", initial = "none";
                if (flag)
                {
                    initial = flag.InitialValue.ToString();
                    raw = data == null ? "unknown" : data.Flags.TryGetValue(flag.RefId,out int value)
                        ? value.ToString() : "absent";
                }
                Log($"def={def.RefId.RefId} instances={shops.Count(s => s.storeDef.RefId == def.RefId.RefId)} " +
                    $"flag={(string.IsNullOrEmpty(flagId) ? "none" : flagId)} raw={raw} initial={initial}");
            }

            var merchant = AccessTools.Field(typeof(Store),"merchant");
            var reset = AccessTools.Field(typeof(Store),"resetFlagIfMerchantKilled");
            var inventory = AccessTools.Field(typeof(Store),"boxesForSale");
            foreach (var shop in shops.OrderBy(x => x.storeDef.RefId,StringComparer.Ordinal))
            {
                var npc = merchant?.GetValue(shop) as SosigNPCSpawner;
                var listed = inventory?.GetValue(shop) as List<StoreBox>;
                var actor = npc ? npc.Sosig : null;
                Log($"store={Id(shop)} def={shop.storeDef.RefId} {State(shop)} reset={reset?.GetValue(shop)} " +
                    $"merchant={Id(npc)} identity={(npc ? npc.identity.RefId : "none")} " +
                    $"actor={Id(actor)} " +
                    $"listed={listed?.Count ?? -1} bound={boxes.Count(b => b.store == shop)} tills={tills.Count(t => t.store == shop)}");
            }
            foreach (var npc in npcs)
            {
                var actor = npc.Sosig;
                Log($"spawner={Id(npc)} identity={npc.identity.RefId} parent={Id(npc.GetComponentInParent<Store>(true))} " +
                    $"{State(npc)} registered={SosigNPCSpawner.All.Contains(npc)} actor={Id(actor)} " +
                    $"actorActive={(actor && actor.isActiveAndEnabled)}");
            }
            // Include unbound and inactive tills. An uninitialized store may
            // have descendants that are absent from its native inventory list.
            foreach (var till in tills)
                Log($"till={Id(till)} type={till.type} store={Id(till.store)} parent={Id(till.GetComponentInParent<Store>(true))} {State(till)}");
            foreach (var box in boxes)
                Log($"box={Id(box)} store={Id(box.store)} parent={Id(box.GetComponentInParent<Store>(true))} {State(box)} " +
                    $"product={(box.Contents ? box.Contents.RefId.RefId : "none")} quantity={box.ContentsQuantity} " +
                    $"purchasable={box.Purchasable} purchased={box.Purchased}");
            Log("inventory complete");
        }
    }
}
