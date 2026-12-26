using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void HazardTests()
    {
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(id, 1, bind);
        using var guest = new PoseSession(id, 1, bind, host.LocalEndpoint);
        using var other = new UdpClient(bind);
        var squad = new Squad();
        var member = squad.Join(guest.LocalId, 100);
        squad.Join(host.LocalId, 100);
        int accepted = 0, reports = 0;
        host.ApplyHazard = (player, revision) =>
        {
            reports++;
            if (player != guest.LocalId || member.Phase != Life.Standing || revision != member.State.Revision) return false;
            member.Damage(member.Maximum);
            accepted++;
            return true;
        };
        guest.ReportHazard(1);
        guest.Publish(Frame(1, 10));
        Thread.Sleep(20);
        host.Pump(10);
        Check(reports == 0 && guest.AwaitingHazard, "wait for initial health");
        byte[] packet = new byte[36];
        PosePacket.WriteHeader(packet, id.ToByteArray(), 1, 43, guest.LocalId);
        other.Send(packet, packet.Length, host.LocalEndpoint);
        Thread.Sleep(20);
        host.Pump(20);
        Check(reports == 0, "other socket cannot down guest");
        host.PublishHealth(guest.LocalId, member.State);
        member.Damage(10);
        squad.Tick(25);
        Thread.Sleep(20);
        guest.Pump(30);
        Thread.Sleep(20);
        host.Pump(40);
        Check(reports == 1 && accepted == 0, "stale health revision rejected");
        host.PublishHealth(guest.LocalId, member.State);
        Thread.Sleep(20);
        guest.Pump(140);
        guest.Pump(250);
        Thread.Sleep(20);
        host.Pump(260);
        squad.Tick(260);
        Check(accepted == 1 && reports == 3 && member.Phase == Life.Down, "retry once per life");
        host.PublishHealth(guest.LocalId, member.State);
        Thread.Sleep(20);
        guest.Pump(380);
        Check(!guest.AwaitingHazard && guest.LocalHealth?.Phase == Life.Down, "down snapshot clears retry");
        guest.ReportHazard(390);
        Check(!guest.AwaitingHazard, "no repeat while down");
        Console.WriteLine("PASS guest hazard identity, health revision, retry and acknowledgment");

        // In the Hub: nobody bleeds out, both down is no defeat, and who asks stands up with full health.
        var home = squad.Join(host.LocalId, 100);
        host.RespawnAsked = who => squad.Respawn(who);
        guest.AskRespawn(400);
        Thread.Sleep(20);
        host.Pump(410);
        Check(member.Phase == Life.Down, "a spawner outside the Hub");
        squad.Home = true;
        home.Damage(home.Maximum);
        for (long now = 500; now < 500 + Squad.BleedMs * 3; now += 500) squad.Tick(now);
        Check(home.Phase == Life.Down && member.Phase == Life.Down && !squad.Wiped, "down for good in the Hub");
        long later = 900; // The connection's own clock.
        guest.Publish(Frame(2, (uint)later));
        guest.AskRespawn(later);
        Thread.Sleep(20);
        host.Pump(later);
        squad.Tick(500 + Squad.BleedMs * 3);
        Check(member.Phase == Life.Standing && member.State.Health == member.Maximum && home.Phase == Life.Down, "respawn in the Hub");
        Check(squad.Respawn(host.LocalId) && !squad.Respawn(host.LocalId), "respawn once");
        Console.WriteLine("PASS downed players respawn in the Hub");
    }
}
