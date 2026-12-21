using System;
using System.Net;
using System.Text;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Type 59 carries an NPC reference only. The host resolves the NPC,
        // checks reach against its tracked pose and decides task progression.
        internal Func<ulong,string,PoseFrame,bool> GuestGreeting;
        private const int GreetingHeader = 40, GreetingBytes = 192, GreetingLifetime = 350;
        private static readonly Encoding GreetingText = new UTF8Encoding(false,true);
        private readonly byte[] greetingPacket = new byte[GreetingHeader + GreetingBytes];
        private int greetingLength;
        private uint greetingRoom;
        private long greetingUntil, nextGreeting, retryGreeting;

        private bool GreetingsEnabled => CampaignEnabled && !Sandbox && !Returning && !HubClosed &&
            !TravelFailed && (!CampaignSeed.HasValue || Playing);

        private static bool ValidGreeting(string identity)
        {
            if (string.IsNullOrWhiteSpace(identity) || identity.Length > GreetingBytes) return false;
            foreach (char c in identity) if (char.IsControl(c)) return false;
            return true;
        }

        internal bool Greet(string identity,long now)
        {
            if (host == null || !GreetingsEnabled || !localFrame.Head.IsValid ||
                (greetingRoom == room && now < nextGreeting) || !ValidGreeting(identity) ||
                !CanInteract(LocalId)) return false;
            uint stamp = localFrame.TimeMilliseconds;
            int age = unchecked((int)(PacketTime(now)-stamp));
            if (age < 0 || age > GreetingLifetime) return false;
            try
            {
                if (GreetingText.GetByteCount(identity) > GreetingBytes) return false;
                greetingLength = GreetingHeader +
                    GreetingText.GetBytes(identity,0,identity.Length,greetingPacket,GreetingHeader);
            }
            catch (EncoderFallbackException) { return false; }
            ClearConversation();
            conversationUntil = now+ConversationLifetime;
            PosePacket.WriteHeader(greetingPacket,session,room,59,LocalId);
            PosePacket.Write(greetingPacket,32,stamp);
            PosePacket.Write(greetingPacket,36,LocalHealth?.Revision ?? 0);
            greetingRoom = room;
            nextGreeting = now+500;
            greetingUntil = now+GreetingLifetime;
            retryGreeting = now+90;
            Send(greetingPacket,host,greetingLength);
            return true;
        }

        private void RetryGreeting(long now)
        {
            if (now >= greetingUntil) return;
            if (room != greetingRoom || !GreetingsEnabled || !CanInteract(LocalId))
            {
                greetingUntil = 0;
                return;
            }
            if (now < retryGreeting) return;
            Send(greetingPacket,host,greetingLength);
            retryGreeting = now+90;
        }

        private bool ReceiveGreeting(IPEndPoint source,int length,long now)
        {
            if (host != null || !GreetingsEnabled || length <= GreetingHeader || length > greetingPacket.Length ||
                !PosePacket.ReadHeader(incoming,length,session,room,59,length,out var id) ||
                !routes.TryGetValue(id,out var endpoint) || !endpoint.Equals(source) ||
                !tracks.TryGetValue(id,out var track) || now-track.ReceivedAt > GreetingLifetime ||
                (profiles.Count != 0 && !profiles.ContainsKey(id))) return false;

            uint stamp = PosePacket.Read(incoming,32);
            int age = unchecked((int)(track.Latest.TimeMilliseconds-stamp));
            // Wait for the corresponding pose if a request overtakes it.
            if (age < 0 || age > GreetingLifetime ||
                (track.LastGreeting.HasValue && unchecked((int)(stamp-track.LastGreeting.Value)) <= 0)) return false;
            string identity;
            try { identity = GreetingText.GetString(incoming,GreetingHeader,length-GreetingHeader); }
            catch (DecoderFallbackException) { return false; }
            if (!ValidGreeting(identity)) return false;
            // Consume even a denied action so a retry cannot bypass a cooldown,
            // cross a revive, or turn an earlier failed proximity check into a grant.
            track.LastGreeting = stamp;
            track.ClearGreeting();
            if (now-track.GreetingAt < 400 || !track.AllowsInput(stamp,PosePacket.Read(incoming,36)) ||
                !CanInteract(id) || GuestGreeting == null) return false;
            track.GreetingAt = now;
            if (!GuestGreeting(id,identity,track.Latest)) return false;
            track.GreetingNpc = identity;
            return true;
        }
    }
}
