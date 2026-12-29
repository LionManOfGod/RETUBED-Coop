using System;
using Math = System.Math;
using Footlong.Content;
using System.IO;
using System.Linq;
using Footlong;
using Footlong.PortCompat;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Drives two desktop games started exactly like normal Play, except
        // that their save folders are disposable copies.
        private string ownTrial;
        private int ownStep, ownKey;
        private long ownAt;
        private bool ownPaid, ownSeen, ownRefused;
        private int ownCheat;
        private long ownAsked;
        private int[] ownBefore;
        private bool networkSeen, networkReady;

        private void PrepareOwnTrial()
        {
            ownTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OWNSAVE");
            if (string.IsNullOrEmpty(ownTrial)) { ownTrial = null; return; }
            var folder = new DirectoryInfo(RecompPaths.PersistentDataPath);
            if (!RecompPaths.Redirected || !(ownTrial is "host" or "guest" or "solo" or "leaver-host" or "leaver-guest" or "late-host" or "late-guest" or "third-guest") ||
                folder.Parent?.Name != "OwnSaves" || folder.Parent.Parent?.Name != "lab")
                throw new InvalidOperationException("Own-save trial requires a disposable save copy.");
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PRIVATE") == "1") privateRoom = PrivateRoom.LoopbackTrial();
            Application.runInBackground = true;
            Application.targetFrameRate = 45;
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HITCH") == "1") HitchTrial.Start();
        }

        private static int[] OwnTotals() => new[] {
            OwnSaves.Economy.Money, EconomyManager.CurrentMeat, EconomyManager.CurrentMetal, EconomyManager.CurrentMustard,
            ExperienceManager.CurrentExperience, OwnSaves.Inventory.DumpQueue.Count + OwnSaves.Inventory.InventoryPages.Sum(p => p.items.Count)
        };

        // The guest refuses the dishonest reward first and accepts it after rejoining.
        private int? OwnTrialReward(long now)
        {
            if (ownTrial != "guest" || session?.Guard.Asking != true || ownStep != 1 && ownStep != 6) { ownAsked = 0; return null; }
            if (ownAsked == 0) ownAsked = now + 1000; // Let the question draw first.
            if (now < ownAsked) return null;
            ownBefore[4] = ExperienceManager.CurrentExperience; // A new save's own first task pays XP here.
            if (!OwnTotals().SequenceEqual(ownBefore)) throw new InvalidOperationException("A held reward reached the save.");
            if (stashPanel != null || GameObject.Find("Private campaign stash")) throw new InvalidOperationException("The stash screen is still there.");
            if (ownStep == 6)
            {
                ownBefore[0] += 50000;
                Debug.Log("[OwnTrial] PASS guest accepted the held reward.");
                return HubStation.KeepReward;
            }
            StashPanel.Capture(station.Panel.position - station.Panel.forward * 1.15f, station.Panel, "reward.png");
            Debug.Log("[OwnTrial] PASS guest was asked: " + session.Guard.Question);
            ownRefused = true;
            ownAt = now + 3000;
            return HubStation.RefuseReward;
        }

        private int nameKey;
        private bool nameSeen;
        private System.Threading.Tasks.Task<string> friendTrial;
        // Al 7, with one letter too many taken back.
        private static readonly int[] NameKeys = { HubStation.Name, HubStation.ClearName, HubStation.KeyFor('A'), HubStation.KeyFor('L'), HubStation.KeyFor('Z'),
            HubStation.DeleteKey, HubStation.SpaceKey, HubStation.KeyFor('7'), HubStation.SaveName };

        private const string TrialAbout = "New players welcome, we share guns!";
        private int aboutKey, listStep;
        private void Photo(string name) => StashPanel.Capture(station.Panel.position - station.Panel.forward * .78f, station.Panel, name, sharp: 2);

        // The description, letter by letter.
        private int TrialDescribe()
        {
            Config.SaveOnConfigSet = false;
            if (aboutKey == 0) { aboutKey++; return HubStation.ClearName; }
            if (aboutKey == 1) { aboutKey++; Photo("describe-empty.png"); }
            int at = aboutKey - 2;
            if (at < TrialAbout.Length)
            {
                char c = TrialAbout[at];
                aboutKey++;
                if (c == '!' && !trialShift) { trialShift = true; aboutKey--; return HubStation.ShiftKey; }
                return c == ' ' ? HubStation.SpaceKey : HubStation.KeyFor(c == ',' ? '-' : c == '!' ? '_' : char.ToUpperInvariant(c));
            }
            Photo("describe.png");
            return HubStation.SaveName;
        }
        private bool trialShift, roomShown;
        private int settingsStep;

        // Pictures of a full list and a room's page, then the real room.
        private int TrialList()
        {
            switch (listStep++)
            {
                case 0:
                    TrialRooms = new System.Collections.Generic.List<RoomBrowser.Room>
                    {
                        new RoomBrowser.Room { Lobby = "a", Name = "Lion's room", Players = 3, Compatible = true, Place = "In the Hub", Friend = true, Version = RoomBrowser.OwnVersion, About = "Chill raids tonight. Beginners are welcome, we share guns and ammo. Mics on please, and wait for everybody at the lever before you pull it." },
                        new RoomBrowser.Room { Lobby = "b", Name = "Moose's room", Players = 7, Compatible = true, Place = "In a raid", Version = RoomBrowser.OwnVersion, About = "Raid night! Squads of three." },
                        new RoomBrowser.Room { Lobby = "c", Name = "Night Shift", Players = 2, Compatible = true, Place = "Server in Hub", Modded = true },
                        new RoomBrowser.Room { Lobby = "d", Name = "Sam's room", Players = 1, Compatible = false, Other = "Other Multiplayer version", Version = "0.52.0", About = "Campaign from level 1, slow and careful." }
                    };
                    return -1;
                case 2: Photo("list.png"); return HubStation.FirstRoom;
                case 4:
                    if (station.Opened?.Lobby != "a") throw new InvalidOperationException("The room's page did not open.");
                    Photo("details.png");
                    return HubStation.RoomClose;
                case 6:
                    if (station.Opened != null) throw new InvalidOperationException("The X did not go back.");
                    return HubStation.FirstRoom + 3;
                case 8:
                    Photo("details-other.png");
                    return HubStation.RoomJoin; // Must do nothing.
                case 10:
                    if (station.Opened?.Lobby != "d" || discovery != null) throw new InvalidOperationException("Joined a room of another version.");
                    TrialRooms = null;
                    return HubStation.RoomClose;
                case 30: return HubStation.FirstRoom;
                case 32:
                    Photo("details-real.png");
                    string said = station.Opened?.About, expected = TrialHostOlder ? "" : TrialAbout;
                    if (said != expected) throw new InvalidOperationException($"The room says '{said}', not '{expected}'.");
                    Debug.Log($"[OwnTrial] PASS {ownTrial} reads the description, {station.Opened.Runs}");
                    listStep = 40;
                    return HubStation.RoomJoin;
                case 40: return HubStation.FirstRoom; // Joining again.
                case 42: listStep = 40; return HubStation.RoomJoin;
                default: return -1;
            }
        }
        private static bool TrialHostOlder => Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OLD_HOST") == "1";

        private int OwnTrialPress(long now)
        {
            if (station.Describing) { if (now < ownAt) return -1; ownAt = now + 60; return TrialDescribe(); }
            if (LateTrial) return LatePress(now);
            if (EpicTrial && raidTrial != null) return EpicTrioPress(now);
            if (EpicTrial) return station.Opened != null ? HubStation.RoomJoin : EpicPress(now);
            if (session != null && ownTrial == "guest" && arrived && privateRoom != null && !roomShown) { roomShown = true; Photo("in-room.png"); }
            if (homeLeft || ServerTrial && ownTrial == "host") return -1;
            if (session != null || discovery != null || now < 2000) return ownStep == 3 && session != null ? HubStation.Disconnect : -1;
            if (NetworkTrial && privateRoom == null)
            {
                // The button has to be dead while the first check runs, and works on LAN after it.
                if (defaultTried && !networkSeen)
                {
                    networkSeen = true;
                    StashPanel.Capture(station.Panel.position - station.Panel.forward * 1.15f, station.Panel, "network-lan.png");
                    Debug.Log("[OwnTrial] PASS solo falls back to LAN: " + message);
                }
                return defaultTried ? -1 : HubStation.Host;
            }
            if (NetworkTrial && !networkReady)
            {
                networkReady = true;
                StashPanel.Capture(station.Panel.position - station.Panel.forward * 1.15f, station.Panel, "network-tailscale.png");
                return -1;
            }
            if (NetworkTrial && nameKey < NameKeys.Length)
            {
                Config.SaveOnConfigSet = false;
                if (nameKey == NameKeys.Length-1)
                    StashPanel.Capture(station.Panel.position - station.Panel.forward * 1.15f, station.Panel, "name.png");
                return NameKeys[nameKey++];
            }
            if (NetworkTrial && friendTrial == null)
            {
                string file = System.IO.Path.Combine(profileFolder ?? CampaignFolder(), "friend-trial-" + Guid.NewGuid().ToString("N"));
                friendTrial = System.Threading.Tasks.Task.Run(() =>
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var exchange = RoomExchange.Random(64);
                    string code;
                    using (var made = FriendIdentity.Open(file)) code = made.Code;
                    long create = clock.ElapsedMilliseconds;
                    using (var kept = FriendIdentity.Open(file))
                    {
                        if (kept.Code != code || !FriendIdentity.Verify(kept.Public, "guest", exchange, kept.Sign("guest", exchange)) ||
                            FriendIdentity.Verify(kept.Public, "host", exchange, kept.Sign("guest", exchange)))
                            throw new InvalidOperationException("Friend key does not work here.");
                    }
                    System.IO.File.Delete(file);
                    return $"make={create}ms use={clock.ElapsedMilliseconds - create}ms";
                });
            }
            if (NetworkTrial && !friendTrial.IsCompleted) return -1;
            if (NetworkTrial && !nameSeen)
            {
                nameSeen = true;
                if (playerName.Value != "Al 7") throw new InvalidOperationException("Typed name is " + playerName.Value);
                StashPanel.Capture(station.Panel.position - station.Panel.forward * 1.15f, station.Panel, "name-front.png");
                Debug.Log("[OwnTrial] PASS solo types a name");
                Debug.Log("[OwnTrial] PASS solo makes a friend code: " + friendTrial.Result);
                return -1;
            }
            if (ownTrial == "host" || AloneTrial) return ownStep == 0 ? HubStation.Host : -1;
            if (ownStep == 5) return -1;
            if (now < ownAt) return -1;
            ownAt = now + 150;
            if (privateRoom != null)
            {
                if (settingsStep < 9)
                    switch (settingsStep++)
                    {
                        case 0: Config.SaveOnConfigSet = false; Photo("front.png"); return HubStation.Settings;
                        case 2: Photo("settings-on.png"); return HubStation.AllowClothes;
                        case 4:
                            if (customClothes.Value || Clothes.Auto) throw new InvalidOperationException("The clothes switch does nothing.");
                            Photo("settings-off.png");
                            return HubStation.AllowClothes;
                        case 6:
                            if (!customClothes.Value || !station.SettingsPage) throw new InvalidOperationException("The clothes switch does not go back.");
                            return HubStation.SettingsBack;
                        case 8:
                            if (!station.Front) throw new InvalidOperationException("Back does not go back.");
                            Debug.Log($"[OwnTrial] PASS {ownTrial} used the settings page");
                            return -1;
                        default: return -1;
                    }
                if (!station.RoomPage) return HubStation.Join;
                if (station.Opened == null && station.RoomAt(HubStation.FirstRoom)?.Compatible != true) return -1;
                if (!ownSeen) { ownSeen = true; return -1; } // Let the row draw first.
                int next = TrialList();
                if (listStep == 1) StashPanel.Capture(station.Panel.position - station.Panel.forward * 1.15f, station.Panel, "rooms.png");
                if (listStep == 1) Debug.Log($"[OwnTrial] PASS {ownTrial} sees an open room: {station.RoomAt(HubStation.FirstRoom).Players} of {PoseSession.MaxPeers + 1}");
                return next;
            }
            if (ShareQuestion(now) is int answer) return answer;
            return TrialJoin[ownKey++ % TrialJoin.Length];
        }

        private void UpdateOwnTrial(long now)
        {
            if (MatchTrial) { UpdateMatchTrial(now); return; }
            if (EpicTrial && !EpicRun && raidTrial == null) { UpdateLevers(now); return; }
            if (raidTrial != null && ownTrial != null) { if (session != null) UpdateRaidTrial(now); return; }
            if (LateTrial) { if (session != null) UpdateLateTrial(now); return; }
            if (AloneTrial && session != null) { UpdateAloneTrial(now); return; }
            if (ownTrial == "leaver-guest") return;
            if (ownTrial == null || session == null || !session.HasPage || !session.ProfilesReady || !session.CashTotal.HasValue) return;
            bool peer = session.Tracks.Count == 1;
            if (ownBefore == null)
            {
                if (!peer) return;
                ownBefore = OwnTotals();
                ownAt = now + 4000;
                if (ownTrial == "guest") session.Guard.Ask(5, now);
                Debug.Log($"[OwnTrial] {ownTrial} step={ownStep} before={string.Join(",", ownBefore)} wallet={session.LocalBalance}");
                if (session.LocalBalance != ownBefore[0]) throw new InvalidOperationException("Co-op did not use this save's money.");
                return;
            }
            if (BlueprintTrial) { UpdateBlueprintTrial(now); return; }
            if (GuideTrial) { UpdateGuideTrial(now); return; }
            if (ownStep >= 20) { UpdateInventoryTrial(now); return; }
            var value = OwnTotals();
            if (ownStep == 0)
            {
                if (now < ownAt) return;
                if (ownTrial == "host" && !ownPaid)
                {
                    ownPaid = true;
                    storage.OwnSaveTrial(items, player.Head.position);
                    ownAt = now + 6000;
                    return;
                }
                var cap = EconomyManager.GetCurrencyCaps();
                var expected = new[] { ownBefore[0] + (ownTrial == "host" ? 13 : 8), Math.Min(cap.Meat, ownBefore[1] + 3),
                    Math.Min(cap.Metal, ownBefore[2] + 4), Math.Min(cap.Mustard, ownBefore[3] + 5), ownBefore[4] + 7, ownBefore[5] + 1 };
                // A new save's own first task pays 25 XP, sometimes only now.
                if (ownTrial == "guest" && value[4] == expected[4] + 25) expected[4] += 25;
                if (!value.SequenceEqual(expected))
                {
                    if (now > ownAt + 20000) throw new TimeoutException($"Own save got {string.Join(",", value)}, expected {string.Join(",", expected)}.");
                    return;
                }
                Debug.Log($"[OwnTrial] PASS {ownTrial} save received every reward once: {string.Join(",", value)}");
                ownBefore = value;
                ownKey = 0;
                if (inventoryTrial) { ownStep = 20; ownAt = now + 1000; return; }
                ownStep = 1;
                // Let the guest's own approved payment expire before cheating.
                ownAt = now + (ownTrial == "host" ? SaveGuard.PaymentMs + 2000 : 3000);
                return;
            }
            if (ownStep == 1)
            {
                if (now < ownAt) return;
                if (ownTrial == "guest")
                {
                    ownBefore[4] = value[4];
                    if (!value.SequenceEqual(ownBefore)) throw new InvalidOperationException("A host changed this save without permission.");
                    if (!ownRefused)
                    {
                        if (now > ownAt + 30000) throw new TimeoutException("The guest was never asked about the reward.");
                        return;
                    }
                    Debug.Log("[OwnTrial] PASS guest kept its money after a false charge and a refused reward.");
                    ownStep = 3;
                }
                else if (peer && ownCheat < 2) { storage.OwnSaveCheat(ownCheat++ == 0); ownAt = now + 2000; }
                else if (!peer) { ownStep = 2; ownBefore = value; ownAt = now + 60000; }
                return;
            }
            if (ownTrial == "host")
            {
                // The guest rejoins with the same save, stays, then quits.
                if (ownStep == 2 && peer) { ownStep = 4; ownAt = now + 60000; }
                else if (ownStep == 4 && !peer) FinishOwnTrial(value);
                else if (now > ownAt) throw new TimeoutException("The guest did not finish.");
                return;
            }
            // Stay long enough for a repeated payment or item to show up.
            if (ownStep == 4 && peer) { ownStep = 6; ownAt = now + 6000; }
            else if (ownStep == 6 && now >= ownAt) FinishOwnTrial(value);
        }

        // Runs without a session, between the guest's two visits.
        private void OwnTrialLeft(long now)
        {
            if (ownTrial != "guest" || ownStep != 3 || session != null) return;
            ownStep = 4;
            ownKey = 0;
            ownAt = now + 8000; // Let the host observe the departure first.
            var value = OwnTotals();
            if (!value.SequenceEqual(ownBefore)) throw new InvalidOperationException("Leaving co-op changed the save.");
            Debug.Log("[OwnTrial] PASS leaving co-op kept every reward.");
        }

        private void FinishOwnTrial(int[] value)
        {
            if (!value.SequenceEqual(ownBefore)) throw new InvalidOperationException(
                $"Reconnecting changed the save from {string.Join(",", ownBefore)} to {string.Join(",", value)}.");
            Debug.Log($"[OwnTrial] PASS {ownTrial} reconnect repeated nothing: {string.Join(",", value)}");
            session.DisconnectHub();
            StopSession();
            ownStep = 5;
            StartCoroutine(QuitAfterCleanup());
        }
    }
}
