using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    // Each player's own clothes, as one picture. Everybody keeps telling which one they have. Whoever
    // misses it asks for its pieces, a guest always at the host, until it is whole.
    public sealed partial class PoseSession
    {
        internal const int MaxShirt = 300000, ShirtPiece = 1000;
        private const int ShirtHeader = 48, PiecesAtOnce = 16;

        private sealed class ShirtCopy
        {
            internal uint Hash, Seen;
            internal byte[] Data;
            internal bool[] Have;
            internal int Missing, Awaited;
            internal long AskAt;
        }

        // The picture is null when the player has no shirt of their own any more.
        internal event Action<ulong, byte[]> ShirtChanged;
        private readonly Dictionary<ulong, ShirtCopy> shirtCopies = new Dictionary<ulong, ShirtCopy>();
        private readonly List<ulong> shirtOwners = new List<ulong>();
        private byte[] ownShirt;
        private uint ownShirtHash, shirtSequence = (uint)Environment.TickCount;
        private long nextShirtNews;
        private bool hadShirt;

        internal void SetShirt(byte[] picture)
        {
            if (picture != null && (picture.Length == 0 || picture.Length > MaxShirt)) throw new ArgumentOutOfRangeException(nameof(picture));
            ownShirt = picture;
            hadShirt |= picture != null;
            ownShirtHash = picture == null ? 0 : ShirtHash(picture);
            nextShirtNews = 0;
        }

        private static uint ShirtHash(byte[] data)
        {
            uint hash = 2166136261;
            foreach (byte b in data) hash = unchecked((hash ^ b) * 16777619);
            return hash == 0 ? 1 : hash;
        }

        private static void WriteOwner(byte[] data, ulong owner)
        {
            PosePacket.Write(data,32,(uint)owner);
            PosePacket.Write(data,36,(uint)(owner >> 32));
        }
        private static ulong ReadOwner(byte[] data) => PosePacket.Read(data,32) | (ulong)PosePacket.Read(data,36) << 32;

        private void UpdateShirts(long now)
        {
            if (LocalId == 0) return;
            shirtOwners.Clear();
            foreach (ulong id in shirtCopies.Keys) if (!tracks.ContainsKey(id)) shirtOwners.Add(id);
            foreach (ulong id in shirtOwners)
            {
                shirtCopies.Remove(id);
                ShirtChanged?.Invoke(id,null);
            }
            if (tracks.Count == 0) return;
            if (now >= nextShirtNews)
            {
                nextShirtNews = now + 1000;
                // Players who never had their own clothes stay quiet.
                if (hadShirt) TellShirt(LocalId,ownShirtHash,ownShirt?.Length ?? 0);
                if (host == null)
                    foreach (var copy in shirtCopies)
                        if (copy.Value.Missing == 0) TellShirt(copy.Key,copy.Value.Hash,copy.Value.Data?.Length ?? 0);
            }
            foreach (var copy in shirtCopies)
                if (copy.Value.Missing > 0 && (copy.Value.Awaited == 0 || now >= copy.Value.AskAt)) AskShirt(copy.Key,copy.Value,now);
        }

        private void TellShirt(ulong owner, uint hash, int size)
        {
            var data = new byte[52];
            PosePacket.WriteHeader(data,session,room,86,LocalId);
            WriteOwner(data,owner);
            PosePacket.Write(data,40,hash);
            PosePacket.Write(data,44,(uint)size);
            PosePacket.Write(data,48,++shirtSequence);
            Tell(data,data.Length,owner,false);
        }

        private void AskShirt(ulong owner, ShirtCopy copy, long now)
        {
            var target = host;
            if (target == null && !routes.TryGetValue(owner,out target)) return;
            int first = Array.IndexOf(copy.Have,false);
            uint wanted = 0;
            copy.Awaited = 0;
            for (int i = 0; i < 32 && first + i < copy.Have.Length && copy.Awaited < PiecesAtOnce; i++)
                if (!copy.Have[first + i]) { wanted |= 1u << i; copy.Awaited++; }
            copy.AskAt = now + 250;
            var data = new byte[52];
            PosePacket.WriteHeader(data,session,room,87,LocalId);
            WriteOwner(data,owner);
            PosePacket.Write(data,40,copy.Hash);
            PosePacket.Write(data,44,(uint)first);
            PosePacket.Write(data,48,wanted);
            Send(data,target,data.Length);
        }

        // Guests only hear the host. The host only takes a guest's word about the guest's own shirt.
        private bool ShirtSender(IPEndPoint source, ulong player) =>
            player != LocalId && (host != null || routes.TryGetValue(player,out var route) && route.Equals(source));

        private bool ReceiveShirtNews(IPEndPoint source, int length)
        {
            if (length != 52 || !PosePacket.ReadHeader(incoming,length,session,room,86,length,out ulong player) || !ShirtSender(source,player)) return false;
            ulong owner = ReadOwner(incoming);
            uint hash = PosePacket.Read(incoming,40), size = PosePacket.Read(incoming,44), sequence = PosePacket.Read(incoming,48);
            if (owner == LocalId || host == null && owner != player || size > MaxShirt || hash == 0 != (size == 0)) return false;
            if (!tracks.ContainsKey(owner)) return true;
            if (!shirtCopies.TryGetValue(owner,out var copy))
            {
                // Somebody without a shirt of their own needs no entry.
                if (hash == 0) return true;
                shirtCopies.Add(owner,copy = new ShirtCopy());
            }
            else if (unchecked((int)(sequence-copy.Seen)) <= 0) return true;
            copy.Seen = sequence;
            if (copy.Hash == hash) return true;
            copy.Hash = hash;
            copy.Awaited = 0;
            copy.Data = hash == 0 ? null : new byte[size];
            copy.Have = hash == 0 ? null : new bool[(size+ShirtPiece-1)/ShirtPiece];
            copy.Missing = copy.Have?.Length ?? 0;
            if (hash == 0) ShirtChanged?.Invoke(owner,null);
            return true;
        }

        private bool ReceiveShirtAsk(IPEndPoint source, int length)
        {
            if (length != 52 || !PosePacket.ReadHeader(incoming,length,session,room,87,length,out ulong player) || !ShirtSender(source,player)) return false;
            ulong owner = ReadOwner(incoming);
            uint hash = PosePacket.Read(incoming,40), first = PosePacket.Read(incoming,44), wanted = PosePacket.Read(incoming,48);
            byte[] picture = null;
            if (owner == LocalId && hash == ownShirtHash) picture = ownShirt;
            else if (host == null && shirtCopies.TryGetValue(owner,out var copy) && copy.Hash == hash && copy.Missing == 0) picture = copy.Data;
            if (picture == null || first >= picture.Length) return true;
            int sent = 0;
            for (int i = 0; i < 32 && sent < PiecesAtOnce; i++)
            {
                long from = (first + i) * (long)ShirtPiece;
                if (from >= picture.Length) break;
                if ((wanted & 1u << i) == 0) continue;
                int size = Math.Min(ShirtPiece,picture.Length-(int)from);
                var data = new byte[ShirtHeader+size];
                PosePacket.WriteHeader(data,session,room,88,LocalId);
                WriteOwner(data,owner);
                PosePacket.Write(data,40,hash);
                PosePacket.Write(data,44,(uint)(first+i));
                Buffer.BlockCopy(picture,(int)from,data,ShirtHeader,size);
                Send(data,source,data.Length);
                sent++;
            }
            return true;
        }

        private bool ReceiveShirtPiece(IPEndPoint source, int length)
        {
            if (length <= ShirtHeader || length > ShirtHeader+ShirtPiece || !PosePacket.ReadHeader(incoming,length,session,room,88,length,out ulong player) ||
                !ShirtSender(source,player)) return false;
            ulong owner = ReadOwner(incoming);
            if (host == null && owner != player) return false;
            uint index = PosePacket.Read(incoming,44);
            if (!shirtCopies.TryGetValue(owner,out var copy) || copy.Hash != PosePacket.Read(incoming,40) || copy.Missing == 0) return true;
            if (index >= copy.Have.Length || length-ShirtHeader != Math.Min(ShirtPiece,copy.Data.Length-(int)index*ShirtPiece)) return false;
            if (copy.Have[index]) return true;
            copy.Have[index] = true;
            Buffer.BlockCopy(incoming,ShirtHeader,copy.Data,(int)index*ShirtPiece,length-ShirtHeader);
            if (copy.Awaited > 0) copy.Awaited--;
            if (--copy.Missing > 0) return true;
            if (ShirtHash(copy.Data) == copy.Hash)
            {
                nextShirtNews = 0;
                ShirtChanged?.Invoke(owner,copy.Data);
            }
            else { copy.Have = new bool[copy.Have.Length]; copy.Missing = copy.Have.Length; copy.Awaited = 0; }
            return true;
        }
    }
}
