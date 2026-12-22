using System;
using System.Net;
using RetubedCoop;

static partial class Program
{
    static void TailnetStatusChecks()
    {
        const string peer = "{\"TailscaleIPs\":[\"100.66.3.4\",\"fd7a:115c:a1e0::2\"],\"Online\":false}";
        const string valid = "{\"BackendState\":\"Running\",\"TailscaleIPs\":[\"100.64.0.1\",\"fd7a:115c:a1e0::1\"]," +
            "\"Self\":{\"HostName\":\"private-name,]\",\"TailscaleIPs\":[\"100.64.0.9\"]}," +
            "\"Peer\":{\"nodekey:one\":" + peer + ",\"nodekey:two\":{\"TailscaleIPs\":[\"100.127.255.255\",\"192.168.0.3\"]}," +
            "\"nodekey:repeat\":{\"TailscaleIPs\":[\"100.64.0.1\",\"100.66.3.4\"]}}}";
        Check(TailnetStatus.TryParse(valid + "\r\n",out var room,out var message) && message == null &&
            room.Bind.Equals(IPAddress.Parse("100.64.0.1")) && room.Allows(IPAddress.Parse("100.66.3.4")) &&
            room.Allows(IPAddress.Parse("100.127.255.255")) && !room.Allows(room.Bind) &&
            !room.Allows(IPAddress.Parse("192.168.0.3")) && !room.Allows(IPAddress.Parse("100.64.0.9")),
            "only unique private Peer addresses, excluding self, LAN and metadata");
        Check(room.Name(IPAddress.Parse("100.66.3.4")) == "Tailscale PC" && room.Peers.Length == 2,"unnamed peer");
        string named = valid.Replace("\"Online\":false","\"HostName\":\"Old PC\",\"DNSName\":\"den-<b>pc.tail1.ts.net.\"");
        Check(TailnetStatus.TryParse(named,out var labels,out _) && labels.Name(IPAddress.Parse("100.66.3.4")) == "den-bpc" &&
            TailnetStatus.TryParse(named.Replace("den-<b>pc",""),out labels,out _) &&
            labels.Name(IPAddress.Parse("100.66.3.4")) == "Old PC","peer names without markup");
        var last = new PrivateRoom(IPAddress.Parse("100.127.255.255"),"100.64.0.1");
        Check(room.Resolve(last.Code(12345),out var ip,out var selector) && selector == 12345 &&
            ip.Equals(last.Bind) && !room.Resolve(room.Code(12345),out _,out _),"tailnet keypad uses visible peers");
        void Reject(string input, string reason)
        {
            Check(!TailnetStatus.TryParse(input,out var result,out var error) && result == null &&
                !string.IsNullOrEmpty(error) && !error.Contains("100.") && !error.Contains("nodekey") &&
                !error.Contains("private-name"),"reject private network status: " + reason);
        }
        foreach (string status in new[] { "NeedsLogin", "Stopped", "Starting", "NoState", "NeedsMachineAuth", "" })
            Reject(valid.Replace("Running",status),"disabled or unavailable");
        foreach (string data in new[] { null, "", "{}", "[]", "null", "<!DOCTYPE root>", valid + valid,
            valid + " trailing", valid.Substring(0,valid.Length-1), valid.Replace("]}",",]}"),
            valid.Replace("Running\"", "Stopped\",\"BackendState\":\"Running\""),
            valid.Replace("nodekey:two","nodekey:one"), valid.Replace("\"Peer\"","\"Nodes\""),
            valid.Replace("100.64.0.1","100.128.0.1"), valid.Replace("100.64.0.1","100.63.255.255"),
            valid.Replace("fd7a:115c:a1e0::1","100.65.0.1"), valid.Replace("fd7a:115c:a1e0::1","100.64.0.1"),
            valid.Replace("100.66.3.4","100.66.3.999"), valid.Replace("100.66.3.4","100.066.3.4"),
            valid.Replace("100.66.3.4","100.66.3"), valid.Replace("100.66.3.4","100.66.3.4,100.64.0.9"),
            valid.Replace(peer,"false"), valid.Replace(peer,"{\"TailscaleIPs\":\"100.66.3.4\"}"),
            valid.Replace(peer,"{\"TailscaleIPs\":[1]}"), valid.Replace(peer,"{\"Other\":true}"),
            valid.Replace(peer,"{\"TailscaleIPs\":[],\"TailscaleIPs\":[\"100.66.3.4\"]}"),
            new string(' ',TailnetStatus.MaxCharacters) + valid })
            Reject(data,"invalid shape, address, ambiguity or size");
        const string prefix = "{\"BackendState\":\"Running\",\"TailscaleIPs\":[\"100.64.0.1\"],\"Peer\":";
        Check(!TailnetStatus.TryParse(prefix+"null}",out _,out var empty) &&
            empty=="No visible Tailscale peers.","Windows reports null for a new network");
        Check(!TailnetStatus.TryParse("{\"BackendState\":\"NeedsLogin\",\"TailscaleIPs\":null,\"Peer\":null}",
            out _,out var login) && login=="Connect Tailscale first.","signed out with no address");
        foreach (string nodes in new[] { "{}", "null", "[]", "{\"self\":{\"TailscaleIPs\":[\"100.64.0.1\"]}}",
            "{\"other\":{\"TailscaleIPs\":[\"192.168.0.3\",\"fd7a:115c:a1e0::2\"]}}" })
            Reject(prefix + nodes + "}","no eligible peers");
        foreach (string invalid in new[] { "NaN", "-Infinity", "01", "3e-", "+1", "1." })
            Reject(valid.Replace("\"Online\":false","\"Online\":" + invalid),"non-JSON metadata");
        var many = new System.Text.StringBuilder(prefix + "{");
        for (int i=0; i<600; i++)
        {
            if (i != 0) many.Append(',');
            many.Append("\"nodekey:").Append(i).Append("\":").Append(peer);
        }
        many.Append("},\"Stats\":[true,null,-3.25e+12,0,10]}");
        Check(TailnetStatus.TryParse(many.ToString(),out var large,out _) &&
            large.Allows(IPAddress.Parse("100.66.3.4")),"large status with repeated peer addresses and mixed metadata");
        Check(TailnetStatus.TryParse(valid,out _,out _),"failed reads do not poison next status");
    }
}
