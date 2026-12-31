using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using UnityEngine;

namespace RetubedCoop
{
    // A new level takes everybody, not only whoever pulled the lever. A raid's exit takes one player, slowly.
    public sealed partial class PresencePlugin
    {
        internal const byte GrindWord = 30;
        private const byte GrindAll = 1, GrindOne = 2, GrindOff = 3;
        internal const float RaidGrind = 10;
        private readonly GroupGrind grind = new GroupGrind();
        // Who cannot be hurt, and until when.
        private readonly Dictionary<ulong, float> ground = new Dictionary<ulong, float>();
        private (ulong By, bool Hub, uint Handle)? exitPulled;
        private float exitAt, raidPullAt;
        private uint raidExit;
        private bool panelGround;
        private PoseSession grindSession;

        private bool Beside(TrackedPose head)
        {
            foreach (var track in session.Tracks.Values)
                if (track.Latest.Head.IsValid && ItemLease.DistanceSquared(track.Latest.Head, head) < 2.5f * 2.5f) return true;
            return false;
        }

        internal bool BeingGround(ulong id) => ground.TryGetValue(id, out float until) && Time.realtimeSinceStartup < until;

        // What is answered everywhere. The Hub's desk adds to it.
        internal static byte[] Answers(PoseSession session, ulong from, byte[] data) => DoorPieces.Hear(session, from, data) ?? Reclaims.Answer(session, from, data) ?? walker?.HearGrind(session, from, data);

        private byte[] HearGrind(PoseSession from, ulong who, byte[] data)
        {
            if (data.Length != 6 || data[0] != GrindWord || from != session) return null;
            float time = BitConverter.ToSingle(data, 2);
            if (!(time >= 0 && time <= 20)) return null;
            if (data[1] == GrindAll && guest && who == session.HostId) GrindParty(time);
            else if (data[1] == GrindOne)
            {
                ground[who] = Time.realtimeSinceStartup + time + 1;
                if (FeetOf(who) is Vector3 feet) grind.Play(feet, time);
                Debug.Log($"[Grind] Player={who}, {time:F1} s.");
            }
            else if (data[1] == GrindOff)
            {
                ground.Remove(who);
                if (guest && who == session.HostId && !session.Raid) StopGrind();
            }
            else return null;
            return new[] { StationDesk.Ok };
        }

        private void TellGrind(byte kind, float time)
        {
            var data = new byte[6];
            data[0] = GrindWord;
            data[1] = kind;
            BitConverter.GetBytes(time).CopyTo(data, 2);
            foreach (ulong id in session.Tracks.Keys.ToArray()) session.Call(id, data, answer => { }, Clock);
        }

        private Vector3? FeetOf(ulong id)
        {
            if (!session.Tracks.TryGetValue(id, out var track) || GotOut(id)) return null;
            var head = At(track.Latest.Head);
            return Physics.Raycast(head, Vector3.down, out var floor, 2.6f, Singleton<AIManager>.I.environmentLayerMask & ~(1 << 11), QueryTriggerInteraction.Ignore) ?
                floor.point : head + Vector3.down * 1.65f;
        }

        // The machine this player stands in, if any.
        private static Vector3? MachineAt(Vector3 feet)
        {
            var machine = SosigGrinder.All.FirstOrDefault(m => m && m.InRadius(feet));
            return machine ? machine.transform.position : (Vector3?)null;
        }

        private void GrindParty(float time)
        {
            foreach (ulong id in session.Tracks.Keys)
            {
                ground[id] = Time.realtimeSinceStartup + time + 1;
                if (id != session.HostId && FeetOf(id) is Vector3 feet) grind.Play(feet, time);
            }
            ground[session.LocalId] = Time.realtimeSinceStartup + time + 1;
            // What a downed player dropped on its strap goes back where it belongs.
            gate?.Gather();
            if (!player || session.Server && !guest || appliedPhase != Life.Standing) return;
            // The Hub's machine has the host already.
            if (!guest && !session.Playing) return;
            grind.Begin(player, time, MachineAt(player.transform.position));
            grind.Play(player.transform.position, time);
        }

        private void StopGrind()
        {
            ground.Clear();
            grind.Quiet();
            grind.Release();
        }

