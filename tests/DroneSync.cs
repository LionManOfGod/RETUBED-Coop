using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void DroneSync()
    {
        void Pump(PoseSession peer, long now)
        {
            Thread.Sleep(20);
            peer.Pump(now);
        }

        foreach (bool sandbox in new[] { false, true })
        {
            var session = Guid.NewGuid();
            var bind = new IPEndPoint(IPAddress.Loopback, 0);
            using var host = new PoseSession(session, 20, bind) { CampaignEnabled = true };
            using var guest = new PoseSession(session, 20, bind, host.LocalEndpoint) { CampaignEnabled = true };
            var events = new List<(uint Id, uint Content, TrackedPose Pose)>();
            guest.DroneReceived += (id, content, pose) => events.Add((id, content, pose));
            host.DroneReceived += (_, _, _) => throw new Exception("Host accepted a guest drone");
            bool Same((uint Id, uint Content, TrackedPose Pose) got, uint id, uint content, TrackedPose pose) => got.Id == id && got.Content == content && Alike(got.Pose, pose);
            var initial = Frame(1, 10).Head;
            var moved = Frame(2, 80).RightHand;
            const uint firstRoom = 20 ^ 0x43414D50u;
            var socket = (Socket)typeof(PoseSession).GetField("socket",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(host);

            // Use the host endpoint so the room, leader and payload checks
            // are exercised independently of UDP source filtering.
            void Send(uint room, ulong sender, uint id, uint sequence, TrackedPose pose)
            {
                var packet = new byte[44 + PosePacket.WorldPose];
                PosePacket.WriteHeader(packet, session.ToByteArray(), room, 63, sender);
                PosePacket.Write(packet, 32, sequence);
                PosePacket.Write(packet, 36, id);
                PosePacket.Write(packet, 40, 101);
                PosePacket.WriteWorldPose(packet, 44, pose);
                socket.SendTo(packet, guest.LocalEndpoint);
            }

            void EnterStage(uint layout, uint now)
            {
                host.ConfirmLayout(layout);
                guest.ConfirmLayout(layout);
                Pump(guest, now);
                Pump(host, now + 10);
                Pump(guest, now + 20);
                Check(host.Playing && guest.Playing, "drone trial layout agreement");
                guest.Publish(Frame(2, now + 30));
                Pump(host, now + 40);
            }

            guest.Publish(Frame(1, 10));
            Pump(host, 20);
            host.PublishDrone(7, 101, initial);
            if (sandbox) host.StartSandbox(4, 30);
            else host.StartCampaign(501, 30);
            Pump(guest, 40);
            EnterStage(97, 50);
            Check(events.Count == 0, "no Hub drone");
            guest.PublishDrone(7, 101, initial);
            Pump(host, 100);
            host.PublishDrone(0, 101, initial);
            host.PublishDrone(7, 101, default);
            Send(20, host.LocalId, 7, 99, initial);
            Send(firstRoom, guest.LocalId, 7, 99, initial);
            Send(firstRoom, host.LocalId, 0, 99, initial);
            Send(firstRoom, host.LocalId, 7, 99, new TrackedPose(float.NaN, 0, 0, 0, 0, 0, 1));
            Pump(guest, 110);
            Check(events.Count == 0, "invalid room, leader, identity and pose refused");
            host.PublishDrone(7, 101, initial);
            if (sandbox)
            {
                Send(firstRoom, host.LocalId, 7, 1, initial);
                Pump(guest, 120);
                Check(events.Count == 0, "no facility drones in sandbox");
                continue;
            }
            host.PublishDrone(7, 101, moved);
            host.PublishDrone(7, 202, initial);
            Send(firstRoom, host.LocalId, 7, 1, initial);
            Pump(guest, 120);
            Check(events.Count == 2 && Same(events[0], 7u, 101u, initial) &&
                Same(events[1], 7u, 101u, moved), "drone motion, stable content and stale pose rejection");

            host.PublishDrone(7, 0, moved);
            host.PublishDrone(7, 0, moved);
            host.PublishDrone(7, 101, initial);
            Pump(guest, 130);
            Check(events.Count == 3 && Same(events[2], 7u, 0u, moved),
                "one retirement despite repeated expiry and late motion");

            host.PullExit(140, handle: 2);
            Pump(host, 150);
            Pump(guest, 160);
            Check(!guest.Playing && guest.StageNumber == 1, "drone trial stage transition");
            EnterStage(98, 170);
            Send(firstRoom, host.LocalId, 8, 100, initial);
            host.PublishDrone(7, 202, initial);
            Pump(guest, 220);
            Check(events.Count == 4 && Same(events[3], 7u, 202u, initial),
                "new stage reuses retired ID and rejects unseen prior-stage drone");
            Pump(host, 3300);
            Check(!host.Tracks.ContainsKey(guest.LocalId), "expired drone viewer");
            host.PublishDrone(7, 202, moved);
            Pump(guest, 3310);
            Check(events.Count == 4, "drone broadcasts stop after viewer expiry");
        }
        Console.WriteLine("PASS facility drone authority, motion, retirement, stage isolation and viewer expiry");
    }
}
