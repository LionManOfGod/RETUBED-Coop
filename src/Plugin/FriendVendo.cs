using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Footlong;
using Footlong.Content;
using Footlong.VendOS;
using Footlong.VendOS.ItemSpawner;
using Footlong.VendOS.RecyclR;
using Footlong.VendOS.UpgradR;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VendOsApp = Footlong.VendOS.VendOS;

namespace RetubedCoop
{
    // Another player's vendo: the game's own machine and screens, which show that player's resources, upgrades
    // and items. Whatever is bought, taken or recycled here is asked of that player's game first.
    internal sealed class FriendVendo
    {
        private static readonly Dictionary<VendOsApp, FriendVendo> all = new Dictionary<VendOsApp, FriendVendo>();
        private readonly PoseSession session;
        private readonly CombatItems catalog;
        private readonly ulong owner;
        private readonly VendOsApp os;
        private readonly HashSet<uint> known = new HashSet<uint>();
        private StationCard card;
        private Currencies used;
        private long usedUntil, nextAsk, messageUntil;
        private bool ready;
        private string levels;
        internal Vendo Machine { get; }
        internal VendOsApp Screen => os;
        internal int Items => ready ? known.Count : -1;
        internal string Message { get; private set; } = "";
        internal static Func<long> Now;
        internal static GameObject LastSpawned { get; private set; }

        internal FriendVendo(PoseSession session, CombatItems catalog, ulong owner, Vendo machine)
        {
            this.session = session;
            this.catalog = catalog;
            this.owner = owner;
            Machine = machine;
            os = (VendOsApp)VendoTemplate.Screen.GetValue(machine);
            card = session.CardOf(owner) ?? default;
            all.Add(os, this);
        }

        internal void Dispose()
        {
            all.Remove(os);
            if (all.Count == 0) words.Clear();
        }

        private static FriendVendo Of(VendOsApp screen) => all.Count != 0 && screen && all.TryGetValue(screen, out var found) ? found : null;
        internal bool May(int use) => card.Allows(use, session.Station);
        private string Who => session.NameOf(owner) ?? "This player";

        internal void Update(long now, bool near)
        {
            card = session.CardOf(owner) ?? card;
            if (now > usedUntil) used = default;
            if (now > messageUntil) Message = "";
            if (os.SaveData == null) return;
            string latest = session.LevelsOf(owner) is { } list ? string.Join(",", list.Values) : "";
            if (latest != levels)
            {
                levels = latest;
                foreach (var app in os.GetComponentsInChildren<UpgradR>(true)) Redraw(app);
            }
            if (!near || now < nextAsk) return;
            nextAsk = now + (ready ? 20000 : 4000);
            session.Call(owner, new[] { StationDesk.List }, answer =>
            {
                if (answer == null || answer[0] != StationDesk.Ok || !os) return;
                var ids = new HashSet<uint>();
                for (int i = 1; i + 4 <= answer.Length; i += 4) ids.Add(PosePacket.Read(answer, i));
                if (ready && ids.SetEquals(known)) return;
                ready = true;
                known.Clear();
                known.UnionWith(ids);
                os.SaveData.UploadedItems.Clear();
                foreach (uint id in ids) if (catalog.TryGetValue(id, out var item)) os.SaveData.UploadedItems.Add(item.RefId);
                foreach (var app in os.GetComponentsInChildren<ItemSpawner>(true)) if (app.IsCurrentApp) refresh.Invoke(app, null);
            }, now);
        }

        private void Say(string text)
        {
            Message = text;
            messageUntil = Now() + 5000;
        }

        private bool Told(byte[] answer)
        {
            if (answer != null && answer[0] == StationDesk.Ok) return true;
            Say(answer == null ? "No answer from " + Who + "." : answer[0] == StationDesk.Poor ? Who + " does not have enough resources." :
                answer[0] == StationDesk.Gone ? "That has changed. Please try again." : Who + "'s game said no.");
            return false;
        }

