using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void WorldSync()
    {
        // The largest facility fits in one packet and survives encoding.
        var full = new WorldSnapshot { Signature = 9, Alarm = 60, Gravity = 2.5f, GravityLook = .5f, Clock = 1.5f, ClockLook = -.25f,
            FlagCount = WorldSnapshot.MaxFlags, TurretCount = WorldSnapshot.MaxTurrets };
        full[0] = full[4095] = true;
        full.Turrets[63] = new WorldSnapshot.Turret { Angle = 65535, Flags = 15, Shots = 255 };
        var bytes = new byte[WorldSnapshot.MaxSize];
        var copy = new WorldSnapshot();
        Check(full.Encode(bytes) == bytes.Length && bytes.Length < 1200 && copy.Decode(bytes,bytes.Length) &&
            copy.Signature == 9 && copy.Alarm == 60 && copy.Gravity == 2.5f && copy.GravityLook == .5f && copy.Clock == 1.5f &&
            copy.ClockLook == -.25f && copy[0] && !copy[1] && copy[4095] && copy.Turrets[63].Angle == 65535 &&
            copy.Turrets[63].Flags == 15 && copy.Turrets[63].Shots == 255,"full facility snapshot");
        Check(!copy.Decode(bytes,bytes.Length-1) && !copy.Decode(bytes,63),"truncated facility snapshot");
        foreach (var (offset,value) in new[] { (40,float.NaN), (40,-1f), (44,11f), (48,2f), (52,0f), (56,float.PositiveInfinity) })
        {
            var bad = (byte[])bytes.Clone();
            PosePacket.WriteFloat(bad,offset,value);
            Check(!copy.Decode(bad,bad.Length),$"bad facility value at {offset}");
        }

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
            var seen = new List<(float Alarm, bool Second)>();
            var asked = new List<int>();
            guest.WorldReceived += s => seen.Add((s.Alarm,s[1]));
            guest.WorldRequested += (_, _, _) => throw new Exception("Guest handled a facility request");
            host.WorldReceived += _ => throw new Exception("Host accepted a facility snapshot");
            host.WorldRequested += (player, id, _) => { Check(player == guest.LocalId,"facility request owner"); asked.Add(id); };
            var state = new WorldSnapshot { FlagCount = 3, Alarm = 5 };
            var socket = (Socket)typeof(PoseSession).GetField("socket",BindingFlags.NonPublic | BindingFlags.Instance).GetValue(host);
            const uint firstRoom = 20 ^ 0x43414D50u;

            void Forge(uint room, ulong sender, uint sequence)
            {
                var packet = new byte[WorldSnapshot.MaxSize];
                PosePacket.WriteHeader(packet,session.ToByteArray(),room,67,sender);
                PosePacket.Write(packet,32,sequence);
                socket.SendTo(packet,state.Encode(packet),SocketFlags.None,guest.LocalEndpoint);
            }

            void EnterStage(uint layout, uint now)
            {
                host.ConfirmLayout(layout);
                guest.ConfirmLayout(layout);
                Pump(guest, now);
                Pump(host, now + 10);
                Pump(guest, now + 20);
                Check(host.Playing && guest.Playing, "facility trial layout agreement");
                guest.Publish(Frame(2, now + 30));
                Pump(host, now + 40);
            }

            guest.Publish(Frame(1, 10));
            Pump(host, 20);
            host.PublishWorld(state);
            if (sandbox) host.StartSandbox(4, 30);
            else host.StartCampaign(501, 30);
            Pump(guest, 40);
            Check(!guest.RequestWorld(new[] { 1 },0),"no facility request before play");
            EnterStage(97, 50);
            host.PublishWorld(state);
            Pump(guest, 100);
            if (sandbox)
            {
                Check(seen.Count == 0 && !guest.RequestWorld(new[] { 1 },0),"no facility hardware in sandbox");
                continue;
            }
            Check(seen.Count == 1 && seen[0] == (5f,false),"facility snapshot arrival");
            Forge(20,host.LocalId,50);
            Forge(firstRoom,guest.LocalId,50);
            Forge(firstRoom,host.LocalId,1);
            Pump(guest, 110);
            Check(seen.Count == 1,"wrong room, sender and stale facility snapshot refused");
            state[1] = true;
            state.Alarm = 0;
            host.PublishWorld(state);
            Pump(guest, 120);
            Check(seen.Count == 2 && seen[1] == (0f,true),"facility change arrival");

            Check(!guest.RequestWorld(new int[0],0) && !host.RequestWorld(new[] { 1 },0),"empty or host request");
            Check(guest.RequestWorld(new[] { 1, 2 },7) && guest.RequestWorld(new[] { 2 },7) && guest.RequestWorld(new int[0],9),"facility requests sent");
            Pump(host, 130);
            Check(string.Join(",",asked) == "1,2,-1,2,-1","repeated alarm counts once: " + string.Join(",",asked));
            asked.Clear();
            guest.RequestWorld(new[] { WorldSnapshot.MaxFlags },0);
            Pump(host, 140);
            Check(asked.Count == 0,"unknown facility object refused");
            guest.RequestWorld(new[] { 1 },0);
            Pump(host, 900);
            Check(asked.Count == 0,"request without recent tracking refused");

            guest.Publish(Frame(3, 910));
            Pump(host, 910);
            host.PullExit(920, handle: 2);
            Pump(host, 930);
            Pump(guest, 940);
            EnterStage(98, 950);
            host.PublishWorld(state);
            Pump(guest, 1000);
            Check(seen.Count == 3,"facility snapshot after stage change");
        }
        Console.WriteLine("PASS facility hardware packets, authority, requests, alarm tokens and stage isolation");
    }
}
