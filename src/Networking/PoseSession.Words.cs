using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    // What a player last said on a channel. It is repeated for as long as everybody stays in the same place, so a lost
    // packet does no harm, and only the newest counts. The host passes on what guests say. Maps and modes of other mods use it.
    public sealed partial class PoseSession
    {
        internal const int WordMost = 1100;
        private const byte WordPacket = 104;
        internal const int BlueprintChannel = 10;
        private const int WordHeader = 44, WordChannels = BlueprintChannel + 1;
        private sealed class Word { internal byte[] Data; internal uint Sequence; internal long Next, Until; }
        private readonly Word[] ownWords = new Word[WordChannels];
        private readonly Dictionary<(ulong Player, uint Channel), Word> heardWords = new Dictionary<(ulong, uint), Word>();
        private uint wordSequence = (uint)Environment.TickCount, wordRoom;
        private long wordNow;

        // Another place, other words.
        private void WordsHere()
        {
            if (wordRoom == room) return;
            wordRoom = room;
            Array.Clear(ownWords, 0, WordChannels);
            heardWords.Clear();
        }

        internal void SetWord(int channel, byte[] data)
        {
            if (data == null || data.Length > WordMost) throw new ArgumentException("Too much for one word.");
            WordsHere();
            var word = ownWords[channel];
            if (word != null && word.Data.AsSpan().SequenceEqual(data)) return;
            ownWords[channel] = new Word { Data = data, Sequence = ++wordSequence, Until = wordNow + 1000 };
        }

        // The same array until they say something else.
        internal byte[] WordOf(ulong player, int channel)
        {
            WordsHere();
            return tracks.ContainsKey(player) && heardWords.TryGetValue((player, (uint)channel), out var word) ? word.Data : null;
        }

        private void UpdateWords(long now)
        {
            WordsHere();
            wordNow = now;
            if (LocalId == 0 || tracks.Count == 0) return;
            for (int i = 0; i < WordChannels; i++)
            {
                var word = ownWords[i];
                if (word == null || now < word.Next) continue;
                word.Next = now + (now < word.Until ? 100 : 1000);
                var data = new byte[WordHeader + word.Data.Length];
                PosePacket.WriteHeader(data, session, room, WordPacket, LocalId);
                PosePacket.Write(data, 32, word.Sequence);
                PosePacket.Write(data, 36, (uint)i);
                PosePacket.Write(data, 40, (uint)word.Data.Length);
                Buffer.BlockCopy(word.Data, 0, data, WordHeader, word.Data.Length);
                Tell(data, data.Length, 0, false);
            }
        }

        private bool ReceiveWord(IPEndPoint source, int length)
        {
            if (length < WordHeader || length > WordHeader + WordMost ||
                !PosePacket.ReadHeader(incoming, length, session, room, WordPacket, length, out ulong player) || !ShirtSender(source, player)) return false;
            uint sequence = PosePacket.Read(incoming, 32), channel = PosePacket.Read(incoming, 36);
            if (channel >= WordChannels || PosePacket.Read(incoming, 40) != length - WordHeader) return false;
            WordsHere();
            bool known = heardWords.TryGetValue((player, channel), out var word);
            int newer = known ? unchecked((int)(sequence - word.Sequence)) : 1;
            if (newer < 0) return true;
            if (newer > 0)
            {
                var data = new byte[length - WordHeader];
                Buffer.BlockCopy(incoming, WordHeader, data, 0, data.Length);
                heardWords[(player, channel)] = new Word { Data = data, Sequence = sequence };
            }
            if (host != null || channel == BlueprintChannel) return true;
            // A guest who missed it hears the next repeat.
            var copy = new byte[length];
            Buffer.BlockCopy(incoming, 0, copy, 0, length);
            Tell(copy, length, player, false);
            return true;
        }
    }
}
