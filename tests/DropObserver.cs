using System;
using System.Net;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void DropObserver()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,12,bind) { CampaignEnabled=true };
        using var guest = new PoseSession(key,12,bind,host.LocalEndpoint) { CampaignEnabled=true };
        using var viewer = new PoseSession(key,12,bind,host.LocalEndpoint) { CampaignEnabled=true };
        void Pump(long now)
        {
            Thread.Sleep(15);
            host.Pump(now);
            Thread.Sleep(15);
            guest.Pump(now+1);
            viewer.Pump(now+1);
        }
        viewer.Publish(Frame(1,10));
        guest.Publish(Frame(1,10));
        Pump(20);
        host.StartCampaign(18,30);
        Pump(40);
        foreach (var peer in new[]{host,guest,viewer}) peer.ConfirmLayout(73);
        guest.Pump(50);
        viewer.Pump(50);
        Pump(60);
        Check(host.Playing && viewer.Playing && guest.Playing,"drop observer ready");
        viewer.Publish(Frame(2,70));
        Pump(80);
        var gear = new Appearance {Height=1.65f,Count=1};
        gear.Mounts[0] = new TrackedPose(.2f,-.5f,0,0,0,0,1);
        gear.Scale[0] = 1;
        gear.Items[0] = 78;
        var mag = new ExtractedItem(42,new[] {(12u,false)});
        guest.Publish(Frame(2,90));
        guest.PublishLook(gear,0);
        guest.PublishPersonal(gear,0,2,78,mag);
        Pump(100);
        host.DropWearable = (_,_,_,_,_) => false;
        int made = 0;
        host.SpawnPersonal = (_,_,_) => { made++; return true; };
        guest.RemoveWearable = _ => {};
        for (uint t=2000;t<=30000;t+=2000)
        {
            viewer.Publish(Frame(t,t));
            Pump(t);
        }
        var visible = viewer.Looks[guest.LocalId];
        Check(viewer.Parked(guest.LocalId) && visible.RemovedGear==0 && made==0,"observer sees original for grace period");
        Pump(30100);
        Pump(30600);
        Check(visible.RemovedGear==(1u<<Appearance.PhysicalSlots) && made==1,"observer clears one pocket on repeated drop notice");
        guest.Publish(Frame(3,30700));
        Pump(30700);
        guest.Publish(Frame(4,30800));
        gear.Items[0] = 79;
        guest.PublishLook(gear,0);
        Pump(30800);
        Check(!viewer.Parked(guest.LocalId) && visible.RemovedGear==0 && visible.Items[0]==79,
            "returning guest can fill the cleared pocket with another item");
        Pump(61000);
        Check(made==1,"old pocket snapshot does not apply to a new outfit");
        Console.WriteLine("PASS third peer sees personal gear release and replacement after reconnect");
    }
}