        // Host: somebody pulled the lever of a way out.
        private bool OnExitPulled(ulong by, bool hub, uint handle)
        {
            if (smoke) return false;
            if (exitPulled != null) return true;
            float time = GroupGrind.Length(SosigGrinder.All.FirstOrDefault(m => m));
            exitPulled = (by, hub, handle);
            exitAt = Time.realtimeSinceStartup + time + .2f;
            Debug.Log($"[Grind] Player={by} pulled the lever. Everybody goes in {time:F1} s.");
            TellGrind(GrindAll, time);
            GrindParty(time);
            return true;
        }

        // In a raid each player leaves alone, in this player's own time.
        private void OnRaidLever(SosigGrinder machine, uint exit)
        {
            if (grind.On || raidExit != 0 || hostOut || appliedPhase != Life.Standing || !player) return;
            raidExit = exit;
            raidPullAt = 0;
            grind.Begin(player, RaidGrind, machine.transform.position);
            grind.Play(machine.transform.position, RaidGrind);
            ground[session.LocalId] = Time.realtimeSinceStartup + RaidGrind + 10;
            TellGrind(GrindOne, RaidGrind);
        }

        private void UpdateGrind()
        {
            grind.Tick();
            if (session != grindSession)
            {
                grindSession = session;
                ground.Clear();
                exitPulled = null;
                raidExit = 0;
                panelGround = false;
                if (session != null)
                {
                    session.HoldExit = OnExitPulled;
                    var own = session;
                    session.Answering ??= (from, data) => Answers(own, from, data);
                }
            }
            if (grind.Waited > 60) grind.Release();
            if (session == null || session.LocalId == 0) { if (grind.Waited > 3) grind.Release(); return; }
            if (campaign != null) campaign.RaidLever = OnRaidLever;
            foreach (var pair in targets) pair.Value.Safe = BeingGround(pair.Key);
            if (!guest)
            {
                // The ten seconds are over, and the Hub's machine takes the host. Now it takes the others as well.
                float time = campaign?.PanelSeconds ?? 0;
                if (time > 0 && !panelGround) { TellGrind(GrindAll, time); GrindParty(time); }
                else if (time <= 0 && panelGround && !session.CampaignSeed.HasValue) { TellGrind(GrindOff, 0); StopGrind(); }
                panelGround = time > 0;
                if (exitPulled is { } exit)
                {
                    if (!session.Playing) exitPulled = null;
                    else if (Time.realtimeSinceStartup >= exitAt)
                    {
                        if (session.FinishExit(exit.By, exit.Hub, exit.Handle, Clock)) exitPulled = null;
                        else if (Time.realtimeSinceStartup > exitAt + 4)
                        {
                            Debug.LogWarning("[Grind] The way out did not open. Everybody stays.");
                            exitPulled = null;
                            TellGrind(GrindOff, 0);
                            StopGrind();
                        }
                    }
                }
            }
            if (raidExit != 0)
            {
                if (!grind.On || !session.Playing || session.Returning || hostOut) raidExit = 0;
                else if (grind.Done)
                {
                    // One answer can get lost, and another player may be on the way out at the same moment.
                    if (Time.realtimeSinceStartup >= raidPullAt) { raidPullAt = Time.realtimeSinceStartup + 1; session.PullExit(Clock, true, raidExit); }
                    if (grind.Waited > 8)
                    {
                        Debug.LogWarning("[Grind] The host did not let this player out.");
                        raidExit = 0;
                        TellGrind(GrindOff, 0);
                        StopGrind();
                    }
                }
            }
            else if (grind.Waited > 8 && !session.Returning && (session.Playing || !session.CampaignSeed.HasValue)) StopGrind();
            if (hostExtracted && player) KeepHands();
        }

        // The host got out and stays until the others are done. Nothing leaves these hands, and nobody else sees it.
        private void KeepHands()
        {
            foreach (var hand in new[] { player.LeftInteractionHand, player.RightInteractionHand })
            {
                if (!hand || !hand.HoldingInteractable || !hand.HoldingInteractable.throwable) continue;
                hand.doNotDrop.Set(1);
                var item = SharedItems.Primary(hand.HoldingInteractable);
                if (item && shared != null && shared.RegisteredItem(item) && !shared.Hidden(item)) shared.SetAway(item, true);
            }
        }
    }
}
