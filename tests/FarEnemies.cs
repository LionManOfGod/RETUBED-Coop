using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void FarEnemies()
    {
        var id = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(id, 1, bind);
        using var guest = new PoseSession(id, 1, bind, host.LocalEndpoint);
        guest.Publish(Frame(1, 1));
        Check(SpinWait.SpinUntil(() => { host.Pump(1); return host.Tracks.Count == 1; }, 1000), "far enemies setup");
        var actors = new[] { 5f, 50f, 100f }.Select((x, i) =>
        {
            var actor = new EnemySnapshot { Id = (ulong)i + 1, Body = 101 };
            Array.Fill(actor.Links, new TrackedPose(x, 1.6f, 0, 0, 0, 0, 1));
            return actor;
        }).ToList();
        var heard = new int[3];
        var last = new uint[3];
        for (uint tick = 1; tick <= 20; tick++)
        {
            foreach (var actor in actors) { actor.Sequence++; actor.Time = 1000 + 50 * tick; }
            host.PublishEnemies(actors);
            Thread.Sleep(5);
            guest.Pump(50 * tick);
            for (int i = 0; i < 3; i++)
                if (guest.Enemies.TryGetValue((ulong)i + 1, out var enemy) && enemy.Latest.Sequence != last[i]) { last[i] = enemy.Latest.Sequence; heard[i]++; }
        }
        Check(heard[0] == 20 && heard[1] == 10 && heard[2] == 5, "enemy rate by distance: " + string.Join(", ", heard));
        Console.WriteLine("PASS near enemies 20, far 10 and very far 5 times a second");
    }
}
