using System;
using System.Net;
using System.Net.Sockets;

namespace RetubedCoop
{
    internal enum Arrival { None, Dropped, Packet }

    // Carries datagrams for a room. They may be lost, repeated or reordered. Players are told
    // apart by endpoint, so a service without addresses has to make up one for each player.
    internal interface IDatagramLink : IDisposable
    {
        IPEndPoint Local { get; }
        // False when this one was lost to a passing fault.
        bool TrySend(byte[] data, int length, IPEndPoint target);
        Arrival Take(byte[] buffer, out int length, out IPEndPoint source);
        // A fresh link beside this one, or null.
        IDatagramLink Reopen();
    }

    internal sealed class UdpLink : Socket, IDatagramLink
    {
        internal UdpLink(IPEndPoint bind, bool broadcast = false) : base(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)
        {
            try
            {
                Blocking = false;
                EnableBroadcast = broadcast;
                // The game stops for a moment while it loads. What arrives in that time has to wait here.
                ReceiveBufferSize = 1 << 20;
                Bind(bind);
            }
            catch { Dispose(); throw; }
        }

        public IPEndPoint Local => (IPEndPoint)LocalEndPoint;

        public bool TrySend(byte[] data, int length, IPEndPoint target)
        {
            try { SendTo(data, length, SocketFlags.None, target); return true; }
            catch (SocketException error) when (DatagramErrors.Transient(error.SocketErrorCode)) { return false; }
        }

        public Arrival Take(byte[] buffer, out int length, out IPEndPoint source)
        {
            length = 0;
            source = null;
            if (!Poll(0, SelectMode.SelectRead)) return Arrival.None;
            EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
            try { length = ReceiveFrom(buffer, ref sender); }
            catch (SocketException error) when (DatagramErrors.DroppableReceive(error.SocketErrorCode)) { return Arrival.Dropped; }
            source = (IPEndPoint)sender;
            return Arrival.Packet;
        }

        public IDatagramLink Reopen()
        {
            try { return new UdpLink(new IPEndPoint(Local.Address, 0)); }
            catch (SocketException) { return null; }
        }
    }
}
