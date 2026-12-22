using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using RetubedCoop;
using Port = RetubedCoop.VendoStock.Port;

static partial class Program
{
    static void VendoStockRoundTrip()
    {
        const uint station = 0x10D64F85, chip = 0xBFB00B2C, m111 = 0x278DDF16, no69 = 0x042B93C0;
        var items = new[] { m111, no69 };
        var apps = new[] { "ChipR", "Åpp" };
        var ports = new[] { new Port(false,chip,0,false,items,apps), new Port(true),
            new Port(true,chip,int.MinValue,true), new Port(false) };
        var sample = new VendoStock(station,uint.MaxValue,ports);
        items[0] = 0;
        apps[1] = "";
        ports[0] = null;
        var packet = Enumerable.Repeat((byte)0xAA,VendoStock.Maximum+1).ToArray();
        int length = sample.Write(packet);
        var read = VendoStock.Read(packet,length);
        Check(length == sample.Length && packet.Take(32).All(b => b == 0xAA) && packet[length] == 0xAA &&
            read.Station == station && read.Revision == uint.MaxValue && read.Ports.Count == 4 &&
            read.Ports[0].Chip == chip && read.Ports[0].Seed == 0 && !read.Ports[0].Locked &&
            read.Ports[0].Items.SequenceEqual(new[] { m111,no69 }) &&
            read.Ports[0].Apps.SequenceEqual(new[] { "ChipR","Åpp" }) &&
            read.Ports[1].Locked && read.Ports[1].Chip == 0 && read.Ports[2].Broken &&
            read.Ports[2].Seed == int.MinValue && !read.Ports[3].Locked && read.Ports[3].Chip == 0,
            "VendO ordered stock, immutable input, empty, locked and broken ports");
        for (int n = 0; n < length; n++) Check(VendoStock.Read(packet,n) == null,"truncated VendO stock");
        Check(VendoStock.Read(packet,length+1) == null && VendoStock.Read(null,length) == null &&
            VendoStock.Read(new byte[length-1],length) == null, "invalid VendO envelope length");
        void Reject(int at, byte value, int count = 1)
        {
            var bad = (byte[])packet.Clone();
            for (int i = 0; i < count; i++) bad[at+i] = value;
            Check(VendoStock.Read(bad,length) == null,"invalid VendO field at " + at);
        }
        Reject(32,0,4); Reject(36,0,4); Reject(40,0); Reject(40,9);
        Reject(41,128); Reject(41,4); Reject(42,0,4); Reject(50,65); Reject(51,9);
        Reject(52,0,4); Reject(60,0); Reject(60,65); Reject(61,0xFF); Reject(61,10);

        var full = new Port(false,chip,items:Enumerable.Repeat(m111,64).ToArray());
        var maxPorts = Enumerable.Repeat(new Port(false,chip),8).ToArray();
        for (int i = 0; i < 4; i++) maxPorts[i] = full;
        maxPorts[4] = new Port(false,chip,items:Enumerable.Repeat(no69,11).ToArray(),apps:new[] { "AB" });
        var max = new VendoStock(station,1,maxPorts);
        Check(max.Write(packet) == VendoStock.Maximum && VendoStock.Read(packet,max.Length).Ports[4].Apps.Single() == "AB" &&
            VendoStock.Read(packet,max.Length+1) == null,"VendO datagram exact limit");
        void Invalid(Action construct)
        {
            try { construct(); }
            catch (ArgumentException) { return; }
            throw new Exception("Invalid VendO accepted");
        }
        maxPorts[4] = new Port(false,chip,items:Enumerable.Repeat(no69,11).ToArray(),apps:new[] { "ABC" });
        Invalid(() => new VendoStock(station,1,maxPorts));
        Invalid(() => new Port(true,broken:true));
        Invalid(() => new Port(false,chip,items:new uint[] { 0 }));
        Invalid(() => new Port(false,chip,apps:new[] { new string('Å',33) }));
        Invalid(() => sample.Write(new byte[length-1]));

        var session = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(session,20,bind) { CampaignEnabled = true };
        using var guest = new PoseSession(session,20,bind,host.LocalEndpoint) { CampaignEnabled = true };
        void Pump(PoseSession peer,long now) { Thread.Sleep(15); peer.Pump(now); }
        guest.Publish(Frame(1,10));
        Pump(host,20);
        host.StartCampaign(501,30);
        Pump(guest,40);
        host.ConfirmLayout(97);
        guest.ConfirmLayout(97);
        guest.Pump(50);
        Pump(host,60);
        Pump(guest,70);
        guest.Publish(Frame(2,80));
        Pump(host,90);
        host.PublishVendoStock(sample);
        Pump(guest,100);
        var received = new List<VendoStock>();
        guest.VendoStockReceived += received.Add;
        Check(received.Count == 1 && received[0].Ports[0].Chip == chip,"VendO replay after listener startup");
        var empty = new VendoStock(station,1,Enumerable.Repeat(new Port(true),4).ToArray());
        var socket = (Socket)typeof(PoseSession).GetField("socket",BindingFlags.NonPublic | BindingFlags.Instance).GetValue(host);
        const uint room = 20 ^ 0x43414D50u;
        void Inject(VendoStock stock, uint sourceRoom, ulong sender)
        {
            PosePacket.WriteHeader(packet,session.ToByteArray(),sourceRoom,64,sender);
            socket.SendTo(packet,stock.Write(packet),SocketFlags.None,guest.LocalEndpoint);
        }
        Inject(empty,20,host.LocalId);
        Inject(empty,room,guest.LocalId);
        Inject(new VendoStock(station,1,new Port(false)),room,host.LocalId);
        host.PublishVendoStock(sample);
        Pump(guest,110);
        Check(received.Count == 1,"VendO wrong room, leader, changed port count and duplicate ignored");
        host.PublishVendoStock(empty);
        Inject(sample,room,host.LocalId);
        Inject(new VendoStock(station,1,sample.Ports.ToArray()),room,host.LocalId);
        Pump(guest,120);
        var late = new List<VendoStock>();
        guest.VendoStockReceived += late.Add;
        Check(received.Count == 2 && received[1].Revision == 1 && late.Single().Ports.All(p => p.Locked && p.Chip == 0),
            "VendO revision wrap and stale or conflicting stock cannot refill sockets");
        guest.VendoStockReceived -= received.Add;
        guest.VendoStockReceived -= late.Add;
        host.PullExit(130,handle:2);
        Pump(host,140);
        Pump(guest,150);
        Check(!guest.Playing && guest.StageNumber == 1,"VendO facility transition started");
        host.ConfirmLayout(98);
        guest.ConfirmLayout(98);
        guest.Pump(160);
        Pump(host,170);
        Pump(guest,180);
        guest.Publish(Frame(3,190));
        Pump(host,200);
        Check(host.Playing && guest.Playing && host.StageNumber == 1,"VendO second facility ready");
        var current = new List<VendoStock>();
        guest.VendoStockReceived += current.Add;
        Check(current.Count == 0,"new scene listener does not replay prior facility stock");
        // The first new snapshot deliberately reuses the previous station and
        // revision with a different port layout. Both peers must clear caches.
        var fresh = new VendoStock(station,1,new Port(false,chip,items:new[] { no69 }));
        Inject(new VendoStock(station,2,new Port(true)),room,host.LocalId);
        host.PublishVendoStock(fresh);
        Pump(guest,210);
        Check(current.Count == 1 && current[0].Revision == 1 && current[0].Ports.Count == 1 &&
            current[0].Ports[0].Items.SequenceEqual(new[] { no69 }),"fresh VendO stock rejects old room traffic");
        Console.WriteLine("PASS VendO stock bounds, ordered chips and apps, leader authority, replay, stale updates and facility change");
    }
}
