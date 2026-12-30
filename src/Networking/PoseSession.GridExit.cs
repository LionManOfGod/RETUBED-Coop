using System;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private sealed class GridExit
        {
            internal ulong Player;
            internal bool ToHub;
            internal uint Handle, Stamp, Health;
            internal long Deadline;
        }

        private GridExit pendingGridExit;
        internal Func<uint,bool,bool> ExitStillAvailable;

        // PullExit and ReceiveExit have already validated this pull. Give an
        // existing reservation three normal 150 ms retries to confirm storage.
        // A second pull cannot change the destination or extend the deadline.
        internal void TryGridExit(ulong player, bool toHub, uint handle, long now)
        {
            if (host != null || !Playing || pendingGridExit != null || ActiveTransfer(Step.Extract)) return;
            if (!ActiveTransfer(Step.Reserved))
            {
                CompleteGridExit(player,toHub,handle,now);
                return;
            }
            var exit = new GridExit { Player = player, ToHub = toHub, Handle = handle, Deadline = now + 500 };
            if (player != LocalId)
            {
                // Preserve the validated guest request across later datagrams.
                exit.Stamp = PosePacket.Read(incoming,32);
                exit.Health = PosePacket.Read(incoming,40);
            }
            pendingGridExit = exit;
        }

        private bool GridExitValid(GridExit exit, long now)
        {
            if (!Playing || !CanInteract(exit.Player)) return false;
            if (exit.Player == LocalId) return ExitStillAvailable?.Invoke(exit.Handle,exit.ToHub) != false;
            return party.TryGetValue(exit.Player,out var endpoint) &&
                routes.TryGetValue(exit.Player,out var route) && route.Equals(endpoint) &&
                tracks.TryGetValue(exit.Player,out var track) && now - track.ReceivedAt <= 400 &&
                !track.PredatesResume(exit.Stamp) && track.AllowsInput(exit.Stamp,exit.Health) &&
                (exit.ToHub ? CanExtract : CanAdvance)?.Invoke(exit.Player,track.Latest,exit.Handle) == true;
        }

        internal void TickGridExit(long now, bool beforeRead)
        {
            var exit = pendingGridExit;
            if (exit == null || (beforeRead && now < exit.Deadline)) return;
            // Deadline wins over a late Stored packet. Before the deadline,
            // process the full receive batch before acting on a confirmation.
            if (!GridExitValid(exit,now) || ActiveTransfer(Step.Extract))
            {
                pendingGridExit = null;
                return;
            }
            if (now < exit.Deadline && ActiveTransfer(Step.Reserved)) return;
            pendingGridExit = null;
            CompleteGridExit(exit.Player,exit.ToHub,exit.Handle,now);
        }

        // Host: true when everybody leaves a little later, by FinishExit. In a raid players leave one at a time.
        internal Func<ulong,bool,uint,bool> HoldExit { get; set; }
        internal bool FinishExit(ulong player, bool toHub, uint handle, long now)
        {
            if (host != null || !Playing || Raid) return true;
            if (!SettleExitGrids(now)) return false;
            if (toHub) EndRun(now,true);
            else Advance(now,handle);
            return true;
        }

        private void CompleteGridExit(ulong player, bool toHub, uint handle, long now)
        {
            if (!Raid && HoldExit?.Invoke(player,toHub,handle) == true) return;
            if (!SettleExitGrids(now)) return;
            if (Raid)
            {
                if (!toHub) return;
                RaiderLeft?.Invoke(player);
                ReleaseRaider(player,true,now);
                return;
            }
            if (toHub) EndRun(now,true);
            else Advance(now,handle);
        }
    }
}
