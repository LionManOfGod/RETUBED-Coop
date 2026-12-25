using System;
using System.Collections.Generic;
using System.Net;

namespace RetubedCoop
{
    // What each player calls themself. Everybody keeps telling their own name and the host passes
    // on the others, so a late or lost one sorts itself out.
    public sealed partial class PoseSession
    {
        private const int NameHeader = 45;
        private readonly Dictionary<ulong, (string Name, uint Seen)> names = new Dictionary<ulong, (string, uint)>();
        private string ownName = "";
        private uint nameSequence = (uint)Environment.TickCount;
        private long nextNameNews;
        private bool hadName;

        internal void SetName(string name)
        {
            ownName = PlayerName.Clean(name);
            hadName |= ownName != "";
            nextNameNews = 0;
        }

        // Null when the player has not picked one. Players with the same name get a number. Everybody
        // knows the same names and IDs, so everybody counts alike.
        internal string NameOf(ulong id)
        {
            string name = id == LocalId ? ownName : names.TryGetValue(id,out var entry) ? entry.Name : "";
            if (name == "") return null;
            string key = PlayerName.Key(name);
            int place = 1;
            if (id > LocalId && ownName != "" && PlayerName.Key(ownName) == key) place++;
            foreach (var other in names)
                if (other.Key < id && other.Value.Name != "" && tracks.ContainsKey(other.Key) && PlayerName.Key(other.Value.Name) == key) place++;
            return place == 1 ? name : name + " (" + place + ")";
        }

        private void UpdateNames(long now)
        {
            if (LocalId == 0 || now < nextNameNews) return;
            nextNameNews = now + 1000;
            var gone = new List<ulong>();
            foreach (ulong id in names.Keys) if (!tracks.ContainsKey(id)) gone.Add(id);
            foreach (ulong id in gone) names.Remove(id);
            if (tracks.Count == 0) return;
            if (hadName) TellName(LocalId,ownName);
            if (host == null) foreach (var entry in names) TellName(entry.Key,entry.Value.Name);
        }

        private void TellName(ulong owner, string name)
        {
            var data = new byte[NameHeader+name.Length];
            PosePacket.WriteHeader(data,session,room,89,LocalId);
            WriteOwner(data,owner);
            PosePacket.Write(data,40,++nameSequence);
            data[44] = (byte)name.Length;
            for (int i = 0; i < name.Length; i++) data[NameHeader+i] = (byte)name[i];
            Tell(data,data.Length,owner,false);
        }

        private bool ReceiveName(IPEndPoint source, int length)
        {
            if (length < NameHeader || length > NameHeader+PlayerName.Max || incoming[44] != length-NameHeader ||
                !PosePacket.ReadHeader(incoming,length,session,room,89,length,out ulong player) || !ShirtSender(source,player)) return false;
            ulong owner = ReadOwner(incoming);
            if (owner == LocalId || host == null && owner != player) return false;
            var letters = new char[length-NameHeader];
            for (int i = 0; i < letters.Length; i++) letters[i] = (char)incoming[NameHeader+i];
            var name = new string(letters);
            if (PlayerName.Clean(name) != name) return false;
            uint sequence = PosePacket.Read(incoming,40);
            if (!tracks.ContainsKey(owner) || names.TryGetValue(owner,out var known) && unchecked((int)(sequence-known.Seen)) <= 0) return true;
            names[owner] = (name,sequence);
            return true;
        }
    }
}
