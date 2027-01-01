using System;
using System.Linq;
using Footlong;
using Footlong.Damage;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // The guest says no, then yes. The host then claims items nobody took.
        private readonly bool shareTrial = InventoryTrial == "share";
        private bool SharePvE => shareTrial && System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SHARE_PVE") == "1";

        private void CheckSharePvE()
        {
            if (!SharePvE) return;
            ShareNeed(session.OwnSquad == 1 && (guest || (!session.RaidFoes && RaidMode.WithBots)), "not a PvE squad");
            ShareNeed(Facility.Run.config.GetLoadout()?.name == "FLoadout_0_Scavenger", "wrong starter kit");
            Debug.Log($"[OwnTrial] PASS {ownTrial} PvE in squad 1 with Scavenger.");
        }

        private int settingsPress = -1;
        private bool shareSet, shareAsked;
        private Interactable shareItem;
        private float shareHealth;

        private void PrepareShareTrial()
        {
            if (ownTrial == null || shareSet) return;
            shareSet = true;
            Config.SaveOnConfigSet = false;
            foreach (var use in sharing) use.Value = Sharing.Who.Anyone;
            if (shareTrial && ownTrial == "guest") ShareLet(Sharing.Items, Sharing.Who.NoOne);
            friendlyFire.Value = true;
        }

        private static void ShareLet(int use, Sharing.Who who) => sharing[use].Value = who;
        private static bool ShareLets(int use) => Sharing.Allowed[use] == Sharing.Who.Anyone;

        private int? ShareQuestion(long now)
        {
            return null;
        }

        private static void ShareCapture(Transform panel, string name, float away) =>
            StashPanel.Capture(panel.position - panel.forward * away, panel, name, 0, 2);

        private Interactable ShareKnife()
        {
            var item = LoanItem("M3TrenchKnife", player.transform.position - player.transform.forward * .8f + Vector3.up * 1.2f);
            item.Rigidbody.useGravity = false;
            return item;
        }

        private void ShareNeed(bool good, string what) { if (!good) throw new InvalidOperationException("Share trial step " + ownStep + ": " + what); }

        private void UpdateShareTrial(long now)
        {
            trialNow = now;
            switch (ownStep)
            {
                case 200: // Guest
                    ApproachInventory();
                    ShareNeed(!ShareLets(Sharing.Items) && TakenItems.Own.Entries.Count == 0, "the answer was lost");
                    shareItem = ShareKnife();
                    hubLoans.TrialOffer(shareItem);
                    InventoryStep(201, now, 4000, "put a knife down with sharing off");
                    break;
                case 201:
                    ShareNeed(shareItem && !hubLoans.TrialAway(shareItem) && InRoom(shareItem), "the knife was lent");
                    // The host turns friendly fire off once it has looked.
                    Still(session.HostFriendlyFire == false, "The host never looked.");
                    if (session.HostFriendlyFire != false) return;
                    Debug.Log("[OwnTrial] PASS guest kept what it put down.");
                    ShareCapture(settings.Panel, "settings.png", 1.15f);
                    StashPanel.Capture(station.Panel.position - station.Panel.forward * 1.7f - station.Panel.right * .3f, settings.Panel, "settings-wide.png", 0, 2, 60);
                    stations.TrialPress = Sharing.Items * 3 + (int)Sharing.Who.Anyone;
                    InventoryStep(202, now, 500, "turns sharing on");
                    break;
                case 202:
                    ShareNeed(ShareLets(Sharing.Items), "the switch did nothing");
                    hubLoans.TrialOffer(shareItem);
                    InventoryStep(203, now, 0, "lends the knife");
                    break;
                case 203: // The host shows it for a moment and then says somebody has it.
                    Still(!shareItem, "The host never kept the knife.");
                    if (shareItem) return;
                    ShareNeed(TakenItems.Own.Entries.Count == 1, "there is no record of the knife");
                    ownBefore[5] = StoredItems();
                    settingsPress = HubSettings.GetBack;
                    InventoryStep(204, now, 500, "lost the knife");
                    break;
                case 204:
                    ShareNeed(settings.List, "the list did not open");
                    ShareCapture(settings.Panel, "settings-list.png", 1.15f);
                    settingsPress = HubSettings.FirstItem;
                    InventoryStep(205, now, 1500, "asks for it back");
                    break;
                case 205:
                    NeedStored(ownBefore[5] + 1);
                    ShareNeed(TakenItems.Own.Entries.Count == 0, "it can be had twice");
                    Debug.Log("[OwnTrial] PASS guest got a stolen item back.");
                    shareItem = ShareKnife();
                    hubLoans.TrialOffer(shareItem);
                    ownKey = 0;
                    InventoryStep(206, now, 0, "puts a second knife down");
                    break;
                case 206:
                    Still(hubLoans.TrialAway(shareItem), "The second knife was never offered.");
                    if (!hubLoans.TrialAway(shareItem)) return;
                    player.RightInteractionHand.doNotDrop.Set(60);
                    player.RightInteractionHand.ForceGrab(shareItem);
                    InventoryStep(207, now, 2500, "picks it up again");
                    break;
                case 207:
                    ShareNeed(shareItem && !hubLoans.TrialAway(shareItem) && SharedItems.Primary(player.RightInteractionHand.HoldingInteractable) == shareItem, "the knife left the hand");
                    Debug.Log("[OwnTrial] PASS guest kept the item in its hand.");
                    LetGoRight();
                    shareItem.gameObject.SetActive(false);
                    Destroy(shareItem.gameObject);
                    InventoryStep(208, now, 0, "waits for the rules");
                    break;
                case 208:
                    Still(session.HostFriendlyFire == false, "The friendly fire setting never came.");
                    if (session.HostFriendlyFire != false) return;
                    ShareNeed(settings.FireLocked && !settings.Fire, "the panel shows something else");
                    Debug.Log("[OwnTrial] PASS guest sees the host's friendly fire setting.");
                    stations.TrialPress = Sharing.Gear * 3 + (int)Sharing.Who.NoOne;
                    InventoryStep(209, now, 500, "turns gear sharing off");
                    break;
                case 209:
                    int asked = 0;
                    handovers.TakeOff = (index, content) => { asked++; return null; };
                    handovers.TrialGiveGear();
                    ShareNeed(asked == 0, "the host took something off");
                    ShareLet(Sharing.Gear, Sharing.Who.Anyone);
                    handovers.TrialGiveGear();
                    ShareNeed(asked == 1, "nobody can take anything");
                    Debug.Log("[OwnTrial] PASS guest kept its gear on.");
                    var guestPanel = FindFirstObjectByType<FacilityPanel>(FindObjectsInactive.Include);
                    for (var t = guestPanel.transform; t; t = t.parent) t.gameObject.SetActive(true);
                    InventoryStep(219, now, 600, "approaches the facility panel");
                    break;
                case 219:
                    ShareNeed(campaign.DefaultKitVisible, "guest cannot see Scavenger after waking the screen");
                    ShareRaidPicture(FindFirstObjectByType<FacilityPanel>(),"raid-guest.png");
                    Debug.Log("[Loadout] PASS guest Scavenger on panel wake.");
                    InventoryStep(210, now, 0, "is ready for the raid");
                    break;
                case 210:
                    if (!session.Playing) { ownAt = now; return; } // The run has its own limit; this map takes a while.
                    ShareLet(Sharing.Items, Sharing.Who.NoOne);
                    ShareLet(Sharing.Gear, Sharing.Who.NoOne);
                    InventoryStep(211, now, 4000, "arrived in the raid");
                    break;
                case 211:
                    ShareNeed(session.Raid, "this is no raid");
                    CheckSharePvE();
                    asked = 0;
                    handovers.TakeOff = (index, content) => { asked++; return null; };
                    handovers.TrialGiveGear();
                    ShareNeed(asked == 1, "gear is not shared in the raid");
                    AvatarSource.PrepareDesktopHands(player);
                    player.LeftInteractionHand.collider = player.RightInteractionHand.collider = null;
                    shareItem = LoanItem("M3TrenchKnife", player.RightInteractionHand.HoverPosition);
                    player.RightInteractionHand.doNotDrop.Set(60);
                    player.RightInteractionHand.ForceGrab(shareItem);
                    InventoryStep(212, now, 1000, "holds a knife in the raid");
                    break;
                case 212:
                    LetGoRight();
                    InventoryStep(213, now, 3000, "drops it");
                    break;
                case 213: // Sharing is still off, which only counts in the Hub.
                    Still(TakenItems.Own.Entries.Count == 1, "The host never had it.");
                    if (TakenItems.Own.Entries.Count != 1) return;
                    ShareNeed(TakenItems.Own.Entries[0].Run, "the record is not marked");
                    TakenItems.EndRun(false);
                    ShareNeed(TakenItems.Own.Entries.Count == 0, "dying loses nothing");
                    Debug.Log("[OwnTrial] PASS guest shared what it put down in the raid.");
                    ownBefore[4] = handovers.Sent;
                    InventoryStep(214, now, 0, "looks for the pistol");
                    break;
                case 214:
                    if (!FarGrab.TrialPull(player, "M1911A1")) { ownAt = now; return; }
                    InventoryStep(215, now, 0, "pulls the pistol");
                    break;
                case 215:
                    Again("M1911A1", handovers.Sent > ownBefore[4]);
                    Still(handovers.Sent > ownBefore[4], "The pistol never came.");
                    if (handovers.Sent == ownBefore[4]) return;
                    shareItem = handovers.LastItem;
                    ownBefore[4] = handovers.Returned;
                    player.RightInteractionHand.doNotDrop.Set(60);
                    InventoryStep(216, now, 1200, "has the pistol");
                    break;
                case 216:
                    LetGoRight();
                    InventoryStep(217, now, 0, "drops the pistol");
                    break;
                case 217:
                    Still(handovers.Returned > ownBefore[4], "The pistol never went back.");
                    if (handovers.Returned == ownBefore[4]) return;
                    InventoryStep(218, now, 3000, "lets the host look");
                    break;
                case 218: // Its fall is over.
                    ShareNeed(!shareItem && TakenItems.Own.Entries.Count == 0, "the guest still has it");
                    Debug.Log("[OwnTrial] PASS guest put a found pistol back for everybody.");
                    player.LeftInteractionHand.collider = player.RightInteractionHand.collider = null;
                    FinishAloneTrial();
                    break;

                case 220: // Host
                    ApproachInventory();
                    InventoryStep(221, now, 3500, "watches");
                    break;
                case 221:
                    ShareNeed(hubLoans.Copies == 0 && hubLoans.Placed == 0, "a guest's item is here");
                    Debug.Log("[OwnTrial] PASS host saw nothing the guest keeps.");
                    settingsPress = HubSettings.FriendlyFire;
                    InventoryStep(222, now, 0, "waits for the knife");
                    break;
                case 222:
                    Still(hubLoans.Copies == 1, "The guest never lent the knife.");
                    if (hubLoans.Copies != 1) return;
                    InventoryStep(223, now, 1200, "has the knife");
                    break;
                case 223:
                    hubLoans.TrialSteal();
                    HubLoans.TrialLies = true;
                    InventoryStep(224, now, 1000, "lies from now on");
                    break;
                case 224:
                    Still(!session.FriendlyFire, "Friendly fire never went off.");
                    if (session.FriendlyFire) return;
                    ShareNeed(!friendlyFire.Value && targets.Count == 1, $"friendly fire={friendlyFire.Value} targets={targets.Count}");
                    ShareHurt(false);
                    Debug.Log("[OwnTrial] PASS host hurts nobody with friendly fire off.");
                    InventoryStep(225, now, 14000, "waits for the guest to see it");
                    break;
                case 225:
                    settingsPress = HubSettings.FriendlyFire;
                    InventoryStep(226, now, 500, "turns it on");
                    break;
                case 226:
                    Still(session.FriendlyFire, "Friendly fire never came on.");
                    if (!session.FriendlyFire) return;
                    ShareHurt(true);
                    Debug.Log("[OwnTrial] PASS host hurts a friend with it on.");
                    HubLoans.TrialLies = false;
                    var panel = FindObjectsByType<FacilityPanel>(FindObjectsInactive.Include, FindObjectsSortMode.None).First();
                    for (var part = panel.transform; part; part = part.parent) part.gameObject.SetActive(true);
                    panel.GoToModeSelectionScreen();
                    InventoryStep(227, now, 1500, "opens the facility screen");
                    break;
                case 227:
                    panel = FindFirstObjectByType<FacilityPanel>();
                    ShareRaidPicture(panel, "raid-modes.png");
                    ShareNeed(panel.GetComponentInChildren<RaidScreen>(true).TrialCard(), "the raid's card opens another page");
                    ShareNeed(RaidScreen.Shown && !RaidScreen.Shown.ReadyToGrind(), "the raid page is not ready: " + RaidProblem());
                    raidKind.Value = RaidKind.PvE;
                    RaidScreen.NextKind(); RaidScreen.NextKind();
                    ShareNeed(raidKind.Value == RaidKind.Room, "the modes do not change");
                    raidKind.Value = RaidKind.Online;
                    raidBots.Value = true;
                    RaidScreen.NextKind(); RaidScreen.NextChoice();
                    ShareNeed(raidKind.Value == RaidKind.Room && !raidBots.Value && raidSquads == PoseSession.RaidSquads.Pairs, "the options do nothing");
                    raidBots.Value = false;
                    if (SharePvE) RaidScreen.Shown.TrialPvE();
                    InventoryStep(228, now, 700, "chose the raid");
                    break;
                case 228:
                    panel = FindFirstObjectByType<FacilityPanel>();
                    ShareRaidPicture(panel, "raid-page.png");
                    RaidScreen.Shown.TrialSelect();
                    InventoryStep(235, now, 800, "checks the selected raid kit");
                    break;
                case 235:
                    panel = FindFirstObjectByType<FacilityPanel>();
                    ShareRaidPicture(panel, "raid-kit.png");
                    panel.GoToFacility();
                    ShareNeed(campaign.PanelGrinding || campaign.Counting, "the lever did nothing");
                    InventoryStep(229, now, 0, "pulled the lever");
                    break;
                case 229:
                    if (!session.Playing) { ownAt = now; return; } // The run has its own limit; this map takes a while.
                    ShareNeed(session.Raid, "this is no raid");
                    CheckSharePvE();
                    Debug.Log("[OwnTrial] PASS host started a raid from the facility screen.");
                    InventoryStep(231, now, 12000, "is in the raid");
                    break;
                case 231:
                    var found = LoanItem("M1911A1", player.transform.position + player.transform.forward * .7f + Vector3.up * 1.1f);
                    found.Rigidbody.useGravity = false;
                    realGun = Seed(found);
                    shared.Register(found, true);
                    shareAsked = false;
                    InventoryStep(232, now, 1000, "leaves a pistol to be found");
                    break;
                case 232:
                    bool here = WithSeed(realGun).Any(InRoom);
                    if (!here) shareAsked = true; // The guest has it.
                    Still(shareAsked && here, "The pistol never came back.");
                    if (!shareAsked || !here) return;
                    ShareNeed(WithSeed(realGun).Length == 1, "there are more of it");
                    Debug.Log("[OwnTrial] PASS host has the found pistol in the room again.");
                    InventoryStep(230, now, 0, "waits for the guest to leave");
                    break;
                case 230:
                    if (session.Tracks.Count != 0) { ownAt = System.Math.Max(ownAt, now - 1000); return; }
                    FinishAloneTrial();
                    break;
            }
        }

        internal static void ShareRaidPicture(FacilityPanel panel, string name)
        {
            var rect = (RectTransform)panel.transform;
            // It only shows itself to a player who stands before it.
            foreach (var behaviour in panel.GetComponents<MonoBehaviour>()) if (behaviour.GetType().Name == "UiInteractorsVisibility") behaviour.enabled = false;
            foreach (var group in panel.GetComponentsInParent<CanvasGroup>()) group.alpha = 1;
            foreach (var canvas in panel.GetComponentsInChildren<Canvas>()) canvas.enabled = true;
            foreach (var image in panel.GetComponentsInChildren<UnityEngine.UI.Image>(true))
                if (image.sprite && image.sprite.name.StartsWith("Footlong_UI_BasePanel")) Debug.Log($"[Style] {image.sprite.name} {image.pixelsPerUnitMultiplier} {image.pixelsPerUnit} border={image.sprite.border.x} {image.name} size={image.rectTransform.rect.size}");
            Canvas.ForceUpdateCanvases();
            var at = new GameObject("View").transform;
            at.position = rect.TransformPoint(rect.rect.center);
            StashPanel.Capture(at.position - panel.transform.forward * 2.6f, at, name, 0, 2, 62);
            Destroy(at.gameObject);
        }

        private void ShareHurt(bool hurts)
        {
            var friend = targets.Values.First();
            float before = friend.Health;
            friend.RecordHit(player.AIEntity, 5);
            ShareNeed(friend.Health < before == hurts, $"the guest went from {before} to {friend.Health}");
            shareHealth = player.CurrentHealth;
            var source = player.GetDamageSource();
            source.entity = friend.Id;
            player.Damage(new DamageSummary { amount = 1, source = source, position = player.Head.position });
            ShareNeed(player.CurrentHealth < shareHealth == hurts, $"the host went from {shareHealth} to {player.CurrentHealth}");
        }
    }
}
