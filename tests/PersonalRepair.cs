using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void PersonalRepair()
    {
        var originals = new[] {
            new ExtractedItem(-41,new[] {(21u,false),(22u,true)},new ExtractedItem.Weapon {
                Chamber=23, Magazine=24, MagazineSeed=-42,
                Mounts=new[] {new ExtractedItem.Mount { Item=25,Seed=-43,Flipped=true }}
            }),
            new ExtractedItem(51,new[] {(31u,true),(32u,false),(33u,false)}),
            new ExtractedItem(-61)
        };
        var socket = typeof(PoseSession).GetField("socket",BindingFlags.Instance | BindingFlags.NonPublic);
        void Pump(PoseSession peer,long now) { Thread.Sleep(15); peer.Pump(now); }

        void Trial(int lost,bool repairFirst,bool stale=false)
        {
            var items = originals.ToArray();
            uint[] tokens = { 1024, 317, 903 };
            string label = $"lost={lost} early={repairFirst} stale={stale}";
            var key = Guid.NewGuid();
            var bind = new IPEndPoint(IPAddress.Loopback,0);
            using var host = new PoseSession(key,12,bind) { CampaignEnabled=true };
            using var guest = new PoseSession(key,12,bind,host.LocalEndpoint) { CampaignEnabled=true };
            guest.Publish(Frame(1,10));
            Pump(host,20);
            host.StartCampaign(18,30);
            Pump(guest,40);
            host.ConfirmLayout(73);
            guest.ConfirmLayout(73);
            guest.Pump(50);
            Pump(host,60);
            Pump(guest,70);
            guest.Publish(Frame(2,80));
            var gear = new Appearance { Height=1.7f, Count=3 };
            for (int i=0;i<3;i++)
            {
                gear.Items[i]=(uint)(71+i);
                gear.Mounts[i]=new TrackedPose(.1f,-.5f,0,0,0,0,1);
                gear.Scale[i]=1;
            }
            guest.PublishLook(gear,0);
            Pump(host,90);
            Check(host.Looks[guest.LocalId].Sequence[0]==1,"repair fixture outfit");
            var receiver = (Socket)socket.GetValue(host);
            var sender = (Socket)socket.GetValue(guest);
            void Replay(byte[] packet) => sender.SendTo(packet,host.LocalEndpoint);
            byte[][] Capture()
            {
                for (int i=0;i<3;i++)
                    guest.PublishPersonal(gear,i,tokens[i],gear.Items[i],items[i]);
                guest.PublishPersonalRepair(gear);
                var records = new byte[4][];
                for (int i=0;i<4;i++)
                {
                    Check(receiver.Poll(1000000,SelectMode.SelectRead),"missing personal or repair packet "+label);
                    var bytes = new byte[2048];
                    int length = receiver.Receive(bytes);
                    Array.Resize(ref bytes,length);
                    Check(length>=44 && (bytes[3]==51 || bytes[3]==57),"unexpected personal packet");
                    int slot = bytes[3]==57 ? 3 : (int)PosePacket.Read(bytes,40);
                    Check(slot>=0 && slot<4 && records[slot]==null,"one packet per slot and one repair");
                    records[slot]=bytes;
                }
                Check(records[3].Length==records[0].Length && records[3].Length<=ExtractedItem.Maximum,
                    "one repair datagram bounded by the longest record");
                Check(records[0].Length>records[1].Length && records[1].Length>records[2].Length,
                    "unequal weapon, magazine and simple loot lengths");
                return records;
            }
            var packets = Capture();
            var parity = packets[3];
            if (stale)
            {
                // Same pose clock, same item definitions, but a different gun.
                // Only the old parity arrives with the newer outfit's survivors.
                items[0]=new ExtractedItem(-101,null,new ExtractedItem.Weapon {
                    Chamber=23, Mounts=new[] {new ExtractedItem.Mount { Item=25,Seed=-102 }}
                });
                tokens[0]=110;
                guest.PublishLook(gear,0);
                Pump(host,120);
                Check(host.Looks[guest.LocalId].Sequence[0]==2,"replacement outfit reached host");
                packets=Capture();
            }
            if (repairFirst) { Replay(parity); Pump(host,140); }
            for (int i=2;i>=0;i--) if ((lost & (1<<i))==0) Replay(packets[i]);
            Pump(host,160);
            if (!repairFirst) { Replay(parity); Pump(host,180); }
            Replay(parity);
            Pump(host,200);

            bool recoverable = !stale && (lost & (lost-1))==0;
            int expected = recoverable ? 7 : 7 & ~lost;
            int dropped = 0;
            var pending = new HashSet<uint>();
            for (int i=0;i<3;i++) if ((expected & (1<<i))!=0) pending.Add(tokens[i]);
            host.DropWearable = (_,_,_,_,_) => false;
            host.SpawnPersonal = (content,item,_) =>
            {
                int index = Array.IndexOf(gear.Items,content);
                Check(index>=0 && index<3 && (dropped & (1<<index))==0,"unique drops "+label);
                var source = items[index];
                Check(item.Seed==source.Seed && (item.Rounds==null ? source.Rounds==null :
                    source.Rounds!=null && item.Rounds.SequenceEqual(source.Rounds)),"exact seed and rounds "+label);
                Check(index==0 ? item.Gun?.Chamber==23 && item.Gun.Magazine==24 && item.Gun.MagazineSeed==-42 &&
                    item.Gun.Mounts.SequenceEqual(source.Gun.Mounts) : item.Gun==null,
                    "weapon and attachments "+label);
                dropped |= 1<<index;
                return true;
            };
            guest.RemoveWearable = token => Check(pending.Remove(token),"exact transfer token once "+label);
            long deadline = 90 + PoseSession.EquipmentGraceMs;
            host.Pump(deadline-1);
            Check(host.Parked(guest.LocalId) && dropped==0,"no early drop "+label);
            host.Pump(deadline);
            Check(dropped==expected && host.Looks[guest.LocalId].RemovedGear==((uint)expected<<Appearance.PhysicalSlots),
                "confirmed drops at deadline "+label);
            host.Pump(deadline+500);
            guest.Publish(Frame(3,(uint)deadline+600));
            Pump(host,deadline+610);
            Pump(guest,deadline+620);
            Check(pending.Count==0,"receipt covers exactly the transferred items "+label);
        }

        Trial(1,true);
        Trial(2,false);
        Trial(4,true);
        Trial(3,false);
        Trial(0,false);
        // 76 header + 6 mounts + 200 rounds = 1196 bytes. Exercise the high
        // length byte, largest token and zero padding of shorter records.
        originals[0] = new ExtractedItem(-41,Enumerable.Range(1,200).Select(i => ((uint)i,i%2==0)).ToArray(),
            new ExtractedItem.Weapon {
                Chamber=23, Magazine=24, MagazineSeed=-42,
                Mounts=Enumerable.Range(1,6).Select(i => new ExtractedItem.Mount {
                    Item=(uint)(25+i),Seed=-43-i,Flipped=i%2==0,Socket=(byte)i
                }).ToArray()
            });
        Trial(1,false);
        Trial(4,true);
        Trial(1,false,true);
        Console.WriteLine("PASS single lost personal item repair, exact drop receipts, double loss and stale parity");
    }
}
