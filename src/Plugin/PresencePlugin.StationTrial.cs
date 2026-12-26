using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // The guest looks at the host's station, may not use it, and then may.
        private readonly bool stationTrial = InventoryTrial == "stations";
        private Storable stationItem;
        private string stationUpgrade;
        private int stationLevel;

        private static void StationNeed(bool good, string what) { if (!good) throw new InvalidOperationException("Station trial: " + what); }

        private void StationPhoto(string name, bool wide)
        {
            HubLanding.Place(0, false, out var one, out var turn);
            HubLanding.Place(0, true, out var two, out _);
            var spot = new GameObject("Look").transform;
            spot.position = wide ? new Vector3(0, one.y + 1.3f, one.z + 3) : name.StartsWith("station-stash") ? two + Vector3.up * 1.35f : one + Vector3.up * 1.4f;
            StashPanel.Capture(wide ? new Vector3(0, one.y + 1.7f, one.z - 4) : spot.position + (name.StartsWith("station-stash") ? Quaternion.Euler(0, 180, 0) * turn : turn) * Vector3.forward * 1.5f, spot, name, 0, 2, 70);
            Destroy(spot.gameObject);
        }

        private void UpdateStationTrial(long now)
        {
            trialNow = now;
            ulong other = session.Tracks.Keys.FirstOrDefault();
            var stash = other == 0 ? null : stations?.StashOf(other);
            var vendo = other == 0 ? null : stations?.VendoOf(other);
            if (stationsBroken) throw new InvalidOperationException("The stations broke.");
            switch (ownStep)
            {
                case 240: // Guest
                    ApproachInventory();
                    Still(session.Station == 1 && stash != null, $"No station: own={session.Station}");
                    if (session.Station != 1 || stash == null) return;
                    stations.TrialOpen = true;
                    InventoryStep(241, now, 1500, "found the host's station");
                    break;
                case 241:
                    Still(stash.Ready && stash.Grid.StoredCount >= 2, $"The host's stash never came: {stash.Grid.StoredCount} {stash.Note}");
                    if (!stash.Ready || stash.Grid.StoredCount < 2) return;
                    StationNeed(!stash.Grid.canPlayerRemoveItems && !stash.Grid.canPlayerAddItems && stash.Note.EndsWith("Look only."), "it can be used: " + stash.Note);
                    byte[] said = null;
                    var known = stash.Grid.SaveState().items;
                    session.Call(other, StationDesk.Say(StationDesk.Change, StationDesk.Json(new StationDesk.ChangeOf { Out = { StationDesk.Key(known[0]) } })), a => said = stationSaid = a ?? new byte[] { 99 }, now);
                    StationPhoto("station-stash-look.png", false);
                    InventoryStep(242, now, 1500, "asks although it may not");
                    break;
                case 242:
                    Still(stationSaid != null, "No answer.");
                    if (stationSaid == null) return;
                    StationNeed(stationSaid.Length == 1 && stationSaid[0] == StationDesk.No, "the host answered " + stationSaid[0]);
                    if (session.CardOf(other)?.Allows(Sharing.Stash, 1) != true) return;
                    Debug.Log("[OwnTrial] PASS guest may only look until the host allows more.");
                    InventoryStep(243, now, 1500, "may use it now");
                    break;
                case 243:
                    Still(stash.Ready && stash.Grid.canPlayerRemoveItems, "It is still locked: " + stash.Note);
                    if (!stash.Ready || !stash.Grid.canPlayerRemoveItems) return;
                    var panel = stations.SharingOf(other);
                    StationNeed(panel.Shown == 0x2AA, "the host's panel shows " + panel.Shown);
                    StashPanel.Capture(panel.Panel.position - panel.Panel.forward * .75f, panel.Panel, "station-sharing.png", 0, 2, 50);
                    panel = stations.SharingOf(0);
                    StashPanel.Capture(panel.Panel.position - panel.Panel.forward * .75f, panel.Panel, "station-sharing-own.png", 0, 2, 50);
                    HubLanding.Place(0, false, out var near, out var toward);
                    StashPanel.Capture(near + toward * Vector3.forward * 2.3f + Vector3.up * 1.6f, stations.VendoOf(other).Machine.transform.Find("Look") ?? stations.SharingOf(other).Panel, "station-sharing-wide.png", 0, 2, 75);
                    stationItem = stash.Grid.GetStored().First();
                    ownBefore[5] = stash.Grid.StoredCount;
                    stash.Grid.Remove(stationItem);
                    stash.Grid.onPlayerStoreOrRemove();
                    InventoryStep(244, now, 1500, "takes " + stationItem.name);
                    break;
                case 244:
                    Still(stash.Ready, "The host never answered.");
                    if (!stash.Ready) return;
                    StationNeed(stationItem && !stationItem.IsInStorage && !stationItem.GetComponent<DoNotAutoStore>() && stash.Grid.StoredCount == ownBefore[5] - 1, "the item is not the guest's");
                    Debug.Log("[OwnTrial] PASS guest took an item out of the host's stash.");
                    StationNeed(stash.Grid.DumpStore(stationItem, true), "it does not fit any more");
                    InventoryStep(245, now, 1500, "puts it back");
                    break;
                case 245:
                    Still(stash.Ready && stash.Grid.StoredCount == ownBefore[5], "It never went back: " + stash.Note);
                    if (!stash.Ready || stash.Grid.StoredCount != ownBefore[5]) return;
                    StationNeed(!FindFirstObjectByType<AutoStoreLooseItems>().SerializeLooseItems().Any(), "this save keeps the item too");
                    Debug.Log("[OwnTrial] PASS guest put it back.");
                    StationPhoto("station-wide.png", true);
                    // The game wakes a vendo's screen when somebody is close.
                    HubLanding.Place(0, false, out var front, out var facing);
                    player.Teleport(front + facing * Vector3.forward * 1.1f, facing * Vector3.back);
                    InventoryStep(270, now, 500, "takes something for good");
                    break;
                case 270:
                    StationNeed(TakenItems.Own.Entries.Count == 0, "the host's own item is listed as the guest's");
                    Still(stash.Ready && stash.Grid.canPlayerRemoveItems, "The stash is not ready: " + stash.Note);
                    if (!stash.Ready || !stash.Grid.canPlayerRemoveItems) return;
                    stationItem = stash.Grid.GetStored().First();
                    stationStored = StoredItems();
                    stationSeed = stationItem.GetComponent<Footlong.Serialization.SerializableObjectRoot>().InstanceSeed;
                    stash.Grid.Remove(stationItem);
                    stash.Grid.onPlayerStoreOrRemove();
                    InventoryStep(271, now, 0, "takes " + stationItem.name);
                    break;
                case 271: // The host takes it back as soon as its game has the record.
                    Still(!stationItem && Reclaims.Given == 1, "The host never took it back.");
                    if (stationItem || Reclaims.Given != 1) return;
                    StationNeed(!Reclaims.Theirs(stationSeed), "the claim is still there");
                    NeedStored(stationStored);
                    Debug.Log("[OwnTrial] PASS guest lost what the host took back.");
                    InventoryStep(272, now, 1500, "takes another");
                    break;
                case 272:
                    Still(stash.Ready && stash.Grid.canPlayerRemoveItems, "The stash is not ready: " + stash.Note);
                    if (!stash.Ready || !stash.Grid.canPlayerRemoveItems) return;
                    stationItem = stash.Grid.GetStored().First();
                    stash.Grid.Remove(stationItem);
                    stash.Grid.onPlayerStoreOrRemove();
                    var kept = stationItem.gameObject;
                    OwnSaves.Store(Guid.NewGuid(), Footlong.Serialization.ObjectSerialization.SaveObjectState(kept));
                    kept.SetActive(false);
                    Destroy(kept);
                    InventoryStep(273, now, 0, "stores it in its own stash");
                    break;
                case 273:
                    Still(Reclaims.Given == 2, "The host never took it out of the stash.");
                    if (Reclaims.Given != 2) return;
                    NeedStored(stationStored);
                    Debug.Log("[OwnTrial] PASS guest stash gave up what the host took back.");
                    InventoryStep(252, now, 1500, "walks to the vendo");
                    break;
                case 252:
                    Still(vendo.Screen.CurrentApp && vendo.Items > 0, "The vendo's screen never came on.");
                    if (!vendo.Screen.CurrentApp || vendo.Items <= 0) return;
                    var levels = session.LevelsOf(other);
                    var def = StationDesk.Upgrades(stations.Machine).First(u => u.Levels.Count != 0 && u.Levels[0].BlockingFlags.Count == 0);
                    stationUpgrade = def.name;
                    stationLevel = levels[RoomUpgrades.Id(def.Flag)];
                    var upgradR = vendo.Screen.GetComponentInChildren<Footlong.VendOS.UpgradR.UpgradR>(true);
                    StationPhoto("station-home.png", false);
                    vendo.Screen.NavigateAppState(upgradR, null);
                    upgradR.LoadCategory(def.Category);
                    var entry = upgradR.GetComponentsInChildren<Footlong.VendOS.UpgradR.UpgradableItem>(true).First(i => i.UpgradeDefinition == def);
                    var buy = entry.GetComponentInChildren<Footlong.VendOS.UpgradR.UpgradePanel>(true);
                    StationNeed(HarmonyLib.AccessTools.Field(buy.GetType(), "_upgradeButton").GetValue(buy) is UnityEngine.UI.Button { interactable: true }, "the upgrade button is off");
                    StationPhoto("station-upgrades.png", false);
                    buy.Upgrade();
                    ((Footlong.VendOS.UpgradR.UpgradeModal)HarmonyLib.AccessTools.Field(typeof(Footlong.VendOS.UpgradR.UpgradR), "_upgradeModal").GetValue(upgradR)).DoUpgrade();
                    InventoryStep(246, now, 1500, "buys " + def.name);
                    break;
                case 246:
                    def = StationDesk.Upgrades(stations.Machine).First(u => u.name == stationUpgrade);
                    bool higher = session.LevelsOf(other)[RoomUpgrades.Id(def.Flag)] == stationLevel + 1;
                    Still(higher, "The host's upgrade never came: " + vendo.Message);
                    if (!higher) return;
                    StationNeed(FlagManager.GetFlagValue(def.Flag) == stationLevel, "the guest got it too");
                    Debug.Log("[OwnTrial] PASS guest bought an upgrade for the host: " + vendo.Message);
                    StationPhoto("station-bought.png", false);
                    vendo.Screen.NavigateAppState(vendo.Screen.GetComponentInChildren<Footlong.VendOS.ItemSpawner.ItemSpawner>(true), null);
                    InventoryStep(247, now, 1500, "opens the spawner");
                    break;
                case 247:
                    Still(vendo.Items > 0, "The list never came: " + vendo.Items);
                    if (vendo.Items <= 0) return;
                    StationPhoto("station-spawner.png", false);
                    vendo.Screen.GetComponentInChildren<Footlong.VendOS.ItemSpawner.ItemSpawner>(true).GoToItem(items.TrialItem("extref://footlong.base/M1911A1_7rd_Magazine"));
                    InventoryStep(248, now, 500, $"sees {vendo.Items} items");
                    break;
                case 248:
                    StationPhoto("station-item.png", false);
                    var page = vendo.Screen.GetComponentInChildren<Footlong.VendOS.ItemSpawner.ItemItemSpawnerPage>(true);
                    ((UnityEngine.UI.Button)HarmonyLib.AccessTools.Field(page.GetType(), "_spawnButton").GetValue(page)).onClick.Invoke();
                    vendo.Screen.GetComponentInChildren<Footlong.VendOS.ItemSpawner.ItemSpawner>(true).SpawnModal.DoSpawn();
                    InventoryStep(249, now, 2500, "spawns one");
                    break;
                case 249:
                    Still(FriendVendo.LastSpawned, "Nothing came: " + vendo.Message);
                    if (!FriendVendo.LastSpawned) return;
                    StationNeed(FriendVendo.LastSpawned.transform.position.y > 3.7f, "it fell to the floor");
                    StationPhoto("station-spawned.png", false);
                    Debug.Log("[OwnTrial] PASS guest spawned an item at the host's vendo.");
                    // What the recycler and the resource dispenser do.
                    vendo.Screen.AddCurrency(new Currencies { Metal = 25 });
                    StationNeed(vendo.Screen.TrySubtractCurrency(new Currencies { Mustard = 10 }), "nothing can be taken out");
                    StationNeed(!vendo.Screen.TrySubtractCurrency(new Currencies { Mustard = 100000 }), "more can be taken out than there is");
                    vendo.Screen.NavigateAppState(vendo.Screen.GetComponentInChildren<Footlong.VendOS.UpgradR.UpgradR>(true), null);
                    InventoryStep(250, now, 4000, "waits for the host");
                    break;
                case 250:
                    Still(session.FireIn(now) is > 0 and < 10, "No friendly fire countdown.");
                    if (session.FireIn(now) is 0 or 10) return;
                    StationNeed(session.HostFriendlyFire == true && countNote && countNote.enabled, "it does not count down");
                    StashPanel.Capture(player.Head.position, countNote.transform.parent, "station-countdown.png", 0, 2, 70);
                    InventoryStep(251, now, 1000, countNote.text);
                    break;
                case 251:
                    Still(session.HostFriendlyFire == false, "Friendly fire stayed on.");
                    if (session.HostFriendlyFire != false) return;
                    StationNeed(session.FireIn(now) == 0, "it still counts");
                    StationNeed(stations.SharingOf(other).Shown == 0, "the panel did not follow");
                    StationNeed(vendo.Screen.GetComponentsInChildren<Footlong.VendOS.UpgradR.UpgradePanel>().All(p => !((UnityEngine.UI.Button)HarmonyLib.AccessTools.Field(p.GetType(), "_upgradeButton").GetValue(p)).interactable), "a locked vendo still sells");
                    StationPhoto("station-locked.png", false);
                    Debug.Log("[OwnTrial] PASS guest saw friendly fire count down and go off.");
                    Debug.Log($"[OwnTrial] PASS guest finished with stored={StoredItems()}");
                    FinishAloneTrial();
                    break;

                case 260: // Host
                    ApproachInventory();
                    playerName.Value = "Trial Host";
                    foreach (var use in sharing) use.Value = Sharing.Who.Friends; // Nobody is on the list.
                    EconomyManager.AddCurrency(new Currencies { Meat = 5000, Metal = 5000, Mustard = 5000, Money = 5000 });
                    foreach (string name in new[] { "M3TrenchKnife", "M1911A1_7rd_Magazine" })
                    {
                        var item = LoanItem(name, player.transform.position + Vector3.up);
                        OwnSaves.Store(Guid.NewGuid(), ObjectSerialization.SaveObjectState(item.gameObject));
                        // A new save has nothing in its spawner yet.
                        StationDesk.Uploads.Add(items.TrialItem("extref://footlong.base/" + name).RefId);
                        item.gameObject.SetActive(false);
                        Destroy(item.gameObject);
                    }
                    InventoryStep(261, now, 14000, "filled its stash");
                    break;
                case 261:
                    StationNeed(desk.Changes == 0, "somebody was let in");
                    ownBefore[5] = StoredItems();
                    foreach (var use in sharing) use.Value = Sharing.Who.Anyone;
                    InventoryStep(262, now, 0, "allows everything");
                    break;
                case 262:
                    if (TakenItems.Own.Entries.Count == 1 && desk.Changes is 3 or 4)
                    {
                        stationWait = stationWait == 0 ? now : stationWait;
                        if (now - stationWait < 4000) return; // The guest has it in its own stash by then.
                        stationWait = 0;
                        StationNeed(TakenItems.TakeBack(TakenItems.Own.Entries[0]), "it did not come back");
                        Debug.Log("[OwnTrial] PASS host took an item back.");
                    }
                    // The upgrade cost everything.
                    if (desk.Changes == 5 && EconomyManager.CurrentMetal < 100) EconomyManager.AddCurrency(new Currencies { Meat = 400, Metal = 400, Mustard = 400 });
                    Still(desk.Changes == 8, $"Only {desk.Changes} of 8 changes came.");
                    if (desk.Changes != 8) return;
                    foreach (var use in sharing) use.Value = Sharing.Who.NoOne;
                    NeedStored(ownBefore[5]);
                    StationNeed(TakenItems.Own.Entries.Count == 0, "the item that came back is still listed");
                    var cash = EconomyManager.GetCurrencies();
                    Debug.Log($"[OwnTrial] PASS host has everything back and paid for the rest: {cash}");
                    friendlyFire.Value = true;
                    session.SetFriendlyFire(true, now, true);
                    friendlyFire.Value = false;
                    StationNeed(session.FriendlyFire && session.FireIn(now) == 10, "friendly fire changed without a warning");
                    InventoryStep(263, now, 0, "waits for the guest to leave");
                    break;
                case 263:
                    Still(session.Tracks.Count == 0, "The guest never left.");
                    if (session.Tracks.Count != 0) return;
                    Debug.Log($"[OwnTrial] PASS host finished with stored={StoredItems()}");
                    FinishAloneTrial();
                    break;
            }
        }
        private byte[] stationSaid;
        private long stationWait;
        private int stationStored, stationSeed;
    }
}
