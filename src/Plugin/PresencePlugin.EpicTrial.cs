using System;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Two games on one PC meet through Epic's real servers: first with a code, then from the list.
        private static readonly string EpicRole = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_EPIC");
        private static bool EpicTrial => !string.IsNullOrEmpty(EpicRole);
        // Meets over Epic, then does another trial.
        // Or goes to a range with the game's own lever.
        private static readonly string LeverMachine = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_LEVER");
        private string leverPlace;

        private void UpdateLevers(long now)
        {
            if (LeverMachine == null || epicStep == 0 || epicStep == 9 || session == null) return;
            if (now - epicAt > 90000) throw new TimeoutException("The lever trial stalled.");
            bool met = session.Tracks.Count == 1;
            if (epicStep == 1)
            {
                if (!met) { epicAt = System.Math.Max(epicAt, now - 60000); return; }
                if (guest) { epicStep = 2; epicAt = now; return; }
                if (menu && station != null && now - epicAt > 12000 && session.PartyReady)
                {
                    EpicPhoto("epic-room.png");
                    leverPlace = campaign.LeverTrial(LeverMachine);
                    epicStep = 2;
                    epicAt = now;
                }
                return;
            }
            if (epicStep == 2)
            {
                if (!session.Sandbox || !session.Playing || !met) return;
                EpicPass($"{(guest ? "guest" : "host")} is at the range with the other player", now);
                return;
            }
            if (now - epicAt < (guest ? 6000 : 9000)) return;
            epicStep = 9;
            FinishAloneTrial();
        }

        private bool EpicRun => travelTrial || LateTrial;
        private int epicStep, epicKey;
        private long epicAt;
        private static string EpicFile => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "retubed-coop-epic-trial.txt");

        private void EpicPass(string what, long now)
        {
            Debug.Log("[OwnTrial] PASS " + what);
            epicStep++;
            epicAt = now;
        }

        private void EpicPhoto(string name) => ShareCapture(station.Panel, name, 1.15f);

        // Three games meet in a public room on Epic, found in the list. The raid trial goes on from there.
        private int EpicTrioPress(long now)
        {
            if (trioStarted || !internet || session?.CampaignSeed.HasValue == true) return -1;
            bool hosts = EpicRole.EndsWith("host");
            if (epicAt == 0) { epicAt = now; Config.SaveOnConfigSet = false; playerName.Value = hosts ? "Trial Host" : EpicRole.StartsWith("third") ? "Trial Third" : "Trial Guest"; }
            if (session != null)
            {
                if (epicStep == 0 && (hosts || arrived && session.HasPage)) { EpicPhoto("epic-room.png"); EpicPass($"{ownTrial} {(hosts ? "opened a public room on Epic" : $"joined over Epic, {session.People} players")}", now); }
                return -1;
            }
            if (epicStep != 0 && !hosts) throw new InvalidOperationException("Lost the room before the raid: " + message);
            if (now - epicAt > 180000) throw new TimeoutException($"Epic trio {ownTrial}: {message} / {EpicNet.Problem}");
            if (entering || discovery != null || now < ownAt) return -1;
            ownAt = now + 700;
            if (hosts)
            {
                if (!station.HostPage) return HubStation.Host;
                EpicPhoto("epic-host.png");
                return HubStation.HostPublic;
            }
            if (!station.RoomPage) return HubStation.Join;
            if (station.Opened is { } room)
            {
                EpicPhoto("epic-details.png");
                if (room.About != TrialAbout || room.Version != RoomBrowser.OwnVersion) throw new InvalidOperationException($"The room says '{room.About}' and '{room.Version}'.");
                Debug.Log($"[OwnTrial] PASS {ownTrial} reads the description over Epic, {room.Count}, {room.Runs}, {room.Where}");
                return HubStation.RoomJoin;
            }
            for (int i = 0; i < HubStation.RoomRows; i++)
                if (station.RoomAt(HubStation.FirstRoom + i) is { Compatible: true, Name: "Trial Host's room" }) { EpicPhoto("epic-list.png"); return HubStation.FirstRoom + i; }
            return -1;
        }

        // With RETUBED_LAB_WRIST=1 the whole trial presses the wrist menu's buttons in place of the Hub's.
        private static readonly bool wristTrial = Environment.GetEnvironmentVariable("RETUBED_LAB_WRIST") == "1";
        private RoomPage wristPage;
        private bool wristOpening;
        private int wristHeld = -1, wristPresses;

        private int EpicPress(long now)
        {
            int action = wristHeld >= 0 ? wristHeld : station.Opened != null ? HubStation.RoomJoin : EpicStep(now);
            wristHeld = -1;
            if (!wristTrial || action < 0 || session != null) return action;
            if (wristPage != roomPage || roomPage?.Open != true)
            {
                wristHeld = action;
                if (!wristOpening) { wristOpening = true; StartCoroutine(OpenWrist()); }
                return -1;
            }
            roomPage.Draw();
            if (roomPage.Differs() is { } differs) throw new InvalidOperationException("The wrist menu differs: " + differs);
            if (!Wrist(action)) { wristHeld = action; return -1; } // The page comes with the next frame.
            roomPage.Click(action);
            if (++wristPresses == 1) Debug.Log($"[OwnTrial] PASS {EpicRole} uses the wrist menu on Epic");
            return -1;
        }

        private System.Collections.IEnumerator OpenWrist()
        {
            for (float end = Time.time + 30; !(roomPage?.Page) && Time.time < end;) yield return null;
            HomeMenuBack();
            yield return HomeMenu($"epic-wrist-{wristPresses}.png");
            wristPage = roomPage;
            wristOpening = false;
        }

        private int EpicStep(long now)
        {
            if (!internet && !MatchTrial || (EpicRun || LeverMachine != null) && epicStep != 0) return -1;
            if (MatchTrial) return MatchPress(now);
            if (FriendTrial) return FriendPress(now);
            if (epicAt == 0) { epicAt = now; Config.SaveOnConfigSet = false; playerName.Value = EpicRole.EndsWith("host") ? "Trial Host" : "Trial Guest"; }
            if (now - epicAt > 120000) throw new TimeoutException($"Epic trial {EpicRole} step {epicStep}: {message} / {EpicNet.Problem}");
            bool met = session != null && session.Tracks.Count == 1;
            if (EpicRole.EndsWith("host"))
                switch (epicStep)
                {
                    case 0:
                        if (session == null && !entering) { if (!station.HostPage) return HubStation.Host; if (epicKey++ < 60) return -1; epicKey = 0; EpicPhoto("epic-host.png"); return HubStation.HostCode; }
                        if (session == null || epicKey++ < 60) return -1;
                        System.IO.File.WriteAllText(EpicFile, EpicNet.Code);
                        EpicPhoto("epic-code.png");
                        EpicPass("host opened a private room on Epic", now);
                        return -1;
                    case 1:
                        if (met) EpicPass("host met the guest who had the code", now);
                        return -1;
                    case 2:
                        if (session != null && met) return -1;
                        if (session != null) return HubStation.Disconnect;
                        System.IO.File.Delete(EpicFile);
                        EpicPass("host closed the room", now);
                        return -1;
                    case 3:
                        if (session != null) { EpicPass("host opened a public room", now); return -1; }
                        return entering || now - epicAt < 4000 ? -1 : station.HostPage ? HubStation.HostPublic : HubStation.Host;
                    case 4:
                        if (!met || session.Tracks.Count == 0) return -1;
                        foreach (ulong id in session.Tracks.Keys)
                        {
                            if (session.IsVoiceMuted(id) || Clothes.IsHidden(id)) throw new InvalidOperationException("A stranger starts muted or without clothes.");
                            if (now - epicAt < 15000) return -1;
                            EpicNet.Remove(session.RouteOf(id));
                        }
                        EpicPass("host removed the stranger", now);
                        return -1;
                    case 5:
                        if (met || now - epicAt < 12000) return -1;
                        EpicPass("host stays alone in the room", now);
                        FinishAloneTrial();
                        return -1;
                    default: return -1;
                }
            switch (epicStep)
            {
                case 0:
                    if (session != null) { if (met && arrived) { EpicPhoto("epic-joined.png"); EpicPass("guest joined with the code", now); } return -1; }
                    if (entering || discovery != null || !System.IO.File.Exists(EpicFile)) return -1;
                    if (now - epicAt < 3000 && epicKey == 0) return -1;
                    var code = System.IO.File.ReadAllText(EpicFile);
                    if (epicKey == 0) { epicKey++; return HubStation.Join; }
                    if (epicKey == 1) { epicKey++; return HubStation.EnterCode; }
                    if (epicKey - 2 < code.Length) { char digit = code[epicKey++ - 2]; return digit == '0' ? 10 : digit - '1'; }
                    if (epicKey - 2 == code.Length) { epicKey++; return 11; }
                    if (now - epicAt > 60000) throw new InvalidOperationException("The code did not work: " + message);
                    return -1;
                case 1:
                    if (now - epicAt < 6000) return -1;
                    if (session != null) return HubStation.Disconnect;
                    epicKey = 0;
                    EpicPass("guest left", now);
                    return -1;
                case 2:
                    if (session != null) { if (met && arrived) EpicPass("guest joined from the list", now); return -1; }
                    if (entering || discovery != null || now - epicAt < 9000) return -1;
                    if (!station.RoomPage) return HubStation.Join;
                    for (int i = 0; i < HubStation.RoomRows; i++)
                        if (station.RoomAt(HubStation.FirstRoom + i) is { Compatible: true } room && room.Name == "Trial Host's room")
                        {
                            if (epicKey++ < 60) return -1;
                            EpicPhoto("epic-list.png");
                            Debug.Log($"[OwnTrial] PASS guest sees the room with {room.Players} of 4, {room.Place}");
                            return HubStation.FirstRoom + i;
                        }
                    return -1;
                case 3:
                    if (session != null) return -1;
                    EpicPass("guest was removed: " + message, now);
                    FinishAloneTrial();
                    return -1;
                default: return -1;
            }
        }
    }
}
