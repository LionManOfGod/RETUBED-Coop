using System.Text;

namespace RetubedCoop
{
    // Names come from other players, so only plain characters get through. Text on
    // screen also reads tags such as <size=900>.
    internal static class PlayerName
    {
        internal const int Max = 16;
        internal const string Extra = "-_.' ";

        internal static bool Allowed(char c) => c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || Extra.IndexOf(c) >= 0;

        // Names that look the same count as the same: Jo, JO and J0, or Al and A1.
        internal static string Key(string name)
        {
            var key = new StringBuilder();
            foreach (char c in name.ToUpperInvariant())
                if (Extra.IndexOf(c) < 0) key.Append(c == 'O' ? '0' : c == 'I' || c == 'L' ? '1' : c);
            return key.ToString();
        }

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
    }
}
