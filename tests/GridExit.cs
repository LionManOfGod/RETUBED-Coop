using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    private enum GridWait { None, Stored, Returned, Deadline, Revoked, Locked, Stale, Wiped, Manual }

    static void GridExit()
    {
        void Exercise(bool guestPull = false, bool toHub = false, bool failSecond = false,
            GridWait wait = GridWait.None, bool wipe = false, bool offline = false, int manualFailures = 0)
        {
            var key = Guid.NewGuid();
            var bind = new IPEndPoint(IPAddress.Loopback, 0);
            using var host = new PoseSession(key, 20, bind) { CampaignEnabled = true };
            using var guest = new PoseSession(key, 20, bind, host.LocalEndpoint) { CampaignEnabled = true };
            // An independent owner can manually send a confirmed grid while
            // another guest still has an outstanding reservation.
            using var other = wait == GridWait.Manual
                ? new PoseSession(key, 20, bind, host.LocalEndpoint) { CampaignEnabled = true } : null;
            void Pump(PoseSession peer, long now) { Thread.Sleep(15); peer.Pump(now); }
            guest.Publish(Frame(1, 10));
            other?.Publish(Frame(1, 10));
            Pump(host, 20);
            host.StartCampaign(501, 30);
            Pump(guest, 40);
            if (other != null) Pump(other, 40);
            host.ConfirmLayout(97);
            guest.ConfirmLayout(97);
            other?.ConfirmLayout(97);
            guest.Pump(50);
            other?.Pump(50);
            Pump(host, 60);
            Pump(guest, 70);
            if (other != null) Pump(other, 70);
            guest.Publish(Frame(2, 80));
            other?.Publish(Frame(2, 80));
            Pump(host, 90);
            Check(host.Playing && guest.Playing, "grid exit setup");
            int pulls = 0;
            bool available = true;
            host.ExitStillAvailable = (handle, hub) => available && handle == 7 && hub == toHub;
            host.CanAdvance = host.CanExtract = (player, pose, handle) =>
            {
                if (!available || player != guest.LocalId || handle != 7) return false;
                pulls++;
                return true;
            };

            var stored = new HashSet<uint>();
            var previews = new HashSet<uint>();
            var credited = new HashSet<uint>();
            int attempts = 0, rejected = 0;
            guest.ExtractionRejected = item =>
            {
                Check(failSecond ? credited.Contains(item) : manualFailures == 3 && item == 2,
                    "only a replay or exhausted manual send is rejected");
                rejected++;
            };
            uint failed = 0;
            ulong Owner(uint item) => item != 2 && other != null ? other.LocalId : guest.LocalId;
            host.ReservePack = (player, item, epoch, content, now) =>
                player == Owner(item) && epoch == 7 && content == 123 ? new ExtractedItem((int)item) : null;
            guest.StorePack = (item, content, snapshot) => !(wait == GridWait.Returned && item == 2) &&
                snapshot.Seed == item && previews.Add(item);
            if (other != null) other.StorePack = guest.StorePack;
            bool returned = false;
            host.FinishPack = (item, accepted) =>
            {
                if (accepted) Check(stored.Add(item), "one confirmed grid receipt");
                else if (wait == GridWait.Returned)
                {
                    Check(item == 2 && !returned && !stored.Contains(item), "return declined reservation once");
                    returned = true;
                }
                else Check(manualFailures == 3 && item == 2 && !credited.Contains(item) && stored.Remove(item),
                    "return only the failed manual send once");
            };
            host.ReleaseItem = (player, item, hand, extracted, now) =>
            {
                Check(host.Playing && player == Owner(item) && hand == Side.None && extracted &&
                    stored.Contains(item) && !credited.Contains(item), "credit exactly one confirmed original before exit");
                attempts++;
                if (wait == GridWait.Manual && attempts == 1) return false;
                if (item == 2 && attempts <= manualFailures) return false;
                if (attempts == 2 && failSecond)
                {
                    failed = item;
                    return false;
                }
                return credited.Add(item);
            };
            guest.ClearPrivatePack = (item, epoch, content) =>
            {
                Check(epoch == 7 && content == 123 && credited.Contains(item), "only saved previews recalled");
                previews.Remove(item);
            };
            for (uint item = 1; item <= 2; item++)
            {
                long start = item * 100;
                var owner = item == 1 && other != null ? other : guest;
                Check(owner.RequestPack(item, 7, 123, start), "request exit grid storage");
                if (item == 2 && wait != GridWait.None && guestPull)
                {
                    // Queue the handle behind Request, before seeing Reserved.
                    guest.PullExit(start, toHub, 7);
                    guest.Pump(start);
                }
                Pump(host, start + 10);
                if (wait != GridWait.None && item == 2) break;
                Pump(owner, start + 20);
                Pump(host, start + 30);
                Pump(owner, start + 40);
                Check(!owner.Transferring && stored.Contains(item), "grid committed before pulling handle");
            }
            if (wipe)
            {
                Check(host.EndWipedRun(250) && host.Returning && !host.Extracted && attempts == 0,
                    "wipe does not send unsent grid contents");
                return;
            }
            if (offline)
            {
                Pump(host, 3100);
                Check(host.Parked(guest.LocalId), "grid owner inactive before exit");
                host.PullExit(3110, handle: 7);
                Check(host.StageNumber == 1 && attempts == 0, "offline grid neither blocks travel nor earns credit");
                return;
            }
            void Pull(uint stamp)
            {
                if (guestPull)
                {
                    guest.Publish(Frame(stamp, stamp));
                    guest.PullExit(stamp, toHub, 7);
                    guest.Pump(stamp);
                }
                else host.PullExit(stamp, toHub, 7);
                Pump(host, stamp + 10);
                Pump(guest, stamp + 20);
            }
            if (wait != GridWait.None)
            {
                // Both host and guest pulls start waiting at t=210.
                if (!guestPull) host.PullExit(210, toHub, 7);
                Check(host.Playing && attempts == 0 && (!guestPull || pulls > 0), "wait before saving any grid");
                if (wait == GridWait.Wiped)
                {
                    Check(host.EndWipedRun(230), "wipe while waiting");
                    Pump(guest, 240);
                    Pump(host, 720);
                    Check(host.Returning && !host.Extracted && attempts == 0, "wipe cancels deferred extraction");
                    return;
                }
                if (wait == GridWait.Manual)
                {
                    Check(other.RequestPack(3, 7, 123, 215), "request a new reservation after pulling the exit");
                    Pump(host, 220);
                    Pump(other, 225);
                    Check(!other.Transferring && !previews.Contains(3), "new reservations cannot prolong an exit");
                    Check(other.LeaveGrid(1, 7, 123, 230, Side.None, true), "other guest sends while exit waits");
                    Pump(host, 240);
                    Pump(guest, 250);
                    Pump(host, 260);
                    Pump(guest, 270);
                    Pump(host, 710);
                    Check(host.Playing && attempts == 1 && credited.Count == 0 && other.Transferring,
                        "failed manual send cancels the deferred pull");
                    other.Pump(750);
                    Pump(host, 760);
                    Pump(other, 770);
                    Check(host.Playing && !other.Transferring && credited.SetEquals(new uint[] { 1 }),
                        "manual retry alone cannot exit");
                    Pull(800);
                }
                else
                {
                    if (wait == GridWait.Locked) available = false;
                    if (wait == GridWait.Revoked)
                        host.AllowInteraction = player => player != (guestPull ? guest.LocalId : host.LocalId);
                    if (wait != GridWait.Stale) guest.Publish(Frame(3, 430));
                    Pump(host, 440);
                    // A second valid host pull must not change the destination
                    // or push the original t=710 deadline into the future.
                    if (wait == GridWait.Deadline) host.PullExit(450, !toHub, 8);
                    Pump(host, 690);
                    Check(host.Playing && attempts == 0, "no advance before deadline without a receipt");
                    Pump(guest, 700);
                    Pump(host, wait == GridWait.Deadline ? 710 : 709);
                    Pump(guest, 720);
                    if (wait is GridWait.Locked or GridWait.Revoked or GridWait.Stale)
                    {
                        available = true;
                        host.AllowInteraction = null;
                        Pump(host, 730);
                        Check(host.Playing && guest.Playing && attempts == 0 && stored.Count == 2,
                            "invalidated pull canceled without losing the grid");
                        Pull(800);
                    }
                    if (wait == GridWait.Returned) Check(returned, "declined grid released before travel");
                }
            }
            else if (manualFailures != 0)
            {
                // Send the second receipt so an exit must preflight the whole grid
                // before attempting to settle even its first item.
                Check(previews.Remove(2) && guest.LeaveGrid(2, 7, 123, 250, Side.None, true), "manual grid send");
                Pump(host, 260);
                int writes = manualFailures == 3 ? 3 : 2;
                for (int i = 1; i < writes; i++)
                {
                    uint stamp = (uint)(300 + (i - 1) * 600);
                    Pull(stamp);
                    Check((!guestPull || pulls == i) && host.Playing && guest.Playing && !host.Returning &&
                        host.StageNumber == 0 && guest.Transferring && attempts == i && credited.Count == 0 &&
                        stored.Count == 2 && previews.SetEquals(new uint[] { 1 }), "exit cannot bypass manual retry");
                    guest.Pump(stamp + 520);
                    Pump(host, stamp + 530);
                    Pump(guest, stamp + 540);
                }
                Check(host.Playing && !guest.Transferring && attempts == writes &&
                    (manualFailures == 3 ? rejected == 1 && credited.Count == 0 && stored.SetEquals(new uint[] { 1 })
                        : rejected == 0 && credited.SetEquals(new uint[] { 2 })), "manual retry finishes before fresh pull");
                Pull(1600);
            }
            else Pull(250);
            if (failSecond)
            {
                Check(host.Playing && !host.Returning && host.StageNumber == 0 && attempts == 2 &&
                    credited.Count == 1 && previews.SetEquals(new[] { failed }), "partial save retires only paid preview");
                // The old handle request retries automatically. Neither that
                // nor a stale send for the paid item may trigger a second save.
                Check(guest.LeaveGrid(failed == 1 ? 2u : 1u, 7, 123, 380, Side.None, true), "replay paid item");
                guest.Pump(380);
                Pump(host, 390);
                Pump(guest, 400);
                Check(host.Playing && attempts == 2 && rejected == 1 && !guest.Transferring, "failed exit needs a fresh pull");
                Pull(450);
            }
            Check(!host.Playing && !guest.Playing && (toHub
                ? host.Returning && guest.Returning && host.Extracted && guest.Extracted
                : host.StageNumber == 1 && guest.StageNumber == 1), "party transitioned after grid settlement");
            int expected = wait is GridWait.Returned or GridWait.Deadline || manualFailures == 3 ? 1 : 2;
            Check(credited.SetEquals(stored) && credited.Count == expected &&
                attempts == expected + manualFailures + (failSecond || wait == GridWait.Manual ? 1 : 0),
                "settled confirmed items only once");
        }

        Exercise();
        Exercise(toHub: true);
        Exercise(guestPull: true);
        Exercise(guestPull: true, toHub: true, failSecond: true);
        Exercise(manualFailures: 1);
        Exercise(guestPull: true, toHub: true, manualFailures: 3);
        Exercise(wait: GridWait.Manual);
        Console.WriteLine("PASS manual extraction retry and rollback block exit until a fresh pull");
        foreach (bool guestPull in new[] { false, true })
        {
            Exercise(guestPull, wait: GridWait.Stored);
            Exercise(guestPull, toHub: true, wait: GridWait.Returned);
            Exercise(guestPull, toHub: true, wait: GridWait.Deadline);
            Exercise(guestPull, wait: GridWait.Revoked);
            Exercise(guestPull, wait: GridWait.Locked);
        }
        Exercise(guestPull: true, wait: GridWait.Stale);
        Exercise(wait: GridWait.Wiped);
        Console.WriteLine("PASS grid exit reservation grace, 499/500 ms boundary, expiry, revoked eligibility and locked handles");
        Exercise(wipe: true);
        Exercise(offline: true);
        Console.WriteLine("PASS unsent private grid on stage and Hub exits, partial failure, replay, reservation, wipe and disconnect");
    }
}
