using System;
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
        Check(OrderCard.Unpack(guest.OrderBoard).Length == 0, "removed orders");
        Check(OrderCard.Unpack(board[..^1]) == null && OrderCard.Unpack(new byte[]{255,255}) == null,
            "invalid board rejected");
        Console.WriteLine("PASS host wrist orders, partial pages, stale packets, updates and removal");
    }
}
