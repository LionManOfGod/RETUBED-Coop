using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void GridExit()
    {
        void Exercise(bool guestPull = false, bool toHub = false, bool failSecond = false,
            bool pending = false, bool wipe = false, bool offline = false)
        {
            var key = Guid.NewGuid();
            var bind = new IPEndPoint(IPAddress.Loopback, 0);
            using var host = new PoseSession(key, 20, bind) { CampaignEnabled = true };
            using var guest = new PoseSession(key, 20, bind, host.LocalEndpoint) { CampaignEnabled = true };
            void Pump(PoseSession peer, long now) { Thread.Sleep(15); peer.Pump(now); }
            guest.Publish(Frame(1, 10));
            Pump(host, 20);
            host.StartCampaign(501, 30);
            Pump(guest, 40);
            host.ConfirmLayout(97);
            guest.ConfirmLayout(97);
            guest.Pump(50);
            Pump(host, 60);
            Pump(guest, 70);
            guest.Publish(Frame(2, 80));
            Pump(host, 90);
            Check(host.Playing && guest.Playing, "grid exit setup");
            host.CanAdvance = host.CanExtract = (player, pose, handle) => player == guest.LocalId && handle == 7;

            var stored = new HashSet<uint>();
            var previews = new HashSet<uint>();
            var credited = new HashSet<uint>();
            int attempts = 0;
            uint failed = 0;
            host.ReservePack = (player, item, epoch, content, now) =>
                player == guest.LocalId && epoch == 7 && content == 123 ? new ExtractedItem((int)item) : null;
            guest.StorePack = (item, content, snapshot) => snapshot.Seed == item && previews.Add(item);
            host.FinishPack = (item, accepted) =>
            {
                if (accepted) Check(stored.Add(item), "one confirmed grid receipt");
                else Check(!credited.Contains(item), "paid original cannot return to the world");
            };
            host.ReleaseItem = (player, item, hand, extracted, now) =>
            {
                Check(host.Playing && player == guest.LocalId && hand == Side.None && extracted &&
                    stored.Contains(item) && !credited.Contains(item), "credit exactly one confirmed original before exit");
                if (++attempts == 2 && failSecond)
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
                Check(guest.RequestPack(item, 7, 123, start), "request exit grid storage");
                Pump(host, start + 10);
                if (pending && item == 2) break; // Reserved without a Stored response.
                Pump(guest, start + 20);
                Pump(host, start + 30);
                Pump(guest, start + 40);
                Check(!guest.Transferring && stored.Contains(item), "grid committed before pulling handle");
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
            Pull(250);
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
                Check(host.Playing && attempts == 2 && !guest.Transferring, "failed exit needs a fresh pull");
                Pull(450);
            }
            Check(!host.Playing && !guest.Playing && (toHub
                ? host.Returning && guest.Returning && host.Extracted && guest.Extracted
                : host.StageNumber == 1 && guest.StageNumber == 1), "party transitioned after grid settlement");
            Check(credited.SetEquals(stored) && credited.Count == (pending ? 1 : 2) &&
                attempts == credited.Count + (failSecond ? 1 : 0), "settled confirmed items only once");
        }

        Exercise();
        Exercise(toHub: true, pending: true);
        Exercise(guestPull: true);
        Exercise(guestPull: true, toHub: true, failSecond: true);
        Exercise(wipe: true);
        Exercise(offline: true);
        Console.WriteLine("PASS unsent private grid on stage and Hub exits, partial failure, replay, reservation, wipe and disconnect");
    }
}