        private Currencies Has()
        {
            Currencies have = default;
            have.Meat = Mathf.Max(0, card.Meat - used.Meat);
            have.Metal = Mathf.Max(0, card.Metal - used.Metal);
            have.Mustard = Mathf.Max(0, card.Mustard - used.Mustard);
            have.Money = Mathf.Max(0, card.Money - used.Money);
            return have;
        }

        // Shown at once, until the owner's own numbers arrive.
        private void Use(Currencies cost, int sign)
        {
            used.Meat += cost.Meat * sign;
            used.Metal += cost.Metal * sign;
            used.Mustard += cost.Mustard * sign;
            used.Money += cost.Money * sign;
            usedUntil = Now() + 1500;
        }

        private void Move(Currencies amount, bool give)
        {
            var question = new byte[13];
            question[0] = give ? StationDesk.Give : StationDesk.Take;
            PosePacket.Write(question, 1, (uint)amount.Meat);
            PosePacket.Write(question, 5, (uint)amount.Metal);
            PosePacket.Write(question, 9, (uint)amount.Mustard);
            Use(amount, give ? -1 : 1);
            session.Call(owner, question, answer => Told(answer), Now());
        }

        // The game's screens, for a friend's machine.

        private static FriendVendo paid, scope;
        private static readonly MethodInfo refresh = AccessTools.Method(typeof(ItemSpawner), "Refresh");
        private static readonly FieldInfo categories = AccessTools.Field(typeof(UpgradR), "_categories"),
            sound = AccessTools.Field(typeof(UpgradR), "_upgradeCompleteEvent"), save = AccessTools.Field(typeof(VendOsApp), "<SaveData>k__BackingField");

