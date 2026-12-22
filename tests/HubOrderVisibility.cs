using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void HubOrderVisibility()
    {
        var none = Array.Empty<OrderCard>();
        var stories = Enumerable.Range(1,64).ToDictionary(i=>"npc"+i,i=>"story"+i);
        var generated = new Dictionary<string,ProceduralOffer> {
            ["npc1"] = new ProceduralOffer {
                Id=1, Template="template", Token=Guid.NewGuid().ToString("N"),
                Steps=new[] {new ProceduralOffer.Step {Count=1,Constraint=-1,Reset=-1}}
            }
        };
        foreach (bool? visible in new bool?[] { null,false,true })
        {
            var simple = OrderCard.Pack(none,cannedMeatVisible:visible);
            byte flag = visible == true ? (byte)128 : visible == false ? (byte)64 : (byte)0;
            Check(simple.SequenceEqual(new byte[] {0,0,0,flag,0,0}),"visibility in story count with no offers");
            foreach (int level in new[] {0,1,2})
            {
                var board = OrderCard.Pack(none,level > 0 ? stories : null,level > 1 ? generated : null,visible);
                var result = OrderCard.Unpack(board,out var offers,out var tasks,out var decoded);
                Check(result.Length == 0 && decoded == visible && offers.Count == (level > 0 ? 64 : 0) &&
                    tasks.Count == (level > 1 ? 1 : 0),"visibility survives each offer fallback");
            }
        }
        void Reject(byte[] board)
        {
            Check(OrderCard.Unpack(board,out var offers,out var tasks,out var visible,out var shops)==null && shops == null &&
                visible == null && offers == null && tasks == null,"invalid board cannot leak NPC visibility");
        }
        Reject(new byte[] {0,0,0,192,0,0}); // both visibility bits
        for (uint mask=0; mask<=30; mask+=2)
        {
            foreach (bool? visible in new bool?[] { null,false,true })
            {
                var packed = OrderCard.Pack(none,stories,generated,visible,mask);
                Check(OrderCard.Unpack(packed,out var list,out var jobs,out var npc,out var active)?.Length == 0 &&
                    list.Count == 64 && jobs.Count == 1 && npc == visible && active == mask,
                    "independent Hub shops preserve offers and Canned visibility");
                Reject(packed[..^1]);
            }
            if (mask != 0) Reject(new byte[] {0,0,0,(byte)mask,0,0});
        }
        foreach (uint invalidMask in new uint[] {1,31,32,uint.MaxValue})
            Check(OrderCard.Pack(none,shopMask:invalidMask) == null,"invalid shop bits");
        foreach (int bit in new[] {7,13})
        {
            int invalid = 0x8000 | (1 << bit);
            Reject(new byte[] {0,0,(byte)invalid,(byte)(invalid >> 8),0,0});
        }
        var full = OrderCard.Pack(none,stories,generated,true);
        Reject(full[..^1]);
        Reject(full.Append((byte)0).ToArray());

        // Only visibility changes. The header is on page two of this board.
        var cards = new[] {new OrderCard { Description=new string('x',1500), Steps=Array.Empty<OrderCard.Step>() }};
        var hidden = OrderCard.Pack(cards,cannedMeatVisible:false);
        var shown = OrderCard.Pack(cards,cannedMeatVisible:true);
        var key = Guid.NewGuid();
        var local = new IPEndPoint(IPAddress.Loopback,0);
        void PumpUntil(PoseSession receiver,long now,Func<bool> received,string reason)
        {
            Check(SpinWait.SpinUntil(() =>
            {
                receiver.Pump(now);
                return received();
            },1000),reason);
        }
        using (var leader = new PoseSession(key,18,local) { CampaignEnabled=true })
        using (var peer = new PoseSession(key,18,local,leader.LocalEndpoint) { CampaignEnabled=true })
        {
            peer.Publish(Frame(1,10));
            PumpUntil(leader,20,()=>leader.Tracks.ContainsKey(peer.LocalId),"guest attached before order broadcast");
            leader.PublishOrders(hidden);
            PumpUntil(peer,40,()=>peer.OrderBoard != null,"initial host board received");
            Check(OrderCard.Unpack(peer.OrderBoard,out _,out _,out var first)?.Length == 1 &&
                first == false,"host can hide the NPC without an offer");
            peer.PublishOrders(shown);
            Check(peer.OrderBoard.SequenceEqual(hidden),"guest cannot override the host visibility");
            var prior = peer.OrderBoard;
            leader.PublishOrders(shown);
            PumpUntil(peer,60,()=>peer.OrderBoard != prior,"updated host board received");
            Check(OrderCard.Unpack(peer.OrderBoard,out _,out _,out var second)?.Length == 1 &&
                second == true,"visibility alone updates the published board revision");
            leader.StartCampaign(11,80);
            PumpUntil(peer,100,()=>peer.CampaignSeed == 11,"campaign departure received");
            Check(leader.OrderBoard == null && peer.OrderBoard == null,"Hub visibility cleared on departure");
        }

        // Send individual pages to exercise incomplete, stale and incompatible revisions.
        using var host = new UdpClient(local);
        using var guest = new PoseSession(key,18,local,(IPEndPoint)host.Client.LocalEndPoint) { CampaignEnabled=true };
        void Page(uint revision,int offset,byte[] board,bool previousVersion=false)
        {
            int count = Math.Min(1156,board.Length-offset);
            var packet = new byte[44+count];
            PosePacket.WriteHeader(packet,key.ToByteArray(),18,42,10);
            if (previousVersion) packet[2] = (byte)(PosePacket.Version-1);
            PosePacket.Write(packet,32,revision);
            PosePacket.Write(packet,36,(uint)board.Length);
            PosePacket.Write(packet,40,(uint)offset);
            Buffer.BlockCopy(board,offset,packet,44,count);
            host.Send(packet,packet.Length,guest.LocalEndpoint);
        }
        void Receive(long now,int accepted,int rejected)
        {
            long beforeAccepted = guest.Accepted, beforeRejected = guest.Rejected;
            long total = beforeAccepted + beforeRejected + accepted + rejected;
            PumpUntil(guest,now,()=>guest.Accepted + guest.Rejected >= total,"all order datagrams processed");
            Check(guest.Accepted - beforeAccepted == accepted && guest.Rejected - beforeRejected == rejected,
                "unexpected order page acceptance or rejection");
        }
        void Expect(bool? expected)
        {
            Check(OrderCard.Unpack(guest.OrderBoard,out _,out _,out var actual)?.Length == 1 &&
                actual == expected,"guest uses visibility from the latest complete host revision");
        }
        Page(9,0,shown,true);
        Page(9,1156,shown,true);
        Receive(10,0,2);
        Check(guest.OrderBoard == null,"previous protocol cannot publish visibility");
        Page(1,0,hidden);
        Page(1,1156,hidden);
        Receive(20,2,0);
        Expect(false);
        Page(2,1156,shown);
        Receive(30,1,0);
        Expect(false);
        Page(1,0,hidden);
        Receive(40,0,1);
        Expect(false);
        Page(2,0,shown);
        Receive(60,1,0);
        Expect(true);
        Page(1,1156,hidden);
        Receive(80,0,1);
        Expect(true);
        var unspecified = OrderCard.Pack(cards);
        Page(3,0,unspecified);
        Page(3,1156,unspecified);
        Receive(100,2,0);
        Expect(null);
        Console.WriteLine("PASS host Hub NPC visibility, offer fallbacks and atomic order board updates");
    }
}
