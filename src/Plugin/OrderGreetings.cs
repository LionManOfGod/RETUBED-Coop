using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Event = Footlong.EventTracker.EventType;
using Object = UnityEngine.Object;
using Conversation = Footlong.SosigNPCConversationRuntime;

namespace RetubedCoop
{
    // The host resolves its own NPC for discovery and assignment requests.
    internal sealed partial class OrderGreetings : IDisposable
    {
        // The game keeps a list of its own. Searching the level for them took 40 ms of a raid, every second.
        private static readonly AccessTools.FieldRef<List<Conversation>> all =
            AccessTools.StaticFieldRefAccess<List<Conversation>>(AccessTools.Field(typeof(Conversation),"all"));
        private static Conversation[] Everyone() => all().Where(c => c).ToArray();

        private static readonly AccessTools.FieldRef<Conversation,float> Radius =
            AccessTools.FieldRefAccess<Conversation,float>("interactRadius");
        private readonly PoseSession session;
        private readonly System.Diagnostics.Stopwatch clock;
        private readonly Dictionary<ulong,RemoteTarget> targets;
        private readonly EventTracker tracker;
        private readonly bool trial;
        private Conversation selected;
        private long began, boardReady;
        private bool sent;
        private int observed;
        internal bool Ready => !trial || (observed == 1 && (!assignmentTrial || created));

        internal OrderGreetings(PoseSession session,System.Diagnostics.Stopwatch clock,
            Dictionary<ulong,RemoteTarget> targets,bool trial)
        {
            this.session = session;
            this.clock = clock;
            this.targets = targets;
            this.trial = trial;
            tracker = Singleton<EventTracker>.I;
            BindAssignments();
            if (session.HostEndpoint == null) session.GuestGreeting = Receive;
            if (session.HostEndpoint != null || trial) tracker.OnEventTracked.AddListener(Observe);
        }

        private static bool Available(Conversation c) => c && c.isActiveAndEnabled && c.canInteract &&
            c.npc && c.npc.Alive && c.npc.Sosig.body.FullyInControl && c.npc.Sosig.body.HeadLink &&
            !string.IsNullOrEmpty(c.npc.identity.RefId);

        private void Observe(Event kind,object source,object[] data)
        {
            if (kind != Event.FindSosig || !(source is Conversation c) || !Available(c) ||
                data?.Length != 1 || !(data[0] is ExternalReference<NPCIdentity> identity) ||
                identity.RefId != c.npc.identity.RefId) return;
            if (session.HostEndpoint != null)
            {
                contact = session.Greet(identity.RefId,clock.ElapsedMilliseconds) ? c : null;
                if (contact && trial)
                    Debug.Log($"[Orders] Guest greeted {identity.RefId}");
                return;
            }
            var actor = OrderCredit.Actor(kind,data);
            if (actor == null) return;
            if (++observed != 1) throw new InvalidOperationException("Repeated guest NPC discovery.");
            using var check = new OrderCreditTrial();
            check.VerifyGreeting(c,identity,data);
            Debug.Log($"[Orders] PASS guest discovery objective {identity.RefId}");
        }

        private static bool Near(Conversation c,TrackedPose head)
        {
            var point = new Vector3(head.X,head.Y,head.Z);
            var forward = new Quaternion(head.Qx,head.Qy,head.Qz,head.Qw) * Vector3.forward;
            var target = c.npc.Sosig.body.HeadLink.transform.position;
            float range = Radius(c)+.5f;
            return (target-point).sqrMagnitude <= range*range && GestureRecognition.Facing(point,forward,target) &&
                !Singleton<AIManager>.I.EnvironmentLineCast(point,target);
        }

        private bool Receive(ulong id,string identity,PoseFrame frame)
        {
            if (!targets.TryGetValue(id,out var actor) || !actor.Active || !tracker) return false;
            foreach (var c in Everyone())
            {
                if (!Available(c) || c.npc.identity.RefId != identity || !Near(c,frame.Head)) continue;
                contacts[id] = c;
                OrderCredit.TrackGuest(id,Event.FindSosig,c,c.npc.identity);
                return true;
            }
            return false;
        }

        // Desktop pair only. Supply the pose normally produced by a headset,
        // then enter the stock interaction routine at the end of its wave check.
        internal PoseFrame TrialPose(PoseFrame frame,long now)
        {
            if (!trial || session.HostEndpoint == null || (sent && now-began>1200 && (!assignmentTrial || displayed))) return frame;
            // Wait through the first host wrist refresh and Hub UI setup.
            // While loading, either Unity process can stall beyond the retry window.
            if (assignmentTrial && !selected)
            {
                if (session.OrderBoard == null) return frame;
                if (boardReady == 0) boardReady = now;
                if (now-boardReady < 3000) return frame;
            }
            if (!selected)
            {
                selected = Object.FindObjectsByType<Conversation>(FindObjectsSortMode.None)
                    .Where(c => Available(c) && (!assignmentTrial || (storyTrial ?
                        c.npc.identity.GetAsset().Name == "Fore Meat" && Offers(c) && NextStory(c) != null :
                        generatedOffers.ContainsKey(c.npc.identity.RefId))))
                    .OrderBy(c => c.npc.identity.RefId,StringComparer.Ordinal).FirstOrDefault();
                if (!selected)
                {
                    if (began == 0) began = now;
                    if (now-began > 8000) throw new InvalidOperationException("No available NPC for the conversation trial.");
                    return frame;
                }
                began = now;
            }
            var target = selected.npc.Sosig.body.HeadLink.transform.position;
            var point = target + Vector3.forward * 1.1f;
            var head = new TrackedPose(point.x,point.y,point.z,0,1,0,0);
            if (!sent && now-began >= 300)
            {
                sent = true;
                AccessTools.Method(typeof(Conversation),"StartInteracting").Invoke(selected,null);
                AccessTools.Method(typeof(Conversation),"EndInteraction").Invoke(selected,new object[] {false});
            }
            if (assignmentTrial && sent)
            {
                TrialAssignment(now);
                if (!displayed && now-began>8000) throw new InvalidOperationException("Guest assignment did not reach the shared wrist list.");
            }
            return new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,head,head);
        }

        public void Dispose()
        {
            if (tracker) tracker.OnEventTracked.RemoveListener(Observe);
            session.GuestGreeting = null;
            session.GuestAssignment = null;
            session.AssignmentResult = null;
            if (guestRelay == this) guestRelay = null;
            if (room == this) room = null;
            hooks?.UnpatchSelf();
            Decision(false);
        }
    }
}
