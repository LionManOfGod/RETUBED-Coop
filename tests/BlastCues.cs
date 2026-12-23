using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void BlastCues()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,1,bind);
        using var a = new PoseSession(key,1,bind,host.LocalEndpoint);
        using var b = new PoseSession(key,1,bind,host.LocalEndpoint);
        using var c = new PoseSession(key,1,bind,host.LocalEndpoint);
        var peers = new[] {a,b,c};
        var counts = new int[3];
        for (int i=0; i<3; i++)
        {
            int slot = i;
            peers[i].BlastReceived += (kind,prefab,x,y,z) =>
            {
                Check(kind == BlastKind.Cryo && prefab == 77 && x == 2 && y == -3 && z == 4,"blast cue content");
                counts[slot]++;
            };
            peers[i].Publish(Frame(1,10));
        }
        Thread.Sleep(20);
        host.Pump(20);
        Check(host.Tracks.Count == 3,"registered blast recipients");
        a.PublishBlast(BlastKind.Frag,77,0,0,0);
        host.PublishBlast((BlastKind)8,77,0,0,0);
        host.PublishBlast(BlastKind.Force,77,float.NaN,0,0);
        host.PublishBlast(BlastKind.Force,77,0,float.PositiveInfinity,0);
        host.PublishBlast(BlastKind.Force,77,0,0,-10001);
        host.PublishBlast(BlastKind.Cryo,77,2,-3,4);
        host.PublishBlast(BlastKind.Cryo,77,2,-3,4);
        Thread.Sleep(20);
        host.Pump(40);
        for (int i=0; i<3; i++)
        {
            peers[i].Pump(50);
            Check(counts[i] == 2 && peers[i].Rejected >= 8 && !peers[i].LocalHealth.HasValue,"only valid host cues, once each");
        }
        using var sender = new UdpClient(bind);
        using var other = new UdpClient(bind);
        using var guest = new PoseSession(key,1,bind,(IPEndPoint)sender.Client.LocalEndPoint);
        int played = 0;
        guest.BlastReceived += (_,_,_,_,_) => played++;
        var packet = new byte[56];
        PosePacket.WriteHeader(packet,key.ToByteArray(),1,45,host.LocalId);
        void Send(UdpClient socket, uint sequence)
        {
            PosePacket.Write(packet,32,sequence);
            socket.Send(packet,packet.Length,guest.LocalEndpoint);
        }
        Send(other,8);
        Send(sender,uint.MaxValue-1);
        Send(sender,0);
        Send(sender,uint.MaxValue);
        Send(sender,uint.MaxValue);
        Send(sender,32);
        Send(sender,0);
        Thread.Sleep(20);
        guest.Pump(60);
        Check(played == 4 && guest.Rejected == 2 && guest.Accepted == 5,
            $"wrong endpoint, wraparound, reordering and stale cues ({played}, {guest.Rejected}, {guest.Accepted})");
        Console.WriteLine("PASS four-player blast cues, source, sequence window and invalid values");
    }
}
