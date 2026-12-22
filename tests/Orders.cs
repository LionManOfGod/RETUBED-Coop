using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void OrderTests()
    {
        var key = Guid.NewGuid();
        var local = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new UdpClient(local);
        using var guest = new PoseSession(key, 18, local, (IPEndPoint)host.Client.LocalEndPoint) { CampaignEnabled = true };
        var card = new OrderCard { Id = "quest", Title = "Repair <test>", Owner = "NPC", Reward = "30 XP",
            Description = new string('a', 1500), Procedural = true, Unlocked = true,
            Steps = new[] { new OrderCard.Step { Title = "Switch", Help = "Details", Current = 2, Target = 3, Counter = true } } };
        byte[] board = OrderCard.Pack(new[]{card});
        void Page(uint revision, int offset, byte[] data, UdpClient source)
        {
            int n = Math.Min(1156, data.Length - offset);
            var packet = new byte[44 + n];
            PosePacket.WriteHeader(packet, key.ToByteArray(), 18, 42, 10);
            PosePacket.Write(packet, 32, revision);
            PosePacket.Write(packet, 36, (uint)data.Length);
            PosePacket.Write(packet, 40, (uint)offset);
            Buffer.BlockCopy(data, offset, packet, 44, n);
            source.Send(packet, packet.Length, guest.LocalEndpoint);
        }
        using var other = new UdpClient(local);
        Page(10, 0, board, other);
        Page(1, 1156, board, host);
        Page(1, 1156, board, host);
        Thread.Sleep(20);
        guest.Pump(20);
        Check(guest.OrderBoard == null && guest.Rejected == 1, "host-only incomplete orders");
        Page(1, 0, board, host);
        Thread.Sleep(20);
        guest.Pump(40);
        var list = OrderCard.Unpack(guest.OrderBoard);
        Check(list.Length == 1 && list[0].Title == "Repair ＜test＞" && list[0].Steps[0].Current == 2 &&
            list[0].Steps[0].Target == 3 && list[0].Reward == "30 XP" && list[0].Procedural, "guest work order details");
        card.Steps[0].Current = 3;
        card.Steps[0].Completed = true;
        byte[] done = OrderCard.Pack(new[]{card});
        Page(2, 0, done, host);
        Page(1, 1156, board, host);
        Thread.Sleep(20);
        guest.Pump(60);
        Check(guest.OrderBoard.SequenceEqual(board), "incomplete update preserves prior list");
        Page(2, 1156, done, host);
        Thread.Sleep(20);
        guest.Pump(80);
        Check(OrderCard.Unpack(guest.OrderBoard)[0].Steps[0].Completed, "completed objective");
        Page(3, 0, OrderCard.Pack(Array.Empty<OrderCard>()), host);
        Thread.Sleep(20);
        guest.Pump(100);
        Check(OrderCard.Unpack(guest.OrderBoard,out var empty).Length == 0 && empty.Count==0,
            "removed orders clear prior offers");
        Check(OrderCard.Unpack(board[..^1]) == null && OrderCard.Unpack(new byte[]{255,255}) == null,
            "invalid board rejected");

        string limit = new string('商',64); // 192 UTF-8 bytes.
        var offers = new Dictionary<string,string> { [limit]=limit, ["NPC/Élodie"]="story/<start>" };
        for (int i=0;i<62;i++) offers.Add("npc-"+i,"story-"+i);
        var generated = new Dictionary<string,ProceduralOffer> {
            ["NPC/Élodie"]=new ProceduralOffer {
                Template=limit,Token="0123456789abcdef0123456789abcdef",Id=9999,
                Steps=Enumerable.Range(0,128).Select(i=>new ProceduralOffer.Step {
                    Count=i==127 ? int.MaxValue : i-1, Constraint=i==0 ? -1 : 65534, Reset=i==0 ? 65534 : -1
                }).ToArray()
            }
        };
        ProceduralOffer Offer(int id) => new ProceduralOffer {
            Template="t",Token=id.ToString("x32"),Id=id,
            Steps=new[] {new ProceduralOffer.Step {Count=1,Constraint=0,Reset=-1}}
        };
        for (int i=1;i<64;i++) generated.Add("npc-"+i,Offer(i));
        var snapshot = OrderCard.Pack(new[]{card},offers,generated);
        var reverse = offers.Reverse().ToDictionary(pair=>pair.Key,pair=>pair.Value);
        var reverseGenerated = generated.Reverse().ToDictionary(pair=>pair.Key,pair=>pair.Value);
        Check(snapshot.SequenceEqual(OrderCard.Pack(new[]{card},reverse,reverseGenerated)) && snapshot.Length>2312,
            "64 offers in stable ordinal order across multiple pages");
        var prior = guest.OrderBoard;
        for (int offset=(snapshot.Length-1)/1156*1156;offset>0;offset-=1156)
            Page(4,offset,snapshot,host);
        Thread.Sleep(20);
        guest.Pump(120);
        Check(guest.OrderBoard==prior,"no partial story list before the first page");
        Page(4,0,snapshot,host);
        Thread.Sleep(20);
        guest.Pump(140);
        var cards = OrderCard.Unpack(guest.OrderBoard,out var received,out var tasks);
        Check(cards.Length==1 && cards[0].Steps[0].Completed && received.Count==64 &&
            offers.All(pair=>received[pair.Key]==pair.Value) && OrderCard.Unpack(guest.OrderBoard).Length==1,
            "paged story references remain exact alongside display text");
        Check(tasks.Count==64 && generated.All(pair=>tasks[pair.Key].Token==pair.Value.Token &&
            tasks[pair.Key].Template==pair.Value.Template && tasks[pair.Key].Id==pair.Value.Id &&
            tasks[pair.Key].Steps.SequenceEqual(pair.Value.Steps)) &&
            OrderCard.Unpack(guest.OrderBoard,out var legacy).Length==1 && legacy.Count==64,
            "paged procedural offers preserve all steps, group sentinels and assignment IDs");

        var none = Array.Empty<OrderCard>();
        offers.Add("extra","story");
        Check(OrderCard.Pack(none,offers)==null,"65 offers rejected");
        foreach (string bad in new[] {"","bad\0id","bad\nid",limit+"x","\ud800"})
            Check(OrderCard.Pack(none,new Dictionary<string,string> { [bad]="story" })==null &&
                OrderCard.Pack(none,new Dictionary<string,string> { ["npc"]=bad })==null,
                "invalid offer references rejected on send");
        void Reject(byte[] bytes)
        {
            Check(OrderCard.Unpack(bytes,out var invalid,out var invalidTasks)==null &&
                invalid==null && invalidTasks==null,"malformed offer rejects the entire board");
        }
        Reject(snapshot[..^1]);
        Reject(snapshot.Append((byte)0).ToArray());
        Reject(new byte[] {0,0,65,0});
        Reject(new byte[] {0,0,2,0,1,65,1,66,1,65,1,67}); // duplicate NPC
        Reject(new byte[] {0,0,1,0,0,1,65});
        Reject(new byte[] {0,0,1,0,1,65,1,10});
        Reject(new byte[] {0,0,1,0,1,0xff,1,65});
        Reject(new byte[] {0,0,1,0,1,65,1,0xc3});
        Reject(new byte[] {0,0,1,0,1,65,193}.Concat(Enumerable.Repeat((byte)66,193)).ToArray());

        generated.Add("overflow",Offer(65));
        Check(OrderCard.Pack(none,null,generated)==null,"65 procedural offers rejected");
        var one = new Dictionary<string,ProceduralOffer> { ["a"]=Offer(1) };
        var single = OrderCard.Pack(none,null,one);
        foreach (Action<ProceduralOffer> change in new Action<ProceduralOffer>[] {
            o=>o.Template="",o=>o.Template=limit+"x",o=>o.Template="bad\tid",
            o=>o.Token=null,o=>o.Token=new string('0',32),o=>o.Token=new string('A',32),
            o=>o.Token=new string('x',32),o=>o.Token=Guid.NewGuid().ToString(),
            o=>o.Id=0,o=>o.Id=10000,o=>o.Steps=null,o=>o.Steps=Array.Empty<ProceduralOffer.Step>(),
            o=>o.Steps=new ProceduralOffer.Step[129],o=>o.Steps[0].Count=-2,
            o=>o.Steps[0].Constraint=-2,o=>o.Steps[0].Constraint=65535,
            o=>o.Steps[0].Reset=-2,o=>o.Steps[0].Reset=65535 })
        {
            one["a"]=Offer(1);
            change(one["a"]);
            Check(OrderCard.Pack(none,null,one)==null,"invalid procedural offer refused on send");
        }
        one["a"]=Offer(1);
        one.Add("b",Offer(1));
        Check(OrderCard.Pack(none,null,one)==null,"reused procedural token refused on send");
        Check(OrderCard.Pack(none,null,new Dictionary<string,ProceduralOffer> { ["bad\nid"]=Offer(2) })==null,
            "procedural NPC must be a valid reference");
        // Empty cards and stories, one single-byte NPC and template, one step.
        // Mutate a known good packet so malformed tests do not depend on Pack accepting bad data.
        for (int length=0;length<single.Length;length++) Reject(single[..length]);
        void Corrupt(int offset,byte value)
        {
            var copy = single.ToArray();
            copy[offset]=value;
            Reject(copy);
        }
        Corrupt(4,65);  // offer count
        Corrupt(7,10);  // NPC control character
        Corrupt(9,255); // invalid UTF-8 template
        Corrupt(11,(byte)'A');
        Corrupt(42,(byte)'0'); // empty GUID
        Corrupt(43,0); Corrupt(44,40); // zero and oversized ID
        Corrupt(45,0); Corrupt(45,129); // step count
        Corrupt(49,128); // signed count below -1
        var twice = single.Concat(single.Skip(6)).ToArray();
        twice[4]=2;
        twice[single.Length+1]=(byte)'b';
        Reject(twice); // different NPC, same token
        twice[single.Length+1]=(byte)'a';
        twice[single.Length+36]=(byte)'2';
        Reject(twice); // same NPC, different token
        Console.WriteLine("PASS procedural offer ordering, paged steps, token uniqueness and malformed records");
        Console.WriteLine("PASS paged story offers, deterministic references, strict UTF-8 and atomic rejection");
        Console.WriteLine("PASS host wrist orders, partial pages, stale packets, updates and removal");
    }
}
