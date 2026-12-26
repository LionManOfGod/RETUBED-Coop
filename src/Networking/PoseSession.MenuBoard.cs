using System;
using System.Linq;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        internal const long MenuRevisionMs = 5000, MenuBoardTimeoutMs = 20000;
        private long nextMenuRevision;
        private MenuBoardWatch menuBoard;
        private HubShopBoard menuHost;
        private long published;
        private uint? appliedMenu;

        private void LeaveMenuShops()
        {
            if (menuBoard != null) scanUntil = 0;
            menuBoard = null;
            appliedMenu = null;
            menuHost = null;
        }

        internal void WatchMenuSales()
        {
            if (host != null || !CampaignEnabled || CampaignSeed.HasValue || Sandbox || Returning)
                throw new InvalidOperationException("Expected a menu Hub host.");
            menuHost ??= new HubShopBoard();
        }

        private void RecordMenuPublication(byte[] board,long now)
        {
            var cards = OrderCard.Unpack(board,out _,out _,out var canned,out var shops);
            menuHost.Accept(canned.HasValue ? cards : null,shops);
            published = now;
        }

        // A guest can lose physical readiness independently of the board.
        // Dropping it also retires the pending trigger before any renewal.
        internal void ConfirmMenuShops(long now,uint? mask)
        {
            if (menuBoard == null) return;
            bool confirmed = MenuGuestCurrent(now,mask);
            if (appliedMenu.HasValue && !confirmed) menuBoard.WaitForRelease();
            appliedMenu = confirmed ? mask : null;
            if (!appliedMenu.HasValue) scanUntil = 0;
        }

        private bool MenuGuestCurrent(long now,uint? mask) =>
            !HubClosed && !Returning && tracks.ContainsKey(menuBoard.Owner) &&
            menuBoard.CanScan(now,mask);

        private bool CanSubmitScan(long now) => menuBoard == null || MenuGuestCurrent(now,appliedMenu);

        internal bool WatchingMenuBoard => menuBoard != null;

        // Sample both raw grip buttons, even when a native item is occupying
        // the hand. Only stock is inhibited. Other shared items stay usable.
        internal bool AllowsStockGrip(Side side,bool pressed,long? now)
        {
            if (menuBoard == null) return true;
            if (!now.HasValue || (side != Side.Left && side != Side.Right)) return false;
            return menuBoard.GripAllowed(side,pressed,CanSubmitScan(now.Value));
        }

        // Only for remote buyers. A host alone has no reason to publish a board.
        internal bool AllowsMenuBuyer(long now,uint? boundMask) => menuHost == null ||
            (boundMask.HasValue && menuHost.Mask == boundMask && now - published < MenuBoardTimeoutMs);

        private bool AcceptsMenuScan(long now) => menuHost == null ||
            AllowsMenuBuyer(now,menuHost.Mask);

        // One watch for this exact Hub connection. BeginTravel discards it
        // before the next room can receive a board. Return creates a new socket.
        internal void WatchMenuBoard()
        {
            if (host == null || !CampaignEnabled || CampaignSeed.HasValue || Sandbox || Returning ||
                menuBoard != null || orderPending != null || OrderBoard != null)
                throw new InvalidOperationException("Expected a fresh guest Hub for shop synchronization.");
            menuBoard = new MenuBoardWatch();
        }

        internal bool WaitsForRaid { get; set; }

        internal bool MenuBoardReady(long now)
        {
            if (menuBoard == null || !CampaignEnabled || CampaignSeed.HasValue || Returning || HubClosed)
                throw new InvalidOperationException("Guest Hub closed during shop synchronization.");
            // The host answers from a loading screen or a scoreboard. There is no shop to show yet.
            // Somebody who left a raid early hears nothing until the last player is out.
            if (host != null && tracks.Count == 0 && (WaitsForRaid || Joining == JoinAnswer.Loading && now - JoiningAt < 5000)) menuBoard.Wait(now);
            return menuBoard.Ready(now,tracks.ContainsKey(menuBoard.Owner));
        }

        private sealed class MenuBoardWatch
        {
            private readonly HubShopBoard decision = new HubShopBoard();
            internal ulong Owner { get; private set; }
            private bool failed, opened;
            private bool waitLeft = true, waitRight = true;

            internal void WaitForRelease() => waitLeft = waitRight = true;

            internal bool GripAllowed(Side side,bool pressed,bool ready)
            {
                ref bool wait = ref (side == Side.Left ? ref waitLeft : ref waitRight);
                wait = pressed && (wait || !ready);
                return ready && !wait;
            }

            private long? started, hostPose;
            private long updated;

            internal void Wait(long now) { if (!opened) started = now; }

            internal bool Bind(ulong owner)
            {
                if (owner == 0 || (Owner != 0 && Owner != owner)) failed = true;
                if (failed) return false;
                Owner = owner;
                return true;
            }

            // Only called after the host pose passed transport, sequence
            // and clock checks. A relayed player cannot renew this timer.
            internal void ObserveHost(ulong owner,long now)
            {
                if (Bind(owner)) hostPose = now;
            }

            // Return true only for changed display data. Renew the lease
            // without rebuilding the wrist or resetting its selection.
            internal bool Complete(byte[] board,byte[] prior,long now)
            {
                if (failed) return false;
                if (decision.Mask.HasValue && now - updated >= MenuBoardTimeoutMs)
                {
                    failed = true;
                    return false;
                }
                bool changed = prior == null || !board.SequenceEqual(prior);
                if (changed)
                {
                    var cards = OrderCard.Unpack(board,out _,out _,out var canned,out var shops);
                    if (!canned.HasValue || !decision.Accept(cards,shops))
                    {
                        failed = true;
                        return false;
                    }
                }
                updated = now;
                return changed;
            }

            internal bool CanScan(long now,uint? mask) =>
                !failed && opened && mask.HasValue && decision.Mask == mask &&
                now - updated < MenuBoardTimeoutMs && hostPose.HasValue &&
                now - hostPose.Value < RemoteTrack.TimeoutMs;

            internal bool Ready(long now,bool tracked)
            {
                started ??= now;
                if (failed) throw new InvalidOperationException("Host shop board changed or was invalid. Rejoin the Hub.");
                bool ready = decision.Mask.HasValue && tracked && hostPose.HasValue &&
                    now - hostPose.Value < RemoteTrack.TimeoutMs;
                if ((!opened && now - started.Value >= MenuBoardTimeoutMs) ||
                    (opened && !ready) || (decision.Mask.HasValue && now - updated >= MenuBoardTimeoutMs))
                {
                    failed = true;
                    throw new TimeoutException("Lost the host shop board. Rejoin the Hub.");
                }
                opened |= ready;
                return ready;
            }
        }
    }
}
