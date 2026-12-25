using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;

namespace RetubedCoop
{
    // Players prove their friend code to each other. The one who wants to know sends a fresh number, and the
    // other signs it together with both player IDs and the room. The host passes these on between guests.
    public sealed partial class PoseSession
    {
        private const byte FriendPacket = 95;
        private const int FriendHeader = 52, NonceSize = 16, QuestionSize = FriendHeader+NonceSize,
            ProofSize = QuestionSize+2*FriendIdentity.KeySize;

        private sealed class Proof
        {
            internal byte[] Nonce;
            internal string Code;
            internal int Asked;
            internal long Next, Answered;
            internal Task<string> Check;
            internal Task<byte[]> Answer;
        }

        private readonly Dictionary<ulong,Proof> proofs = new Dictionary<ulong,Proof>();
        // Null while the key is still being read. Nobody can check this player until then.
        internal FriendIdentity Identity { get; set; }

        // Guest: known once the host has sent its levels or a question.
        internal ulong HostId { get; private set; }

        // The friend code this player proved, or null.
        internal string CodeOf(ulong id) => proofs.TryGetValue(id,out var proof) ? proof.Code : null;

        private static void WriteId(byte[] data, int at, ulong id)
        {
            PosePacket.Write(data,at,(uint)id);
            PosePacket.Write(data,at+4,(uint)(id >> 32));
        }

        private byte[] FriendExchange(byte[] nonce, ulong asker, ulong prover)
        {
            var exchange = new byte[NonceSize+16+session.Length+4];
            nonce.CopyTo(exchange,0);
            WriteId(exchange,NonceSize,asker);
            WriteId(exchange,NonceSize+8,prover);
            session.CopyTo(exchange,NonceSize+16);
            PosePacket.Write(exchange,exchange.Length-4,baseRoom);
            return exchange;
        }

        private byte[] FriendMessage(int size, ulong to, byte[] nonce)
        {
            var data = new byte[size];
            PosePacket.WriteHeader(data,session,room,FriendPacket,LocalId);
            WriteOwner(data,LocalId);
            WriteId(data,40,to);
            PosePacket.Write(data,48,size == ProofSize ? 1u : 0u);
            nonce.CopyTo(data,FriendHeader);
            return data;
        }

        private void SendFriend(byte[] data, ulong to)
        {
            if (host != null) Send(data,host,data.Length);
            else if (routes.TryGetValue(to,out var route)) Send(data,route,data.Length);
        }

        private void TickFriends(long now)
        {
            if (LocalId == 0) return;
            List<ulong> gone = null;
            foreach (ulong id in proofs.Keys)
                if (departed.Contains(id) || !tracks.ContainsKey(id) && !inactive.ContainsKey(id)) (gone ??= new List<ulong>()).Add(id);
            if (gone != null) foreach (ulong id in gone) proofs.Remove(id);
            foreach (ulong id in tracks.Keys)
            {
                if (!proofs.TryGetValue(id,out var proof)) proofs.Add(id,proof = new Proof { Nonce = RoomExchange.Random(NonceSize) });
                if (proof.Answer?.IsCompleted == true)
                {
                    if (proof.Answer.Status == TaskStatus.RanToCompletion) SendFriend(proof.Answer.Result,id);
                    proof.Answer = null;
                }
                if (proof.Check?.IsCompleted == true)
                {
                    if (proof.Check.Status == TaskStatus.RanToCompletion) proof.Code = proof.Check.Result;
                    proof.Check = null;
                }
                if (Identity == null || proof.Code != null || proof.Check != null || now < proof.Next) continue;
                proof.Next = now + (proof.Asked++ < 15 ? 1000 : 10000);
                SendFriend(FriendMessage(QuestionSize,id,proof.Nonce),id);
            }
        }

        private bool ReceiveFriend(IPEndPoint source, int length, long now)
        {
            if (length != QuestionSize && length != ProofSize || !PosePacket.ReadHeader(incoming,length,session,room,FriendPacket,length,out ulong player) ||
                !ShirtSender(source,player) || PosePacket.Read(incoming,48) != (length == ProofSize ? 1u : 0u)) return false;
            if (host != null) HostId = player;
            ulong from = ReadOwner(incoming), to = PosePacket.Read(incoming,40) | (ulong)PosePacket.Read(incoming,44) << 32;
            if (from == LocalId || host == null && from != player) return false;
            if (to != LocalId)
            {
                if (host != null || !routes.TryGetValue(to,out var route)) return false;
                var copy = new byte[length];
                Buffer.BlockCopy(incoming,0,copy,0,length);
                PosePacket.WriteHeader(copy,session,room,FriendPacket,LocalId);
                Send(copy,route,length);
                return true;
            }
            if (!proofs.TryGetValue(from,out var proof)) return true;
            var nonce = new byte[NonceSize];
            Buffer.BlockCopy(incoming,FriendHeader,nonce,0,NonceSize);
            if (length == QuestionSize)
            {
                // Signing takes a moment, so nobody can keep this PC busy with questions.
                if (Identity == null || proof.Answer != null || now-proof.Answered < 500) return true;
                proof.Answered = now;
                var me = Identity;
                var data = FriendMessage(ProofSize,from,nonce);
                var exchange = FriendExchange(nonce,from,LocalId);
                proof.Answer = Task.Run(() =>
                {
                    byte[] signature;
                    lock (me) signature = me.Sign("room",exchange);
                    me.Public.CopyTo(data,QuestionSize);
                    signature.CopyTo(data,QuestionSize+FriendIdentity.KeySize);
                    return data;
                });
                return true;
            }
            if (proof.Code != null || proof.Check != null) return true;
            for (int i = 0; i < NonceSize; i++) if (nonce[i] != proof.Nonce[i]) return false;
            byte[] key = new byte[FriendIdentity.KeySize], signed = new byte[FriendIdentity.KeySize];
            Buffer.BlockCopy(incoming,QuestionSize,key,0,key.Length);
            Buffer.BlockCopy(incoming,QuestionSize+key.Length,signed,0,signed.Length);
            var said = FriendExchange(nonce,LocalId,from);
            proof.Check = Task.Run(() => FriendIdentity.Verify(key,"room",said,signed) ? FriendIdentity.CodeOf(key) : null);
            return true;
        }
    }
}
