using System.Net.Sockets;

namespace RetubedCoop
{
    internal static class DatagramErrors
    {
        // UDP can report a prior datagram's ICMP failure on a later send
        // or receive. One temporarily unreachable peer must not take down
        // the host's socket for the rest of the party.
        internal static bool Transient(SocketError code) =>
            code == SocketError.WouldBlock || code == SocketError.NoBufferSpaceAvailable ||
            code == SocketError.ConnectionReset || code == SocketError.ConnectionRefused ||
            code == SocketError.HostUnreachable || code == SocketError.NetworkUnreachable ||
            code == SocketError.HostDown || code == SocketError.TimedOut;

        internal static bool DroppableReceive(SocketError code) =>
            code == SocketError.MessageSize || Transient(code);
    }
}
