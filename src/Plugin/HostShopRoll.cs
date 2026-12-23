using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // No shared entities, actor or tills on a template. Use the native
    // selector and packing logic with fresh shelves and an isolated list.
    internal sealed class HostShopRoll
    {
        private static readonly Dictionary<Store,HostShopRoll> jobs = new();
        private static readonly FieldInfo sections = AccessTools.Field(typeof(Store),"sections");
        private static readonly FieldInfo packaging = AccessTools.Field(typeof(Store),"boxDef");
        private static readonly FieldInfo inventory = AccessTools.Field(typeof(Store),"boxesForSale");
        private static readonly MethodInfo roll = AccessTools.Method(typeof(Store),"RestockStoreAsync");
        private static readonly Harmony patch = new("lionmanofgod.coop.trial.hoststock");
        private static bool installed;
        private readonly List<GameObject> disposable = new();
        private readonly Dictionary<StoreShelf,StoreShelf> slots = new();

        private CampaignStock.Box[] result;
        private Exception failure;
        internal bool Ready
        {
            get
            {
                if (failure != null) throw new InvalidOperationException("Host shop roll failed.",failure);
                return result != null;
            }
        }
        internal IReadOnlyList<CampaignStock.Box> Stock => Ready ? result : null;

        private static void Install()
        {
            if (installed) return;
            try
            {
                patch.Patch(AccessTools.Method(typeof(Store),"SaveCurrentStock"),
                    prefix:new HarmonyMethod(typeof(HostShopRoll),nameof(PermitSave)));
                patch.Patch(AccessTools.Method(typeof(Store),"TrySpawnItemFixedPrice"),
                    transpiler:new HarmonyMethod(typeof(HostShopRoll),nameof(WatchCreation)));
                installed = true;
            }
            catch { patch.UnpatchSelf(); throw; }
        }
        private static bool PermitSave(Store __instance) => !jobs.ContainsKey(__instance);

        // Keep both hooks until *all* asynchronous jobs have finished, even if
        // their SharedStores owner has already left. No live campaign callback.
        internal static bool Drain()
        {
            if (jobs.Count != 0) return false;
            if (installed) patch.UnpatchSelf();
            installed = false;
            return true;
        }

        private static IEnumerable<CodeInstruction> WatchCreation(IEnumerable<CodeInstruction> code)
        {
            var spawn = AccessTools.Method(typeof(Items),nameof(Items.SpawnItem),new[]{ typeof(ItemDef) });
            int calls = 0;
            foreach (var op in code)
            {
                yield return op;
                if (!op.Calls(spawn)) continue;
                calls++;
                yield return new CodeInstruction(OpCodes.Dup);
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return CodeInstruction.Call(typeof(HostShopRoll),nameof(Record));
            }
            if (calls != 1) throw new InvalidOperationException("Changed native box creation path.");
        }

        private static void Record(GameObject item,Store owner)
        {
            if (!jobs.TryGetValue(owner,out var job)) return;
            if (!item) throw new InvalidOperationException("Missing generated box.");
            job.disposable.Add(item);
            item.SetActive(false);
        }

        private GameObject Dormant(Transform reference)
        {
            var child = new GameObject("Coop stock template");
            child.SetActive(false);
            disposable.Add(child);
            child.transform.SetParent(reference,false);
            return child;
        }

        private StoreShelf CopyShelf(StoreShelf source)
        {
            if (!source) throw new InvalidOperationException("Missing source shelf.");
            if (slots.TryGetValue(source,out var found)) return found;
            var shelf = Dormant(source.transform).AddComponent<StoreShelf>();
            shelf.size = source.size;
            slots.Add(source,shelf);
            return shelf;
        }

        internal HostShopRoll(PoseSession session,Store source,CombatItems catalog)
        {
            if (!HubShopRuntime.CanRoll(session,source) || !source.isActiveAndEnabled ||
                !source.storeDef.TryGetAsset(out var def) ||
                CampaignTravel.RoomBit(def.facilityFlag.RefId) is not (2u or 4u or 8u or 16u))
                throw new InvalidOperationException("Invalid host stock generator.");
            Install();
            Generate(source,catalog);
        }

        // Deliberately do not wait twice on the pooled native Awaitable.
        // The result is polled by the owning SharedStores instance, never
        // pushed to an account, native save or subsequent scene on completion.
        private async void Generate(Store source,CombatItems catalog)
        {
            Store template = null;
            try
            {
                template = Dormant(source.transform).AddComponent<Store>();
                template.storeDef = source.storeDef;
                template.discountUpgrade = source.discountUpgrade;
                packaging.SetValue(template,packaging.GetValue(source));
                var originals = (Store.Section[])sections.GetValue(source);
                sections.SetValue(template,originals.Select(s => new Store.Section {
                    id=s.id, shelves=s.shelves.Select(CopyShelf).ToArray()
                }).ToArray());
                jobs.Add(template,this);
                await (Awaitable)roll.Invoke(template,null);
                if (!source || !template) throw new InvalidOperationException("Shop scene changed during generation.");
                var list = (List<StoreBox>)inventory.GetValue(template);
                var boxes = new List<CampaignStock.Box>();
                foreach (var box in list)
                {
                    if (!box || box.store != template || !box.Purchasable || box.Purchased ||
                        box.gameObject.activeSelf || !disposable.Contains(box.gameObject) ||
                        !box.Contents || !catalog.TryGetId(box.Contents,out uint product))
                        throw new InvalidOperationException("Unowned or invalid generated stock.");
                    var p = source.transform.InverseTransformPoint(box.transform.position);
                    var q = Quaternion.Inverse(source.transform.rotation)*box.transform.rotation;
                    boxes.Add(new CampaignStock.Box(new ItemState.Offer(product,box.ContentsQuantity,box.Price),
                        new TrackedPose(p.x,p.y,p.z,q.x,q.y,q.z,q.w),box.storeSectionID ?? ""));
                }
                result = boxes.ToArray();
            }
            catch (Exception error) { failure = error; }
            finally
            {
                if (!ReferenceEquals(template,null)) jobs.Remove(template);
                foreach (var obj in disposable) if (obj) Object.Destroy(obj);
                disposable.Clear();
                slots.Clear();
            }
        }
    }
}