        internal static void Patch(Harmony patch)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(FriendVendo), name);
            void Before(Type type, string method, string hook) => patch.Patch(AccessTools.Method(type, method) ?? throw new MissingMethodException(type.Name, method), prefix: Hook(hook));
            Before(typeof(VendOsApp), nameof(VendOsApp.GetCurrency), nameof(Shows));
            Before(typeof(VendOsApp), nameof(VendOsApp.TrySubtractCurrency), nameof(TryTake));
            Before(typeof(VendOsApp), nameof(VendOsApp.SubtractCurrency), nameof(Takes));
            Before(typeof(VendOsApp), nameof(VendOsApp.AddCurrency), nameof(Gives));
            patch.Patch(AccessTools.Method(typeof(VendOsApp), "Start"), postfix: Hook(nameof(Started)));
            Before(typeof(ItemSpawner), "UpdateLevelUpRewards", nameof(OwnRewards));
            Before(typeof(ItemSpawner), nameof(ItemSpawner.SpawnItem), nameof(Spawns));
            Before(typeof(UpgradeModal), nameof(UpgradeModal.DoUpgrade), nameof(Upgrades));
            Before(typeof(RecyclR), nameof(RecyclR.DoRecycle), nameof(Recycles));
            Before(typeof(RecyclR), "Update", nameof(Recycles)); // The basket stays shut too.
            HubRecyclers.Patch(patch);
            patch.Patch(AccessTools.Method(typeof(UpgradePanel), nameof(UpgradePanel.UpdatePrice)), postfix: Hook(nameof(Priced)));
            patch.Patch(AccessTools.Method(typeof(PlayerResources), nameof(PlayerResources.SetItem)), postfix: Hook(nameof(Offered)));
            // The levels on the upgrade screens are its owner's.
            foreach (var (type, name, hook) in new[] { (typeof(UpgradableItem), "UpdateLevel", nameof(OnItem)), (typeof(UpgradePanel), "SetNextLevel", nameof(OnPanel)),
                (typeof(UpgradeModal), "Show", nameof(OnModal)), (typeof(UpgradableCategory), "UpdateCount", nameof(OnCategory)) })
                patch.Patch(AccessTools.Method(type, name), prefix: Hook(hook), finalizer: Hook(nameof(Leave)), transpiler: Hook(nameof(OwnerLevel)));
        }

        private static IEnumerable<CodeInstruction> OwnerLevel(IEnumerable<CodeInstruction> code) =>
            RoomUpgrades.Redirect(code, RoomUpgrades.read, AccessTools.Method(typeof(FriendVendo), nameof(Level)), 1);

        private static int Level(FacilityFlagDef flag) => scope == null ? FlagManager.GetFlagValue(flag) : scope.LevelOf(flag);
        private int LevelOf(FacilityFlagDef flag) => session.LevelsOf(owner) is { } list && list.TryGetValue(RoomUpgrades.Id(flag), out int level) ? Mathf.Clamp(level, flag.MinValue, flag.MaxValue) : flag.MinValue;

        private static void OnItem(UpgradableItem __instance, out FriendVendo __state) => Enter(__instance.UpgradR, out __state);
        private static void OnPanel(UpgradableItem ____upgradable, out FriendVendo __state) => Enter(____upgradable ? ____upgradable.UpgradR : null, out __state);
        private static void OnModal(UpgradableItem upgradable, out FriendVendo __state) => Enter(upgradable ? upgradable.UpgradR : null, out __state);
        private static void OnCategory(UpgradR ____upgradR, out FriendVendo __state) => Enter(____upgradR, out __state);
        private static void Enter(UpgradR app, out FriendVendo before) { before = scope; scope = Of(app ? app.VendOS : null); }
        private static void Leave(FriendVendo __state) => scope = __state;

        private static bool Shows(VendOsApp __instance, ref Currencies __result)
        {
            if (!(Of(__instance) is { } it)) return true;
            __result = it.Has();
            return false;
        }

        private static bool TryTake(VendOsApp __instance, Currencies total, ref bool __result)
        {
            if (!(Of(__instance) is { } it)) return true;
            // Its owner has paid for this item already. The game spawns it either way.
            __result = paid != it && it.May(Sharing.Spawner) && !(it.Has() < total);
            if (__result) it.Move(total, false);
            return false;
        }

        private static bool Takes(VendOsApp __instance, Currencies total)
        {
            if (!(Of(__instance) is { } it)) return true;
            it.Move(total, false);
            return false;
        }

        private static bool Gives(VendOsApp __instance, Currencies total)
        {
            if (!(Of(__instance) is { } it)) return true;
            if (total.Meat != 0 || total.Metal != 0 || total.Mustard != 0) it.Move(total, true);
            return false;
        }

        // Not this player's uploads. Nothing here goes into a save.
        private static void Started(VendOsApp __instance) { if (Of(__instance) != null) save.SetValue(__instance, new VendOsApp.VendOsSaveData()); }
        private static bool OwnRewards(ItemSpawner __instance) => Of(__instance.VendOS) == null;

        private static bool Recycles(RecyclR __instance)
        {
            if (!(Of(__instance.VendOS) is { } it) || it.May(Sharing.Spawner)) return true;
            it.Say("Look only. " + it.Who + " has not allowed you to use this.");
            return false;
        }

        private static bool Spawns(ItemSpawner __instance, ItemDef item, Action<GameObject> configureItem, ref Awaitable __result)
        {
            if (!(Of(__instance.VendOS) is { } it) || paid == it) return true;
            __result = it.Buy(__instance, item, configureItem);
            return false;
        }

        private async Awaitable Buy(ItemSpawner app, ItemDef item, Action<GameObject> configure)
        {
            if (!catalog.TryGetId(item, out uint id)) return;
            var question = new byte[5];
            question[0] = StationDesk.Spawn;
            PosePacket.Write(question, 1, id);
            bool done = false, good = false;
            if (!session.Call(owner, question, answer => { done = true; good = Told(answer); }, Now())) { Told(null); return; }
            while (!done && app) await Awaitable.NextFrameAsync();
            if (!good || !app) return;
            if (item.TryGetProperty<ItemVendableDef>(out var price)) Use(price.Currencies, 1);
            Awaitable spawning;
            paid = this;
            try { spawning = app.SpawnItem(item, made => { LastSpawned = made; configure?.Invoke(made); }); }
            finally { paid = null; }
            await spawning;
        }

        private static bool Upgrades(UpgradeModal __instance, UpgradableItem ____upgradable, ref Coroutine ____upgradeCoroutine, Image ____upgradeButtonFill)
        {
            if (!____upgradable || !(Of(____upgradable.UpgradR.VendOS) is { } it)) return true;
            if (____upgradeCoroutine != null) return false;
            ____upgradeCoroutine = __instance.StartCoroutine(it.Purchase(__instance, ____upgradable, ____upgradeButtonFill));
            return false;
        }

        // The button fills as it always does. The pop-up closes when the owner's game has answered.
        private IEnumerator Purchase(UpgradeModal modal, UpgradableItem item, Image fill)
        {
            var flag = item.UpgradeDefinition.Flag;
            int level = LevelOf(flag);
            var question = new byte[6];
            question[0] = StationDesk.Buy;
            PosePacket.Write(question, 1, RoomUpgrades.Id(flag));
            question[5] = (byte)level;
            bool done = false, good = false;
            if (level < flag.MaxValue && !session.Call(owner, question, answer => { done = true; good = Told(answer); }, Now())) done = true;
            for (float t = 0; t < 1 || !done; t += Time.deltaTime * 4) { fill.fillAmount = Mathf.Clamp01(t); yield return null; }
            // The new level comes with the owner's next word.
            for (float until = Time.time + 2; good && LevelOf(flag) == level && Time.time < until;) yield return null;
            running.SetValue(modal, null);
            fill.fillAmount = 0;
            modal.Hide();
            Redraw(item.UpgradR);
            if (good && sound.GetValue(item.UpgradR) is FMODUnity.EventReference tone && !tone.IsNull) Singleton<Audio>.I.PlaySound(tone, item.UpgradR.transform);
        }

        private static void Redraw(UpgradR app)
        {
            if (!app.VendOS) return;
            foreach (var category in (HashSet<UpgradableCategory>)categories.GetValue(app)) category.UpdateCount();
            foreach (var item in app.GetComponentsInChildren<UpgradableItem>(true)) if (item.UpgradeDefinition) item.UpdateLevel();
        }

        // Buttons that would only be refused.
        private static readonly Dictionary<TMP_Text, string> words = new Dictionary<TMP_Text, string>();
        private static void Priced(UpgradableItem ____upgradable, Button ____upgradeButton, GameObject ____upgradeButtonDisabledText, GameObject ____upgradeButtonEnabledText, BaseUpgradeDef.Level ____levelDef)
        {
            if (!____upgradable || ____levelDef == null || !(Of(____upgradable.UpgradR.VendOS) is { } it)) return;
            bool may = it.May(Sharing.Upgrades), can = may && !(it.Has() < ____levelDef.Cost);
            ____upgradeButton.interactable = can;
            ____upgradeButtonEnabledText.SetActive(can);
            ____upgradeButtonDisabledText.SetActive(!can);
            var text = ____upgradeButtonDisabledText.GetComponentInChildren<TMP_Text>(true);
            if (!text) return;
            if (!words.TryGetValue(text, out string poor)) words.Add(text, poor = text.text);
            string wanted = may ? poor : "Look only";
            if (text.text != wanted) text.text = wanted;
        }

        private static void Offered(ItemSpawner itemSpawner, Button ____buyButton)
        {
            if (!(Of(itemSpawner.VendOS) is { } it) || it.May(Sharing.Spawner)) return;
            ____buyButton.interactable = false;
            it.Say("Look only. " + it.Who + " has not allowed you to use this.");
        }
        private static readonly FieldInfo running = AccessTools.Field(typeof(UpgradeModal), "_upgradeCoroutine");
    }
}
