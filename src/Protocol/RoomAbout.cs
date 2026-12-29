using System.Text;

namespace RetubedCoop
{
    // What a host writes about the room. It comes from other players, so only plain characters get through.
    internal static class RoomAbout
    {
        internal const int Max = 160;
        private const string Extra = " .,!?'-_:;()/&+%#*=\"";

        internal static bool Allowed(char c) => c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || Extra.IndexOf(c) >= 0;

        internal static string Clean(string value)
        {
            var text = new StringBuilder();
            foreach (char c in value ?? "")
            {
                if (text.Length == Max) break;
                if (!Allowed(c) || c == ' ' && (text.Length == 0 || text[text.Length - 1] == ' ')) continue;
                text.Append(c);
            }
            return text.ToString().TrimEnd();
        }

        // The start of it, for one line of the list.
        internal static string Preview(string text, int most)
        {
            if (text.Length <= most) return text;
            int cut = text.LastIndexOf(' ', most - 3);
            return text.Substring(0, cut > most / 2 ? cut : most - 3).TrimEnd(' ', '.', ',') + "...";
        }
    }
}
