using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Footlong;
using Footlong.Content;
using Footlong.VendOS.RecyclR;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // A guest plays with the host's base upgrades. The recycler and the shops go by the
    // host's level alone. Storage, stash pages and the extraction container go by whichever of the two is higher,
    // so nobody's own things stop fitting. The guest's save keeps its own levels: only
    // the places that use a level are redirected, and the upgrade screen is not. The
    // stash is the exception. Its upgrade is raised to the host's level for good.
    internal static class HostUpgrades
    {
        private static PoseSession session;
        private static bool guest;
        private static KeyValuePair<uint, FacilityFlagDef>[] flags;
        private static readonly Dictionary<FacilityFlagDef, uint> ids = new Dictionary<FacilityFlagDef, uint>();
        private static string sent;
        private static long nextSend;

        // Before any of these runs for the first time, or the small ones are built in elsewhere.
        internal static void Patch(Harmony patch)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(HostUpgrades), name);
            patch.Patch(AccessTools.Method(typeof(RecyclR), "UpdateItems"), transpiler: Hook(nameof(HostLevel)));
            patch.Patch(AccessTools.Method(typeof(Store), "GetDiscountMultiplier"), transpiler: Hook(nameof(HostLevel)));
            patch.Patch(AccessTools.Method(typeof(EconomyManager), nameof(EconomyManager.GetCurrencyCaps)), transpiler: Hook(nameof(HigherLevel)));
            // The size of the extraction container, chosen while a level loads.
            patch.Patch(AccessTools.Method(AccessTools.FirstInner(typeof(PneumaticStation), t => t.Name.Contains("CreateContainer")), "MoveNext"), transpiler: Hook(nameof(HigherLevel)));
            patch.Patch(AccessTools.PropertyGetter(typeof(InVentO), "ValidPageCount"), transpiler: Hook(nameof(HigherLevel)));
            patch.Patch(AccessTools.Method(typeof(EconomyManager), nameof(EconomyManager.AddCurrency)), transpiler: Hook(nameof(KeepFull)));
        }

        private static IEnumerable<CodeInstruction> Redirect(IEnumerable<CodeInstruction> code, MethodInfo from, string to, int least)
        {
            int count = 0;
            foreach (var step in code)
            {
                if (step.Calls(from)) { step.opcode = OpCodes.Call; step.operand = AccessTools.Method(typeof(HostUpgrades), to); count++; }
                yield return step;
            }
            if (count < least) throw new InvalidOperationException("The game reads its upgrades in another way now: " + to);
        }

        private static readonly MethodInfo read = AccessTools.Method(typeof(FlagManager), nameof(FlagManager.GetFlagValue));
        private static IEnumerable<CodeInstruction> HostLevel(IEnumerable<CodeInstruction> code) => Redirect(code, read, nameof(OfHost), 1);
        private static IEnumerable<CodeInstruction> HigherLevel(IEnumerable<CodeInstruction> code) => Redirect(code, read, nameof(Higher), 1);
        private static IEnumerable<CodeInstruction> KeepFull(IEnumerable<CodeInstruction> code) =>
            Redirect(code, AccessTools.Method(typeof(EconomyManager), nameof(EconomyManager.GetCurrencyCaps)), nameof(RoomFor), 1);

        internal static int OfHost(FacilityFlagDef flag)
        {
            int own = FlagManager.GetFlagValue(flag);
            return guest && session?.Upgrades != null && session.Upgrades.TryGetValue(Id(flag), out int level) ? Mathf.Clamp(level, flag.MinValue, flag.MaxValue) : own;
        }

        internal static int Higher(FacilityFlagDef flag) => Mathf.Max(FlagManager.GetFlagValue(flag), OfHost(flag));

        // The game cuts what is over the limit the next time something is added. What a
        // guest saved up under the host's higher limit has to last in their own game.
        private static Currencies RoomFor()
        {
            var limit = EconomyManager.GetCurrencyCaps();
            var now = EconomyManager.GetCurrencies();
            limit.Meat = Mathf.Max(limit.Meat, now.Meat);
            limit.Metal = Mathf.Max(limit.Metal, now.Metal);
            limit.Mustard = Mathf.Max(limit.Mustard, now.Mustard);
            return limit;
        }

        private static uint Id(FacilityFlagDef flag)
        {
            if (ids.TryGetValue(flag, out uint id)) return id;
            id = 2166136261;
            foreach (char ch in flag.RefId.ToString()) id = unchecked((id ^ ch) * 16777619);
            ids[flag] = id;
            return id;
        }

        internal static void Open(PoseSession next, bool client)
        {
            if (session == next) return;
            Close();
            session = next;
            guest = client;
            session.UpgradesChanged += Refresh;
            if (session.Upgrades != null) Refresh();
        }

        internal static void Close()
        {
            if (session == null) return;
            session.UpgradesChanged -= Refresh;
            session = null;
            sent = null;
            nextSend = 0;
            // A game that is closing has unloaded its upgrades already.
            try { if (guest) Refresh(); }
            catch (Exception e) { Debug.LogWarning("[Coop] Upgrades were not refreshed: " + (e.InnerException ?? e).Message); }
            guest = false;
        }

        // Host: tells the levels when one changes, and now and then for who joined since.
        internal static void Update(long now)
        {
            if (session == null || now < nextSend || !Singleton<FlagManager>.I) return;
            nextSend = now + 500;
            if (guest) { RaiseStash(); return; }
            flags ??= ContentLoadManager.GetAssetsOfType<BaseUpgradeDef>().Where(u => u && u.Flag).Select(u => u.Flag).Distinct()
                .Select(f => new KeyValuePair<uint, FacilityFlagDef>(Id(f), f)).OrderBy(f => f.Key).ToArray();
            var levels = flags.Select(f => new KeyValuePair<uint, int>(f.Key, FlagManager.GetFlagValue(f.Value))).ToArray();
            string text = string.Join(",", levels.Select(l => l.Value));
            if (text == sent && now % 4000 > 500) return;
            if (!session.PublishUpgrades(levels)) return;
            if (text != sent) Debug.Log("[Upgrades] Host levels: " + string.Join(" ", flags.Select((f, i) => f.Value.name + "=" + levels[i].Value)));
            sent = text;
        }

        private const string Stash = "InventoryCapacity";
        private static FacilityFlagDef stash;
        internal static int Raised;

        // Never down. The game saves it and shows the new pages itself.
        private static void RaiseStash()
        {
            if (session.Upgrades == null) return;
            if (!stash) stash = ContentLoadManager.GetAssetsOfType<BaseUpgradeDef>().Where(u => u && u.Flag && u.Flag.name == Stash).Select(u => u.Flag).FirstOrDefault();
            if (!stash) return;
            int own = FlagManager.GetFlagValue(stash), level = OfHost(stash);
            if (level <= own) return;
            FlagManager.SetFlagValue(stash, level);
            Raised++;
            Debug.Log($"[Upgrades] This player's stash upgrade went from level {own} to the host's {level}.");
        }

        private static readonly MethodInfo pages = AccessTools.Method(typeof(InVentO), "UpdatePageCount");
        private static void Refresh()
        {
            if (session?.Upgrades != null) Debug.Log($"[Upgrades] Using the host's {session.Upgrades.Count} upgrade levels.");
            if (!Singleton<InventoryManager>.I) return;
            foreach (var station in UnityEngine.Object.FindObjectsByType<InVentO>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) pages.Invoke(station, null);
        }

        // The host buys everything. The guest has to work with that and keep its own levels.
        private static long triedAt;
        private static int[] own;
        internal static bool Trial(long now)
        {
            var defs = ContentLoadManager.GetAssetsOfType<BaseUpgradeDef>().Where(u => u && u.Flag).ToArray();
            var station = UnityEngine.Object.FindFirstObjectByType<InVentO>();
            int Pages() => station ? (int)AccessTools.PropertyGetter(typeof(InVentO), "ValidPageCount").Invoke(station, null) : -1;
            if (triedAt == 0)
            {
                triedAt = now;
                own = defs.Select(d => FlagManager.GetFlagValue(d.Flag)).ToArray();
                Debug.Log($"[Upgrades] before caps={EconomyManager.GetCurrencyCaps()} pages={Pages()} " + string.Join(" ", defs.Select((d, i) => d.name + "=" + own[i] + "/" + d.Levels.Count)));
                if (!guest) foreach (var def in defs) FlagManager.SetFlagValue(def.Flag, def.Levels.Count);
                return false;
            }
            if (!guest) return now - triedAt > 3000;
            if (now - triedAt > 30000) throw new TimeoutException("The host's upgrades never arrived.");
            if (session.Upgrades == null || defs.Any(d => OfHost(d.Flag) != d.Levels.Count) || Raised == 0) return false;
            if (defs.Where((d, i) => FlagManager.GetFlagValue(d.Flag) != (d.Flag.name == Stash ? d.Levels.Count : own[i])).Any()) throw new InvalidOperationException("The guest's own upgrades changed.");
            var pageFlag = ((ExternalReference<FacilityFlagDef>)AccessTools.Field(typeof(InVentO), "pageCountFlag").GetValue(station)).GetAsset();
            if (Pages() != Higher(pageFlag) + 1 || defs.All(d => d.Flag != pageFlag)) throw new InvalidOperationException($"The stash has {Pages()} pages, and its upgrade is {pageFlag.name}.");
            Debug.Log($"[OwnTrial] PASS the guest uses the host's upgrades: caps={EconomyManager.GetCurrencyCaps()} pages={Pages()}, own levels kept but for the stash, now {FlagManager.GetFlagValue(pageFlag)}.");
            return true;
        }
    }
}
