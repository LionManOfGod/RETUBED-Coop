using System;
using Footlong;
using Footlong.Content;
using UnityEngine;
using Event = Footlong.EventTracker.EventType;

namespace RetubedCoop
{
    internal sealed partial class OrderCreditTrial
    {
        private void VerifyVisits(Player player,RemoteTarget guest,Vector3 away,AreaDef destination)
        {
            var home = player.Head.position;
            var original = guest.OrderTrack;
            var history = new OrderCredit.VisitHistory();
            var filter = new EventFilter { objectType = EventFilter.ObjectType.Area,
                preposition = EventFilter.Preposition.In, areaDef = destination };
            uint serial = 0;
            void Sample(Vector3 point,uint time,bool eligible,bool transition,int expected,uint life = 0)
            {
                var pose = new TrackedPose(point.x,point.y,point.z,0,0,0,1);
                var track = guest.OrderTrack;
                if (!track.Accept(new PoseFrame(++serial,time,pose,pose,pose),time))
                    throw new InvalidOperationException("Invalid guest Visit test pose.");
                var area = history.Observe(track,time,life,eligible);
                if ((area != null) != transition || (area && area != AreaController.GetAreaDef(point)) ||
                    history.Observe(track,time,life,eligible))
                    throw new InvalidOperationException("Missing or repeated area transition at " + time);
                // Isolate the native test objective from the player's live orders.
                if (area) OrderCredit.TrackActor(Singleton<EventTracker>.I,guest,Event.Visit,player,
                    new object[] { area },handle);
                if (visits.progress != expected)
                    throw new InvalidOperationException($"Guest Visit progress {visits.progress} expected {expected} at {time}.");
            }
            visits.constraints.Add(filter);
            try
            {
                guest.OrderTrack = new RemoteTrack();
                Sample(home,10,true,false,0);
                Sample(away,40,true,true,1);
                Sample(away,70,true,false,1);
                Sample(home,100,true,true,1);
                Sample(away,130,false,false,1);
                Sample(away,160,true,false,1);
                Sample(home,190,true,true,1);
                Sample(away,500,true,false,1);
                Sample(home,530,true,true,1);
                Sample(away,560,true,false,1,1);
                Sample(home,590,true,true,1,1);
                guest.OrderTrack = new RemoteTrack();
                Sample(away,620,true,false,1,1);
                Sample(home,650,true,true,1,1);
                Sample(away,680,true,true,2,1);
                handle(Event.Visit,player,new object[] { destination });
                if (visits.progress != 2) throw new InvalidOperationException("Visit filter leaked to host.");
                Debug.Log("[Orders] PASS guest Visit area transitions, stale tracking and reconnect.");
            }
            finally
            {
                guest.OrderTrack = original;
                visits.constraints.Remove(filter);
                visits.progress = 0;
            }
        }
    }
}
