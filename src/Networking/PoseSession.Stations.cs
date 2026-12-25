using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace RetubedCoop
{
    // What everybody can see of a player's station in the Hub, and who may use it.
    internal struct StationCard
    {
        internal const int Uses = 4;
        // One bit for each station whose player may do this: stash, dropped items, upgrades, spawner.
        internal ushort Stash, Items, Upgrades, Spawner;
        internal int Meat, Metal, Mustard, Money;
        // Stash pages, how many of them take new items, and a number that changes with their contents.
        internal byte Pages, Open;
        internal uint Revision;
        // What its owner chose for each use, two bits each. Only for reading. The masks above decide.
        internal ushort Choices;
        internal bool InHub;

        internal bool Allows(int use, int station) => station >= 0 && station < 16 &&
            ((use == 0 ? Stash : use == 1 ? Items : use == 2 ? Upgrades : Spawner) >> station & 1) != 0;
    }

    public sealed partial class PoseSession
    {
        private const byte CardPacket = 96, CallPacket = 97;
        private const int CardSize = 84, CallHeader = 64;
        internal const int MaxCall = 512*1024;
        private const long CallTimeout = 12000, CallKept = 20000;

        private sealed class Card
        {
            internal StationCard Of;
            internal uint Sequence;
            internal int Station = -1;
            internal long Seen;
        }

        private readonly Dictionary<ulong,Card> cards = new Dictionary<ulong,Card>();
        private readonly Dictionary<ulong,int> stations = new Dictionary<ulong,int>(); // Host: who stands where.
        private StationCard? ownCard;
        private uint cardSequence = (uint)Environment.TickCount;
        private long nextCard;

        // Which station is this player's: the host has the first. -1 until the host has said so.
        internal int Station { get; private set; } = -1;
        internal IEnumerable<ulong> StationOwners => cards.Where(c => c.Value.Station >= 0).Select(c => c.Key);
        internal int StationOf(ulong id) => id == LocalId ? Station : cards.TryGetValue(id,out var card) ? card.Station : -1;
        internal StationCard? CardOf(ulong id) => cards.TryGetValue(id,out var card) && card.Sequence != 0 ? card.Of : null;

        internal void SetCard(StationCard card)
        {
            if (ownCard.HasValue && ownCard.Value.Equals(card)) return;
            ownCard = card;
            nextCard = 0;
        }

        private void TickStations(long now)
        {
            TickCalls(now);
            if (LocalId == 0 || now < nextCard) return;
            nextCard = now+700;
            if (host == null)
            {
                Station = 0;
                foreach (ulong id in stations.Keys.ToArray())
                    if (departed.Contains(id) || !tracks.ContainsKey(id) && !inactive.ContainsKey(id) && (!cards.TryGetValue(id,out var quiet) || now-quiet.Seen > LevelsKeptMs)) stations.Remove(id);
                foreach (ulong id in tracks.Keys)
                {
                    if (stations.ContainsKey(id)) continue;
                    int free = 1;
                    while (stations.ContainsValue(free)) free++;
                    stations.Add(id,free);
                }
            }
            foreach (ulong id in cards.Keys.ToArray())
                if (tracks.ContainsKey(id)) cards[id].Seen = now;
                else if (departed.Contains(id) || now-cards[id].Seen > LevelsKeptMs) cards.Remove(id);
            if (tracks.Count == 0) return;
            if (ownCard.HasValue) TellCard(LocalId,Station,ownCard.Value,++cardSequence);
            if (host == null)
                foreach (var entry in cards)
                {
                    if (stations.TryGetValue(entry.Key,out int station)) entry.Value.Station = station;
                    if (entry.Value.Sequence != 0) TellCard(entry.Key,entry.Value.Station,entry.Value.Of,entry.Value.Sequence);
                }
        }

        private void TellCard(ulong owner, int station, StationCard card, uint sequence)
        {
            var data = new byte[CardSize];
            PosePacket.WriteHeader(data,session,room,CardPacket,LocalId);
            WriteOwner(data,owner);
            PosePacket.Write(data,40,sequence == 0 ? 1 : sequence);
            data[44] = (byte)(station+1);
            data[46] = card.InHub ? (byte)1 : (byte)0;
            data[47] = card.Pages;
            PosePacket.Write(data,48,card.Stash | (uint)card.Items << 16);
            PosePacket.Write(data,52,card.Upgrades | (uint)card.Spawner << 16);
            PosePacket.Write(data,56,(uint)card.Meat);
            PosePacket.Write(data,60,(uint)card.Metal);
            PosePacket.Write(data,64,(uint)card.Mustard);
            PosePacket.Write(data,68,(uint)card.Money);
            PosePacket.Write(data,72,card.Revision);
            PosePacket.Write(data,76,card.Open);
            PosePacket.Write(data,80,card.Choices);
            if (host != null) { Send(data,host,data.Length); return; }
            // Everybody hears their own station's number with each card.
            foreach (var route in routes)
            {
                if (route.Key == owner) continue;
                data[45] = (byte)((stations.TryGetValue(route.Key,out int yours) ? yours : -1)+1);
                Send(data,route.Value,data.Length);
            }
        }

        private bool ReceiveCard(IPEndPoint source, int length, long now)
        {
            if (length != CardSize || !PosePacket.ReadHeader(incoming,length,session,room,CardPacket,length,out ulong player) || !ShirtSender(source,player)) return false;
            ulong owner = ReadOwner(incoming);
            if (owner == LocalId || owner == 0 || host == null && owner != player || incoming[44] > 16 || incoming[45] > 16) return false;
            if (host != null)
            {
                HostId = player;
                Station = incoming[45]-1;
            }
            if (!tracks.ContainsKey(owner) && !cards.ContainsKey(owner)) return true;
            if (!cards.TryGetValue(owner,out var card))
            {
                if (cards.Count >= MaxPeers*2) return true;
                cards.Add(owner,card = new Card { Seen = now });
            }
            if (host != null) card.Station = incoming[44]-1;
            uint sequence = PosePacket.Read(incoming,40);
            if (card.Sequence != 0 && unchecked((int)(sequence-card.Sequence)) <= 0) return true;
            uint low = PosePacket.Read(incoming,48), high = PosePacket.Read(incoming,52);
            card.Sequence = sequence;
            card.Of = new StationCard
            {
                Stash = (ushort)low, Items = (ushort)(low >> 16), Upgrades = (ushort)high, Spawner = (ushort)(high >> 16),
                Meat = (int)PosePacket.Read(incoming,56), Metal = (int)PosePacket.Read(incoming,60),
                Mustard = (int)PosePacket.Read(incoming,64), Money = (int)PosePacket.Read(incoming,68),
                Revision = PosePacket.Read(incoming,72), Pages = incoming[47], Open = (byte)PosePacket.Read(incoming,76), Choices = (ushort)PosePacket.Read(incoming,80), InHub = incoming[46] == 1
            };
            return true;
        }

        // A question to one player and its answer, both of any length. Each question is answered once, however
        // often its packets arrive. The host passes them on between guests.
        private sealed class CallData
        {
            internal byte[] Data;
            internal bool[] Got;
            internal int Left;
            internal long Next;

            internal static CallData Out(byte[] data) => new CallData { Data = data, Got = new bool[Chunks(data.Length)], Left = Chunks(data.Length) };
            internal static int Chunks(int size) => Math.Max(1,(size+DeliveryChunk-1)/DeliveryChunk);
        }
        private sealed class Asked
        {
            internal ulong To;
            internal CallData Question, Answer;
            internal Action<byte[]> Done;
            internal long Until;
        }
        private sealed class Heard
        {
            internal CallData Question, Answer;
            internal bool Told;
            internal long Seen;
        }
        private readonly Dictionary<ulong,Asked> asked = new Dictionary<ulong,Asked>();
        private readonly Dictionary<(ulong From,ulong Call),Heard> heard = new Dictionary<(ulong,ulong),Heard>();
        // Answers a question from a player. Null means no.
        internal Func<ulong,byte[],byte[]> Answering;
        internal int OpenCalls => asked.Count;

        // Done gets null when no answer came. What was asked may have happened all the same.
        internal bool Call(ulong to, byte[] question, Action<byte[]> done, long now)
        {
            if (LocalId == 0 || to == LocalId || !tracks.ContainsKey(to) || question.Length == 0 || question.Length > MaxCall || asked.Count >= 32) return false;
            var bytes = RoomExchange.Random(8);
            asked.Add(BitConverter.ToUInt64(bytes,0),new Asked { To = to, Question = CallData.Out(question), Done = done, Until = now+CallTimeout });
            return true;
        }

        // Kinds: a piece of a question, a piece of an answer, and the receipts for both.
        private void SendPiece(ulong to, ulong call, byte kind, int index, byte[] data)
        {
            int at = index*DeliveryChunk, size = data == null ? 0 : Math.Min(DeliveryChunk,data.Length-at);
            var packet = new byte[CallHeader+size];
            PosePacket.WriteHeader(packet,session,room,CallPacket,LocalId);
            WriteOwner(packet,LocalId);
            WriteId(packet,40,to);
            WriteId(packet,48,call);
            PosePacket.Write(packet,56,(uint)index | (uint)kind << 24);
            PosePacket.Write(packet,60,(uint)(data?.Length ?? 0));
            if (size > 0) Buffer.BlockCopy(data,at,packet,CallHeader,size);
            SendFriend(packet,to);
        }

        private void Push(CallData transfer, ulong to, ulong call, byte kind, long now)
        {
            if (transfer.Left == 0 || now < transfer.Next) return;
            transfer.Next = now+120;
            int sent = 0;
            for (int i = 0; i < transfer.Got.Length && sent < 24; i++) if (!transfer.Got[i]) { SendPiece(to,call,kind,i,transfer.Data); sent++; }
        }

        private void TickCalls(long now)
        {
            foreach (var entry in asked.ToArray())
            {
                var call = entry.Value;
                if (now > call.Until || departed.Contains(call.To))
                {
                    asked.Remove(entry.Key);
                    call.Done(null);
                    continue;
                }
                Push(call.Question,call.To,entry.Key,0,now);
            }
            foreach (var entry in heard.ToArray())
            {
                if (now-entry.Value.Seen > CallKept || departed.Contains(entry.Key.From)) { heard.Remove(entry.Key); continue; }
                if (entry.Value.Answer != null && now-entry.Value.Seen < CallTimeout) Push(entry.Value.Answer,entry.Key.From,entry.Key.Call,1,now);
            }
        }

        // True once every piece is there.
        private bool Take(ref CallData into, int index, int total, int length)
        {
            into ??= new CallData { Data = new byte[total], Got = new bool[CallData.Chunks(total)], Left = CallData.Chunks(total) };
            int size = length-CallHeader;
            if (into.Data.Length != total || index >= into.Got.Length || size != Math.Min(DeliveryChunk,total-index*DeliveryChunk) || into.Got[index]) return false;
            Buffer.BlockCopy(incoming,CallHeader,into.Data,index*DeliveryChunk,size);
            into.Got[index] = true;
            return --into.Left == 0;
        }

        private bool ReceiveCall(IPEndPoint source, int length, long now)
        {
            if (length < CallHeader || length > CallHeader+DeliveryChunk || !PosePacket.ReadHeader(incoming,length,session,room,CallPacket,length,out ulong player) ||
                !ShirtSender(source,player)) return false;
            if (host != null) HostId = player;
            ulong from = ReadOwner(incoming), to = PosePacket.Read(incoming,40) | (ulong)PosePacket.Read(incoming,44) << 32,
                call = PosePacket.Read(incoming,48) | (ulong)PosePacket.Read(incoming,52) << 32;
            if (from == LocalId || host == null && from != player) return false;
            if (to != LocalId)
            {
                if (host != null || !routes.TryGetValue(to,out var route)) return false;
                var copy = new byte[length];
                Buffer.BlockCopy(incoming,0,copy,0,length);
                PosePacket.WriteHeader(copy,session,room,CallPacket,LocalId);
                Send(copy,route,length);
                return true;
            }
            uint word = PosePacket.Read(incoming,56);
            int index = (int)(word & 0xffffff), kind = (int)(word >> 24);
            uint size = PosePacket.Read(incoming,60);
            if (kind > 3 || size > MaxCall) return false;
            if (kind >= 2)
            {
                var transfer = kind == 2 ? (asked.TryGetValue(call,out var mine) && mine.To == from ? mine.Question : null) :
                    heard.TryGetValue((from,call),out var theirs) ? theirs.Answer : null;
                if (transfer != null && index < transfer.Got.Length && !transfer.Got[index]) { transfer.Got[index] = true; transfer.Left--; }
                return true;
            }
            if (length == CallHeader || size == 0) return false;
            SendPiece(from,call,(byte)(kind+2),index,null);
            if (kind == 1)
            {
                if (!asked.TryGetValue(call,out var open) || open.To != from) return true;
                open.Until = now+CallTimeout;
                if (Take(ref open.Answer,index,(int)size,length))
                {
                    asked.Remove(call);
                    open.Done(open.Answer.Data);
                }
                return true;
            }
            if (!heard.TryGetValue((from,call),out var question))
            {
                // One player cannot fill this PC's memory with questions.
                if (heard.Count(h => h.Key.From == from) >= 200 || heard.Count(h => h.Key.From == from && !h.Value.Told) >= 32) return true;
                heard.Add((from,call),question = new Heard());
            }
            question.Seen = now;
            if (question.Told || !Take(ref question.Question,index,(int)size,length)) return true;
            question.Told = true;
            byte[] said = question.Question.Data, answer = null;
            question.Question = null;
            try { answer = Answering?.Invoke(from,said); }
            catch (Exception error) { StationError?.Invoke(error); }
            question.Answer = CallData.Out(answer == null || answer.Length == 0 || answer.Length > MaxCall ? new byte[] { 0 } : answer);
            return true;
        }
        internal Action<Exception> StationError = null;
    }
}
