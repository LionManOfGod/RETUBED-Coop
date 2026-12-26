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
    // Everybody plays with the best level that anyone in the room has of each base upgrade.
    // The saves keep their own levels: only the places that use a level are redirected, and
    // the upgrade screen is not, so each player still buys their own. When the others leave,
    // stash pages beyond a player's own level become the game's overflow pages. Things can
    // still be taken out of those.
    internal static class RoomUpgrades
    {
        private static PoseSession session;
        private static bool guest;
        private static KeyValuePair<uint, FacilityFlagDef>[] flags;
        private static readonly Dictionary<FacilityFlagDef, uint> ids = new Dictionary<FacilityFlagDef, uint>();
        private static string sent, told;
        private static long nextSend;

        // Before any of these runs for the first time, or the small ones are built in elsewhere.
        internal static void Patch(Harmony patch)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(RoomUpgrades), name);
            patch.Patch(AccessTools.Method(typeof(RecyclR), "UpdateItems"), transpiler: Hook(nameof(SquadLevel)));
            patch.Patch(AccessTools.Method(typeof(Store), "GetDiscountMultiplier"), transpiler: Hook(nameof(RoomLevel)));
            patch.Patch(AccessTools.Method(typeof(EconomyManager), nameof(EconomyManager.GetCurrencyCaps)), transpiler: Hook(nameof(RoomLevel)));
            // The size of the extraction container, chosen while a level loads.
            var container = AccessTools.Method(AccessTools.FirstInner(typeof(PneumaticStation), t => t.Name.Contains("CreateContainer")), "MoveNext");
            patch.Patch(container, transpiler: Hook(nameof(RoomLevel)));
            Jumps.Keep(patch, container);
            patch.Patch(AccessTools.PropertyGetter(typeof(InVentO), "ValidPageCount"), transpiler: Hook(nameof(RoomLevel)));
            patch.Patch(AccessTools.Method(typeof(EconomyManager), nameof(EconomyManager.AddCurrency)), transpiler: Hook(nameof(KeepFull)));
        }

        private static IEnumerable<CodeInstruction> Redirect(IEnumerable<CodeInstruction> code, MethodInfo from, string to, int least) =>
            Redirect(code, from, AccessTools.Method(typeof(RoomUpgrades), to), least);
        internal static IEnumerable<CodeInstruction> Redirect(IEnumerable<CodeInstruction> code, MethodInfo from, MethodInfo to, int least)
        {
            int count = 0;
            foreach (var step in code)
            {
                if (step.Calls(from)) { step.opcode = OpCodes.Call; step.operand = to; count++; }
                yield return step;
            }
            if (count < least) throw new InvalidOperationException("The game reads its upgrades in another way now: " + to.Name);
        }

        internal static readonly MethodInfo read = AccessTools.Method(typeof(FlagManager), nameof(FlagManager.GetFlagValue));
        private static IEnumerable<CodeInstruction> RoomLevel(IEnumerable<CodeInstruction> code) => Redirect(code, read, nameof(OfRoom), 1);
        private static IEnumerable<CodeInstruction> SquadLevel(IEnumerable<CodeInstruction> code) => Redirect(code, read, nameof(OfSquad), 1);
        private static IEnumerable<CodeInstruction> KeepFull(IEnumerable<CodeInstruction> code) =>
            Redirect(code, AccessTools.Method(typeof(EconomyManager), nameof(EconomyManager.GetCurrencyCaps)), nameof(RoomFor), 1);

        internal static int OfRoom(FacilityFlagDef flag)
        {
            int own = FlagManager.GetFlagValue(flag);
            if (session == null) return own;
            // A guest goes by the host's word, so that both work out the same prices.
            int others = !guest ? session.BestLevel(Id(flag)) : session.Upgrades != null && session.Upgrades.TryGetValue(Id(flag), out int level) ? level : 0;
            return Mathf.Max(own, Mathf.Clamp(others, flag.MinValue, flag.MaxValue));
        }

        // Host: the player whose machine works right now. Zero is this one.
        internal static ulong Acting;
        // In a raid a machine works as well as the best upgrade in the squad that uses it. Shops and the
        // extraction container go by the room's, because both games have to agree on those.
        internal static int OfSquad(FacilityFlagDef flag)
        {
            if (session == null || !session.Raid) return OfRoom(flag);
            ulong who = Acting != 0 ? Acting : session.LocalId;
            int level = Mathf.Clamp(session.SquadLevel(Id(flag), who), flag.MinValue, flag.MaxValue);
            return session.SameSquad(session.LocalId, who) ? Mathf.Max(level, FlagManager.GetFlagValue(flag)) : level;
        }

        // The game cuts what is over the limit the next time something is added. What a
        // player saved up under the room's higher limit has to last in their own game.
        private static Currencies RoomFor()
        {
            var limit = EconomyManager.GetCurrencyCaps();
            var now = EconomyManager.GetCurrencies();
            limit.Meat = Mathf.Max(limit.Meat, now.Meat);
            limit.Metal = Mathf.Max(limit.Metal, now.Metal);
            limit.Mustard = Mathf.Max(limit.Mustard, now.Mustard);
            return limit;
        }

        // One of the other players has this flag at this value in their own save.
        internal static bool SomebodyHas(FacilityFlagDef flag, int value) => session != null && OwnSaves.Active && session.AnyLevel(Id(flag), value);

        internal static uint Id(FacilityFlagDef flag)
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
            session.LevelsChanged += Refresh;
        }

        internal static void Close()
        {
            if (session == null) return;
            session.UpgradesChanged -= Refresh;
            session.LevelsChanged -= Refresh;
            session = null;
            sent = told = null;
            nextSend = 0;
            // A game that is closing has unloaded its upgrades already.
            try { Refresh(); }
            catch (Exception e) { Debug.LogWarning("[Coop] Upgrades were not refreshed: " + (e.InnerException ?? e).Message); }
            guest = false;
        }

        // Everybody tells their own levels. The host also tells the room's best ones, when one
        // changes and now and then for who joined since.
        internal static void Update(long now)
        {
            if (session == null || now < nextSend || !Singleton<FlagManager>.I) return;
            nextSend = now + 500;
            flags ??= ContentLoadManager.GetAssetsOfType<BaseUpgradeDef>().Where(u => u && u.Flag).Select(u => u.Flag).Distinct()
                .Select(f => new KeyValuePair<uint, FacilityFlagDef>(Id(f), f)).OrderBy(f => f.Key).ToArray();
            var mine = flags.Select(f => new KeyValuePair<uint, int>(f.Key, FlagManager.GetFlagValue(f.Value))).ToArray();
            // The host has to know which shopkeepers a player still has to rescue.
            if (OwnSaves.Active) mine = mine.Concat(Rescues.Flags.Select(f => new KeyValuePair<uint, int>(Id(f), FlagManager.GetFlagValue(f)))).ToArray();
            string own = string.Join(",", mine.Select(l => l.Value));
            if (own != told && session.SetLevels(mine)) told = own;
            if (guest) return;
            var levels = flags.Select(f => new KeyValuePair<uint, int>(f.Key, OfRoom(f.Value))).ToArray();
            string text = string.Join(",", levels.Select(l => l.Value));
            if (text == sent && now % 4000 > 500) return;
            if (!session.PublishUpgrades(levels)) return;
            if (text != sent) Debug.Log("[Upgrades] Room levels: " + string.Join(" ", flags.Select((f, i) => f.Value.name + "=" + levels[i].Value)));
            sent = text;
        }

        private static readonly MethodInfo pages = AccessTools.Method(typeof(InVentO), "UpdatePageCount"), screen = AccessTools.Method(typeof(InVentO), "UpdateInterface");
        private static readonly FieldInfo target = AccessTools.Field(typeof(InVentO), "targetPage");
        private static void Refresh()
        {
            if (!Singleton<InventoryManager>.I) return;
            foreach (var station in UnityEngine.Object.FindObjectsByType<InVentO>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                pages.Invoke(station, null);
                int at = (int)target.GetValue(station);
                // An empty page may be gone now. This picks the last one left.
                if (at < 0) screen.Invoke(station, null); else station.SetTargetPage(at);
            }
        }

        // The host has every upgrade but one, and the guest has that one. Both have to work with
        // all of them and keep their own levels.
        private static long triedAt;
        private static int[] own;
        internal static bool Trial(long now)
        {
            var defs = ContentLoadManager.GetAssetsOfType<BaseUpgradeDef>().Where(u => u && u.Flag).OrderBy(u => u.Flag.name).ToArray();
            var station = UnityEngine.Object.FindFirstObjectByType<InVentO>();
            int Pages() => station ? (int)AccessTools.PropertyGetter(typeof(InVentO), "ValidPageCount").Invoke(station, null) : -1;
            if (triedAt == 0)
            {
                triedAt = now;
                Debug.Log($"[Upgrades] before caps={EconomyManager.GetCurrencyCaps()} pages={Pages()} " + string.Join(" ", defs.Select(d => d.name + "=" + FlagManager.GetFlagValue(d.Flag) + "/" + d.Levels.Count)));
                for (int i = 0; i < defs.Length; i++) if (i == 0 == guest) FlagManager.SetFlagValue(defs[i].Flag, defs[i].Levels.Count);
                own = defs.Select(d => FlagManager.GetFlagValue(d.Flag)).ToArray();
                return false;
            }
            if (now - triedAt > 30000) throw new TimeoutException("The room's upgrades never arrived: " + string.Join(" ", defs.Select(d => d.name + "=" + OfRoom(d.Flag))));
            if (defs.Any(d => OfRoom(d.Flag) != d.Levels.Count) || now - triedAt < 3000) return false;
            if (defs.Where((d, i) => FlagManager.GetFlagValue(d.Flag) != own[i]).Any()) throw new InvalidOperationException("Somebody's own upgrades changed.");
            var pageFlag = ((ExternalReference<FacilityFlagDef>)AccessTools.Field(typeof(InVentO), "pageCountFlag").GetValue(station)).GetAsset();
            if (Pages() != OfRoom(pageFlag) + 1 || defs.All(d => d.Flag != pageFlag)) throw new InvalidOperationException($"The stash has {Pages()} pages, and its upgrade is {pageFlag.name}.");
            Debug.Log($"[OwnTrial] PASS {(guest ? "the guest" : "the host")} uses the room's best upgrades: caps={EconomyManager.GetCurrencyCaps()} pages={Pages()}, own levels kept.");
            return true;
        }
    }
}
