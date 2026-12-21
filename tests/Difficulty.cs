using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void DifficultySync()
    {
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        void Pump(PoseSession peer,long now) { Thread.Sleep(15); peer.Pump(now); }
        var key = Guid.NewGuid();
        using var host = new PoseSession(key,20,bind) { CampaignEnabled=true };
        using var guest = new PoseSession(key,20,bind,host.LocalEndpoint) { CampaignEnabled=true };
        guest.SetDifficulty(42);
        guest.Publish(Frame(1,10));
        Pump(host,20);
        host.Publish(Frame(1,30));
        Pump(guest,40);
        Check(host.Difficulty==null && guest.Difficulty==null && guest.Tracks.ContainsKey(host.LocalId),
            "unconfigured host sends ordinary poses and ignores local guest settings");

        for (int player=0;player<3;player++)
            for (int npc=0;npc<3;npc++)
                for (int duration=0;duration<3;duration++)
                {
                    byte value = (byte)(player | npc<<2 | duration<<4);
                    host.SetDifficulty(value);
                    Check(host.Difficulty==value,"valid difficulty combination");
                }
        foreach (byte invalid in new byte[] {3,12,48,64,128,255}) host.SetDifficulty(invalid);
        Check(host.Difficulty==42,"out-of-range fields and reserved bits rejected");
        var pose = Frame(2,50);
        var origin = new TrackedPose(0,0,0,0,0,0,1);
        var full = new PoseFrame(2,50,pose.Head,pose.LeftHand,pose.RightHand,
            leftGrip:new Grip(7,1),rightGrip:new Grip(8,2),leftReference:origin,rightReference:origin,
            pockets:Enumerable.Repeat(new Holster(2,pose.Head),Holster.Count).ToArray());
        Check(new PosePacket(host.LocalId,full).Length==PosePacket.Maximum,"maximum pose fixture");
        host.Publish(full);
        Pump(guest,60);
        guest.SetDifficulty(0);
        Check(guest.Difficulty==42 && guest.Tracks[host.LocalId].Latest.Pockets.Last().Capacity==2,
            "host difficulty survives a full equipment pose and guest override attempt");

        var field = typeof(PoseSession).GetField("socket",BindingFlags.Instance | BindingFlags.NonPublic);
        var server = (Socket)field.GetValue(host);
        var client = (Socket)field.GetValue(guest);
        var forged = new byte[PosePacket.Size+1];
        Check(new PosePacket(guest.LocalId,Frame(3,70)).Encode(forged,key.ToByteArray(),20),"guest fixture");
        forged[3]=62;
        forged[forged.Length-1]=1;
        client.SendTo(forged,host.LocalEndpoint);
        Pump(host,75);
        Check(host.Difficulty==42 && host.Tracks[guest.LocalId].Latest.Sequence==1,
            "guest difficulty packets rejected before accepting a pose");
        Check(new PosePacket(host.LocalId,Frame(3,70)).Encode(forged,key.ToByteArray(),20),"host fixture");
        forged[3]=62;
        forged[forged.Length-1]=3;
        server.SendTo(forged,guest.LocalEndpoint);
        Pump(guest,80);
        Check(guest.Difficulty==42 && guest.Tracks[host.LocalId].Latest.Sequence==2,
            "malformed difficulty does not consume a pose sequence");

        using var late = new PoseSession(key,20,bind,host.LocalEndpoint);
        using var third = new PoseSession(key,20,bind,host.LocalEndpoint);
        late.Publish(Frame(1,85));
        third.Publish(Frame(1,85));
        Pump(host,90);
        host.SetDifficulty(0);
        host.Publish(Frame(3,95));
        foreach (var peer in new[] {guest,late,third})
        {
            Pump(peer,100);
            Check(peer.Difficulty==0,"explicit zero reaches all guests including late joins");
        }
        host.SetDifficulty(21);
        host.Publish(full);
        Pump(guest,110);
        Check(guest.Difficulty==0,"prior host pose cannot roll settings back");
        host.Publish(Frame(4,120));
        Pump(guest,130);
        Check(guest.Difficulty==21,"newest host pose changes settings");
        Pump(host,3200);
        Pump(guest,3200);
        host.SetDifficulty(6);
        guest.Publish(Frame(4,3210));
        Pump(host,3220);
        host.Publish(Frame(5,3230));
        Pump(guest,3240);
        Check(guest.Difficulty==6,"Hub reconnect receives settings without a new selection");

        void Travel(bool sandbox)
        {
            var session = Guid.NewGuid();
            using var leader = new PoseSession(session,20,bind) { CampaignEnabled=true };
            using var peer = new PoseSession(session,20,bind,leader.LocalEndpoint) { CampaignEnabled=true };
            peer.Publish(Frame(1,10));
            Pump(leader,20);
            leader.SetDifficulty(9);
            leader.Publish(Frame(50,25));
            Pump(peer,30);
            if (sandbox) leader.StartSandbox(4,40);
            else leader.StartCampaign(123,40);
            Pump(peer,50);
            leader.ConfirmLayout(97);
            peer.ConfirmLayout(97);
            peer.Pump(60);
            Pump(leader,70);
            Pump(peer,80);
            Check(peer.Playing && peer.Sandbox==sandbox && peer.Difficulty==9,"difficulty persists through load");
            peer.Publish(Frame(2,90));
            Pump(leader,100);
            leader.SetDifficulty(34);
            leader.Publish(Frame(1,110));
            Pump(peer,120);
            Check(peer.Difficulty==34,"new room uses its own pose sequence for difficulty");
        }
        Travel(false);
        Travel(true);
        Console.WriteLine("PASS host difficulty, invalid fields, maximum pose, late join, reconnect and both travel modes");
    }
}
