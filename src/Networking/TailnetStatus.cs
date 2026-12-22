using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace RetubedCoop
{
    // The same BCL JSON reader is available in the game and the core test runner.
    // Read only status bytes. Never interpret a field as XML, a path or a URI.
    internal static class TailnetStatus
    {
        internal const int MaxCharacters = 4 * 1024 * 1024;
        private const string Invalid = "Invalid Tailscale status.";

        internal static bool TryParse(string json, out PrivateRoom room, out string message)
        {
            room = null;
            message = Invalid;
            if (string.IsNullOrEmpty(json) || json.Length > MaxCharacters || !CompleteObject(json)) return false;
            try
            {
                var limits = new XmlDictionaryReaderQuotas { MaxDepth = 64, MaxStringContentLength = 65536 };
                var bytes = new UTF8Encoding(false,true).GetBytes(json);
                using var reader = JsonReaderWriterFactory.CreateJsonReader(bytes,limits);
                if (!Start(reader,"object")) return false;
                var local = new List<string>();
                var peers = new List<string>();
                var names = new Dictionary<string,string>(StringComparer.Ordinal);
                string state = null;
                bool addresses = false, roster = false;
                while (reader.MoveToContent() == XmlNodeType.Element)
                {
                    switch (Name(reader))
                    {
                        case "BackendState":
                            if (state != null || reader.GetAttribute("type") != "string") return false;
                            state = reader.ReadElementContentAsString();
                            break;
                        case "TailscaleIPs":
                            if (addresses) return false;
                            if (reader.GetAttribute("type") == "null") reader.Skip();
                            else if (!Addresses(reader,local)) return false;
                            addresses = true;
                            break;
                        case "Peer":
                            if (roster) return false;
                            if (reader.GetAttribute("type") == "null") reader.Skip();
                            else if (!Roster(reader,peers,names)) return false;
                            roster = true;
                            break;
                        default:
                            reader.Skip();
                            break;
                    }
                }
                reader.ReadEndElement();
                if (!reader.EOF) return false;
                if (state != "Running")
                {
                    message = "Connect Tailscale first.";
                    return false;
                }
                if (local.Count != 1)
                {
                    message = "Need one local Tailscale IPv4.";
                    return false;
                }
                // PrivateRoom applies the same address filter to discovery and gameplay.
                var allowed = new SortedSet<string>(peers,StringComparer.Ordinal);
                allowed.Remove(local[0]);
                if (allowed.Count == 0)
                {
                    message = "No visible Tailscale peers.";
                    return false;
                }
                room = new PrivateRoom(IPAddress.Parse(local[0]),string.Join(",",allowed),names);
                message = null;
                return true;
            }
            catch (Exception ex) when (ex is XmlException || ex is ArgumentException ||
                ex is FormatException || ex is InvalidOperationException || ex is OverflowException ||
                ex is System.Runtime.Serialization.SerializationException)
            {
                // Parsing errors can include private addresses, names or raw status text.
                return false;
            }
        }

        private static bool Start(XmlDictionaryReader reader, string type)
        {
            if (reader.MoveToContent() != XmlNodeType.Element || reader.GetAttribute("type") != type)
                return false;
            reader.ReadStartElement();
            return true;
        }

        // JSON keys such as nodekey:... are escaped into the item attribute.
        private static string Name(XmlDictionaryReader reader) => reader.GetAttribute("item") ?? reader.LocalName;

        private static bool Roster(XmlDictionaryReader reader, List<string> peers, Dictionary<string,string> labels)
        {
            if (!Start(reader,"object")) return false;
            var names = new HashSet<string>(StringComparer.Ordinal);
            while (reader.MoveToContent() == XmlNodeType.Element)
            {
                var key = Name(reader);
                if (string.IsNullOrWhiteSpace(key) || !names.Add(key) || !Start(reader,"object")) return false;
                bool found = false;
                int first = peers.Count;
                string dns = null, host = null;
                while (reader.MoveToContent() == XmlNodeType.Element)
                {
                    string field = Name(reader);
                    if ((field == "DNSName" || field == "HostName") && reader.GetAttribute("type") == "string")
                    {
                        string label = Label(reader.ReadElementContentAsString());
                        if (field == "DNSName") dns = label; else host = label;
                        continue;
                    }
                    if (field != "TailscaleIPs") { reader.Skip(); continue; }
                    if (found || !Addresses(reader,peers)) return false;
                    found = true;
                }
                if (!found) return false;
                for (int i=first; i<peers.Count; i++)
                    if ((dns ?? host) != null) labels[peers[i]] = dns ?? host;
                reader.ReadEndElement();
            }
            reader.ReadEndElement();
            return true;
        }

        // Shown on the join screen. The first DNS label is the name in the
        // Tailscale app. Drop anything the text renderer could read as markup.
        private static string Label(string value)
        {
            var text = new StringBuilder();
            foreach (char ch in value)
            {
                if (ch == '.' || text.Length == 20) break;
                if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' || ch == ' ') text.Append(ch);
            }
            string label = text.ToString().Trim();
            return label.Length == 0 ? null : label;
        }

        private static bool Addresses(XmlDictionaryReader reader, List<string> values)
        {
            if (!Start(reader,"array")) return false;
            while (reader.MoveToContent() == XmlNodeType.Element)
            {
                if (reader.GetAttribute("type") != "string") return false;
                string value = reader.ReadElementContentAsString();
                if (value.Length > 64 || !IPAddress.TryParse(value,out var address)) return false;
                if (address.AddressFamily != AddressFamily.InterNetwork) continue;
                // Reject shorthand, octal, hex, integer and trailing-space aliases.
                if (value != address.ToString()) return false;
                var bytes = address.GetAddressBytes();
                if (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127) values.Add(value);
            }
            reader.ReadEndElement();
            return true;
        }

        // Skip() also accepts non-JSON numbers such as NaN in unrelated fields.
        private static readonly Regex Scalar = new Regex(
            @"\G(?:true|false|null|-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)(?=[ \t\r\n,\]}])",
            RegexOptions.CultureInvariant);

        // The BCL reader can supply a missing final brace and accept trailing
        // commas. A truncated CLI response must never install a partial roster.
        private static bool CompleteObject(string json)
        {
            var expected = new char[64];
            int depth = 0;
            bool quoted = false, comma = false, started = false;
            for (int i=0; i<json.Length; i++)
            {
                char ch = json[i];
                if (quoted)
                {
                    if (ch < 32) return false;
                    if (ch == '\\') i++;
                    else if (ch == '"') quoted = false;
                    continue;
                }
                if (ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n') continue;
                if (depth == 0 && (started || ch != '{')) return false;
                if (ch == '{' || ch == '[')
                {
                    if (depth == expected.Length) return false;
                    expected[depth++] = ch == '{' ? '}' : ']';
                    started = true;
                }
                else if (ch == '}' || ch == ']')
                {
                    if (comma || expected[--depth] != ch) return false;
                }
                else if (ch == '"') quoted = true;
                else if (ch != ',' && ch != ':')
                {
                    var match = Scalar.Match(json,i);
                    if (!match.Success) return false;
                    i += match.Length - 1;
                }
                comma = ch == ',';
            }
            return started && !quoted && depth == 0;
        }
    }
}
