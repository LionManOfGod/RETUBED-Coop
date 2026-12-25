using System;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Hand = Footlong.Input.XRHand;

namespace RetubedCoop
{
    internal sealed partial class CampaignTravel
    {
        private PanelPull pull;
        private PanelPull returningToStation;
        internal bool PullInterrupted => returningToStation != null;

        private sealed class PanelPull
        {
            internal PoseSession.PanelParty Party;
            internal FacilityPanel Panel;
            // A range or sandbox. Null for the facility.
            internal SceneDef Map;
            internal FacilityRun.Config Config;
            internal ExternalReference<SceneDef> Destination;
            internal Player Actor;
            internal SosigExtruder Station;
            internal bool PauseBlocked, Started;
            internal Vector3 Feet, Forward;
            internal HeldCollision Left, Right;
        }

        // Mirror only the collision change made by GrindPlayer.KeepHolding.
        // Never rewrite a harness return, a replacement body or a new holder.
        private readonly struct HeldCollision
        {
            private readonly InteractionHand hand;
            private readonly Interactable item;
            private readonly Rigidbody body;

            internal HeldCollision(InteractionHand hand)
            {
                this.hand = hand;
                item = hand ? hand.HoldingInteractable : null;
                body = item && item.throwable && hand.IsHoldingSomething &&
                    !(hand.HoldingStorable && hand.HoldingStorable.IsHarnessed) ? item.Rigidbody : null;
                if (body && !body.detectCollisions) body = null;
            }

            internal void Restore()
            {
                if (body && item && hand && hand.HoldingInteractable == item && item.Rigidbody == body)
                    body.detectCollisions = true;
            }
        }

        private PanelPull CapturePull(SosigGrinder grinder)
        {
            var party = PoseSession.PanelParty.Capture(network);
            var actor = Singleton<Player>.I;
            var hub = UnityEngine.Object.FindFirstObjectByType<HubManager>();
            if (party == null || !actor || !hub || hub.gameObject.scene != grinder.gameObject.scene) return null;
            return new PanelPull
            {
                Party = party, Destination = grinder.sceneToLoad,
                Actor = actor, Station = hub.mainExtruder, PauseBlocked = Pause.BlockPauseUnpause,
                Feet = actor.transform.position, Forward = actor.Head.forward,
                Left = new HeldCollision(actor.GetInteractionHand(Hand.Left)),
                Right = new HeldCollision(actor.GetInteractionHand(Hand.Right))
            };
        }

        private bool BeginPull(FacilityPanel panel, SosigGrinder grinder, FacilityRun.Config config, FacilityGameMode mode)
        {
            var next = Transit.PreparedPartyMatches() ? CapturePull(grinder) : null;
            if (next == null || !ReserveLoadout(config,mode)) return false;
            next.Panel = panel;
            next.Config = config;
            pull = next;
            panelGrinder = grinder;
            return true;
        }

        // UpdateGrindPlayer stops the loop and clears its own active bit
        // after this call returns. Do not skip that surrounding method.
        private static bool FinishPanelGrind(SosigGrinder __instance)
        {
            var c = active;
            if (c == null || c.client || c.network.CampaignSeed.HasValue || c.pull == null ||
                !ReferenceEquals(__instance,c.panelGrinder)) return true;
            var previous = c.pull;
            c.pull = null;
            if (previous.Map)
            {
                // WaitSandbox loads the map, for the host as for the guests.
                if (previous.Party.Dispatch(null) && c.network.PartyReady)
                {
                    c.sandboxMap = previous.Map;
                    c.network.StartSandbox(MapKey(previous.Map), c.time);
                    return false;
                }
            }
            else if (previous.Party.Dispatch(c.reservedLoadout ? c.wallets : null) &&
                c.Transit.PreparedHealthValid()) return true;

            c.panelGrinder = null;
            c.returningToStation = previous;
            c.reservedLoadout = false;
            c.selectedLoadout = null;
            c.displayedBalance = -1;
            __instance.sceneToLoad = previous.Destination;
            // The range machine only takes one pull per visit unless told it is over.
            if (previous.Map)
                foreach (var panel in Panels()) AccessTools.Field(typeof(SandboxPanel),"_grinding").SetValue(panel,false);
            try
            {
                // A later direct grinder interaction must not dispatch the
                // stale config. Leave the visible campaign selection intact.
                var config = AccessTools.Field(typeof(FacilityPanel),"_config");
                if (previous.Panel && ReferenceEquals(config.GetValue(previous.Panel),previous.Config))
                {
                    config.SetValue(previous.Panel,null);
                    AccessTools.Field(typeof(FacilityPanel),"_mode").SetValue(previous.Panel,null);
                }
            }
            catch (Exception error) { Debug.LogException(error); }
            Debug.LogWarning("[Campaign] Party changed before launch. Returning to the Hub station.");
            return false;
        }

        private void RecoverPull()
        {
            var old = returningToStation;
            if (old == null) return;
            network.NextRaid = PoseSession.RaidSquads.Off;
            if (!old.Actor || old.Actor != Singleton<Player>.I || !old.Station || !old.Station.isActiveAndEnabled)
            {
                EndRecovery(true);
                return;
            }
            if (!old.Started)
            {
                // Begin on the host tick after the grinder has finished.
                old.Started = true;
                try
                {
                    if (!old.Station.Extruding)
                    {
                        old.Station.ExtrudePlayer();
                        if (old.Station.ExtrudingPlayer) return;
                    }
                }
                catch (Exception error) { Debug.LogException(error); }
                EndRecovery(true);
                return;
            }
            if (!old.Station.ExtrudingPlayer) EndRecovery(false);
        }

        private void EndRecovery(bool interrupted)
        {
            var old = returningToStation;
            if (old == null) return;
            returningToStation = null;
            try
            {
                if (interrupted && old.Actor && old.Actor == Singleton<Player>.I && !FLSceneManager.IsLoadingNewScene)
                    old.Actor.Teleport(old.Feet,old.Forward);
            }
            finally
            {
                if (!FLSceneManager.IsLoadingNewScene)
                {
                    Pause.BlockPauseUnpause = old.PauseBlocked;
                    if (interrupted) ViewFade.FadeToColor(default,.25f);
                }
                old.Left.Restore();
                old.Right.Restore();
            }
        }
    }
}
