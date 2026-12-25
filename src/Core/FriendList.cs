using System;
using System.Collections.Generic;
using System.IO;

namespace RetubedCoop
{
    // The friends this player added, one per line: code, tab, the name they last used.
    internal sealed class FriendList
    {
        internal const int Max = 100;

        internal sealed class Friend
        {
            internal string Code, Name;
        }

        private readonly string file;
        private readonly List<Friend> friends = new List<Friend>();
        internal IReadOnlyList<Friend> Friends => friends;

        internal FriendList(string file)
        {
            this.file = file;
            if (!File.Exists(file)) return;
            foreach (string line in File.ReadAllLines(file))
            {
                var parts = line.Split('\t');
                string code = FriendIdentity.Read(parts[0]);
                if (code != null && Find(code) == null && friends.Count < Max)
                    friends.Add(new Friend { Code = code, Name = PlayerName.Clean(parts.Length > 1 ? parts[1] : "") });
            }
        }

        internal Friend Find(string code) => friends.Find(f => f.Code == code);

        internal bool Add(string typed, string own, string name = "")
        {
            string code = FriendIdentity.Read(typed);
            if (code == null || code == own || Find(code) != null || friends.Count >= Max) return false;
            var friend = new Friend { Code = code, Name = PlayerName.Clean(name) };
            friends.Add(friend);
            try { Save(); }
            catch { friends.Remove(friend); throw; }
            return true;
        }

        internal bool Remove(string code)
        {
            int index = friends.FindIndex(f => f.Code == code);
            if (index < 0) return false;
            var friend = friends[index];
            friends.RemoveAt(index);
            try { Save(); }
            catch { friends.Insert(index, friend); throw; }
            return true;
        }

        internal void Seen(string code, string name)
        {
            var friend = Find(code);
            name = PlayerName.Clean(name);
            if (friend == null || name == "" || friend.Name == name) return;
            friend.Name = name;
            Save();
        }

        private void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string pending = file + ".new";
            File.WriteAllLines(pending, friends.ConvertAll(f => f.Code + "\t" + f.Name));
            if (File.Exists(file)) File.Replace(pending, file, null);
            else File.Move(pending, file);
        }
    }
}
