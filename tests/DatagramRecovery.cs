using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void DatagramRecovery()
    {
        foreach (var code in new[] { SocketError.ConnectionReset, SocketError.ConnectionRefused,
            SocketError.HostUnreachable, SocketError.NetworkUnreachable, SocketError.HostDown,
            SocketError.TimedOut, SocketError.WouldBlock, SocketError.NoBufferSpaceAvailable })
            Check(DatagramErrors.Transient(code) && DatagramErrors.DroppableReceive(code),
                "transient UDP path error " + code);
        foreach (var code in new[] { SocketError.AccessDenied, SocketError.NotSocket,
            SocketError.AddressAlreadyInUse, SocketError.InvalidArgument })
            Check(!DatagramErrors.Transient(code) && !DatagramErrors.DroppableReceive(code),
                "surface configuration error " + code);
        Check(DatagramErrors.DroppableReceive(SocketError.MessageSize) &&
            !DatagramErrors.Transient(SocketError.MessageSize), "oversized inbound datagrams only");

        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback, 0);
        using var host = new PoseSession(key, 7, bind);
        using var guest = new PoseSession(key, 7, bind, host.LocalEndpoint);
        using var other = new UdpClient(bind);
        var oversized = new byte[8192];
        other.Send(oversized, oversized.Length, host.LocalEndpoint);
        guest.Publish(Frame(1, 10));
        Thread.Sleep(20);
        host.Pump(30);
        // Windows reports MessageSize. Other platforms can truncate the
        // datagram, which is then rejected by normal packet validation.
        Check(host.Dropped + host.Rejected == 1 && host.Tracks.ContainsKey(guest.LocalId),
            "one invalid datagram does not interrupt the next guest");
        Console.WriteLine("PASS transient UDP route errors and receive recovery");
    }
}
