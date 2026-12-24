using System;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void FallenBodies()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,1,bind);
        using var patient = new PoseSession(key,1,bind,host.LocalEndpoint);
        using var helper = new PoseSession(key,1,bind,host.LocalEndpoint);
        using var observer = new PoseSession(key,1,bind,host.LocalEndpoint);
        var clients = new[] {patient,helper,observer};
        void Pump(int tick)
        {
            Thread.Sleep(12);
            host.Pump(tick);
            Thread.Sleep(12);
            foreach (var client in clients) client.Pump(tick);
        }
        for (uint i=1; i<=4; i++)
        {
            foreach (var client in clients) client.Publish(Frame(i,i*40));
            Pump((int)i*40);
        }
        var id = patient.LocalId;
        var links = new TrackedPose[4];
        for (int i=0; i<4; i++) links[i] = new TrackedPose(.4f*i,.15f,1,0,0,0,1);
        host.PublishHealth(id,new HealthSnapshot(1,0,Life.Down,60000));
        host.PublishBody(id,links);
        Pump(200);
        Check(patient.Bodies[id].Links[3].X == links[3].X && helper.Bodies[id].Links[3].X == links[3].X &&
            observer.Bodies[id].Links[2].X == links[2].X,"both other guests receive host physics");
        var pose = Frame(5,240).GrabBody(id,Side.Right);
        helper.Publish(pose);
        Pump(240);
        Check(host.Tracks[helper.LocalId].Latest.Patient == id &&
            observer.Tracks[helper.LocalId].Latest.RescueHand == Side.Right,"rescue relayed with selected hand");
        links[3] = new TrackedPose(8,.15f,1,0,0,0,1);
        host.PublishBody(id,links);
        Pump(280);
        Check(helper.Bodies[id].Links[3].X < 2,"bad body update ignored");
        host.PublishHealth(id,new HealthSnapshot(2,1));
        links[3] = new TrackedPose(1.2f,.15f,1,0,0,0,1);
        host.PublishBody(id,links);
        Pump(320);
        Check(!helper.Bodies.ContainsKey(id) && !observer.Bodies.ContainsKey(id) &&
            patient.LocalHealth?.Health == 1,"late fall cannot replace standing avatar");
        Console.WriteLine("PASS four-player fallen body, grab and revive relay");
    }
}
