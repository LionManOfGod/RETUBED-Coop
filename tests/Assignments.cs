using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void Assignments()
    {
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        var session = Guid.NewGuid();
        using var host = new PoseSession(session,12,bind) { CampaignEnabled=true };
        using var guest = new PoseSession(session,12,bind,host.LocalEndpoint) { CampaignEnabled=true };
        using var stranger = new UdpClient(bind);
        var field = typeof(PoseSession).GetField("socket",BindingFlags.Instance | BindingFlags.NonPublic);
        var server = (Socket)field.GetValue(host);
        var client = (Socket)field.GetValue(guest);
        void Host(long t) { Thread.Sleep(10); host.Pump(t); }
        void Guest(long t) { Thread.Sleep(10); guest.Pump(t); }
        byte[] Take(Socket socket,byte kind)
        {
            var packet = new byte[2048];
            Check(socket.Poll(1000000,SelectMode.SelectRead),"missing assignment packet "+kind);
            int length = socket.Receive(packet);
            Check(length>=40 && packet[3]==kind,"expected packet "+kind);
            Array.Resize(ref packet,length);
            return packet;
        }
        const string npc = "Hub/Élodie", job = "mission/配達";
        var results = new List<bool>();
        guest.AssignmentResult = results.Add;
        int calls = 0;
        bool approve = true;
        host.GuestGreeting = (id,name,_) => id==guest.LocalId && name==npc;
        host.GuestAssignment = (id,name,reference,generated,frame) =>
        {
            Check(id==guest.LocalId && name==npc && reference==job &&
                frame.Sequence==host.Tracks[id].Latest.Sequence,"assignment uses host conversation and current pose");
            Check(generated==(calls==0),"generated versus authored assignment");
            calls++;
            return approve;
        };

        guest.Publish(Frame(1,10));
        Host(20);
        Check(!guest.AcceptAssignment(job,true,20) && guest.Greet(npc,20) &&
            !guest.AcceptAssignment(" ",true,20) && !guest.AcceptAssignment(new string('商',65),true,20) &&
            guest.AcceptAssignment(job,true,20) && !guest.AcceptAssignment(job,false,21),
            "one bounded assignment after greeting");
        var greeting = Take(server,59);
        var request = Take(server,60);
        client.SendTo(request,host.LocalEndpoint);
        client.SendTo(greeting,host.LocalEndpoint);
        stranger.Send(request,request.Length,host.LocalEndpoint);
        Host(40);
        Check(calls==0,"early assignment and wrong route cannot use greeting");
        guest.Pump(125);
        Host(135);
        var answer = Take(client,61);
        Check(calls==1 && results.Count==0,"retry after reordered greeting");
        var wrong = (byte[])answer.Clone();
        wrong[45]^=1;
        server.SendTo(wrong,guest.LocalEndpoint);
        stranger.Send(answer,answer.Length,guest.LocalEndpoint);
        Guest(155);
        Check(results.Count==0,"wrong reference and wrong response endpoint rejected");
        guest.Pump(230);
        Host(240);
        Guest(250);
        Check(calls==1 && results.Count==1 && results[0],"lost approval repeated without repeating assignment");
        server.SendTo(answer,guest.LocalEndpoint);
        Guest(260);
        Check(results.Count==1,"duplicate result ignored");

        guest.Publish(Frame(2,600));
        approve=false;
        Check(guest.Greet(npc,600) && guest.AcceptAssignment(job,false,600),"request authored assignment");
        Host(610);
        Take(client,61);
        approve=true;
        guest.Pump(710);
        Host(720);
        Guest(730);
        Check(calls==2 && results.Count==2 && !results[1] && !guest.AcceptAssignment(job,false,740),
            "denial repeated once and consumes greeting");

        guest.Publish(Frame(3,1200));
        Check(guest.Greet(npc,1200),"new conversation");
        Host(1210);
        var replay = (byte[])request.Clone();
        PosePacket.Write(replay,36,1200);
        client.SendTo(replay,host.LocalEndpoint);
        Host(1220);
        Check(calls==2,"fresh action cannot borrow an earlier conversation");
        host.AllowInteraction = _ => false;
        Check(guest.AcceptAssignment(job,false,1230),"host validates assignment interaction");
        Host(1240);
        host.AllowInteraction = null;
        Guest(1250);
        Check(calls==2 && results.Count==3 && !results[2],"interaction denial sent to guest");

        guest.Publish(Frame(4,1800));
        Check(guest.Greet(npc,1800) && guest.AcceptAssignment(job,false,1800),"pending assignment");
        Host(1810);
        var late = Take(client,61);
        guest.Pump(3300);
        server.SendTo(late,guest.LocalEndpoint);
        Guest(3310);
        Check(calls==3 && results.Count==4 && !results[3],"timeout reports failure once and ignores late approval");

        guest.Publish(Frame(5,3500));
        Check(guest.Greet(npc,3500),"Hub conversation before travel");
        Host(3510);
        host.StartCampaign(11,3520);
        Guest(3530);
        host.ConfirmLayout(73);
        guest.ConfirmLayout(73);
        guest.Pump(3540);
        Host(3550);
        Guest(3560);
        guest.Publish(Frame(6,4100));
        Check(!guest.AcceptAssignment(job,false,4100) && guest.Greet(npc,4100),"travel requires new greeting");
        Host(4110);
        Check(host.PublishHealth(guest.LocalId,new HealthSnapshot(1,0,Life.Down,30000)) &&
            host.PublishHealth(guest.LocalId,new HealthSnapshot(2,1)),"interrupt conversation with down and revive");
        Guest(4120);
        guest.Publish(Frame(7,4700));
        Check(!guest.AcceptAssignment(job,false,4700) && guest.Greet(npc,4700),"revive clears guest conversation");
        Host(4710);
        Check(guest.AcceptAssignment(job,false,4720),"capture delayed facility request");
        var beforeLoss = Take(server,60);
        Host(7800);
        Check(host.Parked(guest.LocalId),"assignment owner parked");
        guest.Publish(Frame(8,7810));
        Host(7820);
        Guest(7830);
        Host(7840);
        guest.Publish(Frame(9,7850));
        PosePacket.Write(beforeLoss,36,7850);
        client.SendTo(beforeLoss,host.LocalEndpoint);
        Host(7860);
        Check(calls==3 && host.Tracks.ContainsKey(guest.LocalId) && !guest.AcceptAssignment(job,false,7860),
            "reconnect clears old greeting even on a current pose");

        guest.Publish(Frame(10,8000));
        Check(guest.Greet(npc,8000),"facility greeting before expiry");
        Host(8010);
        // Keep the connection alive while the guest clock runs slightly slow.
        // The host deadline must stand independently of the supplied timestamps.
        uint sequence=10;
        for (uint t=10000;t<=98000;t+=2000)
        {
            guest.Publish(Frame(++sequence,t-100));
            Host(t+10);
        }
        Check(!guest.AcceptAssignment(job,false,98000),"guest greeting expires at 90 seconds");
        PosePacket.Write(beforeLoss,32,8000);
        PosePacket.Write(beforeLoss,36,97900);
        client.SendTo(beforeLoss,host.LocalEndpoint);
        Host(98020);
        Guest(98030);
        Check(calls==3,"host greeting expires independently");
        guest.Publish(Frame(++sequence,98100));
        Check(guest.Greet(npc,98100) && guest.AcceptAssignment(job,false,98100),"fresh facility conversation");
        Host(98110);
        Guest(98120);
        Check(calls==4 && results[results.Count-1],"facility assignment after expiry and reconnect");
        // The guest can finish a long conversation just before starting a
        // second one. The assignment throttle is independent of the greeting.
        guest.Publish(Frame(++sequence,98700));
        Check(guest.Greet(npc,98700),"begin longer conversation");
        Host(98710);
        guest.Publish(Frame(++sequence,99200));
        Check(guest.AcceptAssignment(job,false,99200),"assignment at end of conversation");
        Host(99210);
        Guest(99220);
        guest.Publish(Frame(++sequence,99250));
        Check(guest.Greet(npc,99250) && !guest.AcceptAssignment(job,false,99250),
            "guest cooldown applies across greetings");
        PosePacket.Write(beforeLoss,32,99250);
        PosePacket.Write(beforeLoss,36,99250);
        client.SendTo(beforeLoss,host.LocalEndpoint);
        Host(99260);
        guest.Publish(Frame(++sequence,99750));
        client.SendTo(beforeLoss,host.LocalEndpoint);
        Host(99760);
        Check(calls==5,"host rate denial remains final after cooldown");
        guest.Publish(Frame(++sequence,99800));
        Check(guest.Greet("unavailable",99800) && guest.AcceptAssignment(job,false,99800),
            "send pending request before greeting decision");
        Host(99810);
        Guest(99820);
        Check(calls==5 && !results[results.Count-1],"denied greeting cannot authorize assignment");
        Console.WriteLine("PASS greeting-bound assignments, reordered and lost packets, denial, replay, revive, expiry and rejoin");
    }
}
