using System;
using System.Net;
using System.Text;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Request 60 uses the greeting stamp, action stamp, life revision,
        // generated flag and assignment reference. The NPC comes from the host.
        // Reply 61 echoes the request with bit 1 of the flags set for approval.
        internal Func<ulong,string,string,bool,PoseFrame,bool> GuestAssignment;
        internal Action<bool> AssignmentResult;
        private const int AssignmentHeader = 45, ConversationLifetime = 90000, AssignmentLifetime = 1500;
        private readonly byte[] assignmentPacket = new byte[AssignmentHeader + GreetingBytes];
        private int assignmentLength;
        private long conversationUntil, assignmentUntil, retryAssignment, nextAssignment;

        private void FinishAssignment(bool accepted)
        {
            if (assignmentUntil == 0) return;
            assignmentUntil = 0;
            AssignmentResult?.Invoke(accepted);
        }

        private void ClearConversation()
        {
            greetingUntil = conversationUntil = 0;
            FinishAssignment(false);
        }

        internal bool AcceptAssignment(string reference,bool generated,long now)
        {
            if (host == null || !GreetingsEnabled || greetingRoom != room || now >= conversationUntil ||
                now < nextAssignment || !localFrame.Head.IsValid || !ValidGreeting(reference) ||
                !CanInteract(LocalId)) return false;
            uint greeting = PosePacket.Read(greetingPacket,32), stamp = localFrame.TimeMilliseconds;
            int age = unchecked((int)(PacketTime(now)-stamp));
            if (age < 0 || age > GreetingLifetime || unchecked(stamp-greeting) >= ConversationLifetime) return false;
            try
            {
                if (GreetingText.GetByteCount(reference) > GreetingBytes) return false;
                assignmentLength = AssignmentHeader +
                    GreetingText.GetBytes(reference,0,reference.Length,assignmentPacket,AssignmentHeader);
            }
            catch (EncoderFallbackException) { return false; }
            PosePacket.WriteHeader(assignmentPacket,session,room,60,LocalId);
            PosePacket.Write(assignmentPacket,32,greeting);
            PosePacket.Write(assignmentPacket,36,stamp);
            PosePacket.Write(assignmentPacket,40,LocalHealth?.Revision ?? 0);
            assignmentPacket[44] = generated ? (byte)1 : (byte)0;
            conversationUntil = 0;
            nextAssignment = now+500;
            assignmentUntil = now+AssignmentLifetime;
            retryAssignment = now+100;
            Send(assignmentPacket,host,assignmentLength);
            return true;
        }

        private void RetryAssignment(long now)
        {
            if (assignmentUntil == 0) return;
            if (now >= assignmentUntil || !GreetingsEnabled || !CanInteract(LocalId))
            {
                FinishAssignment(false);
                return;
            }
            if (now < retryAssignment) return;
            Send(assignmentPacket,host,assignmentLength);
            retryAssignment = now+100;
        }

        // The header has already been checked against the room and sender.
        private static bool SameAssignment(byte[] request,byte[] reply,int length)
        {
            if (reply[44] > 3 || request[44] != (reply[44] & 1)) return false;
            for (int i=32;i<length;i++)
                if (i!=44 && request[i]!=reply[i]) return false;
            return true;
        }

        private bool ReceiveAssignment(IPEndPoint source,int length,long now)
        {
            if (!GreetingsEnabled || length <= AssignmentHeader || length > assignmentPacket.Length ||
                !PosePacket.ReadHeader(incoming,length,session,room,host == null ? (byte)60 : (byte)61,
                    length,out var id)) return false;
            if (host != null)
            {
                if (id != LocalId || now >= assignmentUntil || length != assignmentLength ||
                    !SameAssignment(assignmentPacket,incoming,length)) return false;
                FinishAssignment((incoming[44] & 2)!=0);
                return true;
            }

            uint greeting = PosePacket.Read(incoming,32), stamp = PosePacket.Read(incoming,36);
            if (incoming[44] > 1 || !routes.TryGetValue(id,out var endpoint) || !endpoint.Equals(source) ||
                !tracks.TryGetValue(id,out var track) || track.LastGreeting != greeting ||
                unchecked(stamp-greeting) >= ConversationLifetime) return false;
            var reply = track.AssignmentReply;
            if (reply != null)
            {
                if (now-track.AssignmentAt >= AssignmentLifetime || reply.Length != length ||
                    !SameAssignment(incoming,reply,length)) return false;
                Send(reply,source,length);
                return true;
            }
            // An earlier assignment packet may have overtaken the greeting or
            // the corresponding pose. Let a retry supply it in the correct order.
            int age = unchecked((int)(track.Latest.TimeMilliseconds-stamp));
            if (age < 0 || age >= AssignmentLifetime || now-track.ReceivedAt > GreetingLifetime ||
                now-track.GreetingAt >= ConversationLifetime) return false;
            string reference;
            try { reference = GreetingText.GetString(incoming,AssignmentHeader,length-AssignmentHeader); }
            catch (DecoderFallbackException) { return false; }
            if (!ValidGreeting(reference)) return false;

            string npc = track.GreetingNpc;
            track.GreetingNpc = null;
            reply = new byte[length];
            Buffer.BlockCopy(incoming,0,reply,0,length);
            reply[3] = 61;
            track.AssignmentReply = reply;
            bool eligible = npc != null && now-track.AssignmentAt >= 400 &&
                track.AllowsInput(stamp,PosePacket.Read(incoming,40)) && CanInteract(id);
            track.AssignmentAt = now;
            if (eligible && GuestAssignment?.Invoke(id,npc,reference,incoming[44]!=0,track.Latest)==true)
                reply[44] |= 2;
            Send(reply,source,length);
            return true;
        }
    }
}
