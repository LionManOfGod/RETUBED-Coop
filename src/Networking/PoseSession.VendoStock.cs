using System;
using System.Collections.Generic;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        internal const int MaxVendos = 64;
        private readonly Dictionary<uint,VendoStock> vendoStocks = new();
        private readonly byte[] vendoPacket = new byte[VendoStock.Maximum];
        private event Action<VendoStock> vendoListeners;

        // A first update can arrive in the same receive batch as Play, before
        // the scene installs its listener. Replay only to the new subscriber.
        internal event Action<VendoStock> VendoStockReceived
        {
            add
            {
                if (host != null && Playing && !Sandbox)
                    foreach (var stock in vendoStocks.Values) value?.Invoke(stock);
                vendoListeners += value;
            }
            remove => vendoListeners -= value;
        }

        internal void ClearVendoStock() => vendoStocks.Clear();

        internal void PublishVendoStock(VendoStock stock)
        {
            if (host != null || !Playing || Sandbox || stock == null) return;
            if (vendoStocks.TryGetValue(stock.Station,out var prior))
            {
                if (stock.Ports.Count != prior.Ports.Count || unchecked((int)(stock.Revision-prior.Revision)) < 0)
                    return;
                // An equal revision retransmits the original immutable snapshot.
                if (stock.Revision == prior.Revision) stock = prior;
            }
            else if (vendoStocks.Count >= MaxVendos) return;
            vendoStocks[stock.Station] = stock;
            PosePacket.WriteHeader(vendoPacket,session,room,64,LocalId);
            Broadcast(vendoPacket,0,stock.Write(vendoPacket));
        }

        private bool ReceiveVendoStock(int length)
        {
            if (host == null || !Playing || Sandbox || length < 42 || length > VendoStock.Maximum ||
                !PosePacket.ReadHeader(incoming,length,session,room,64,length,out var sender) ||
                sender != leader) return false;
            uint station = PosePacket.Read(incoming,32);
            if (vendoStocks.TryGetValue(station,out var prior))
            {
                uint revision = PosePacket.Read(incoming,36);
                if (revision == 0 || incoming[40] != prior.Ports.Count) return false;
                if (revision == prior.Revision)
                {
                    if (length != prior.Length) return false;
                    prior.Write(vendoPacket);
                    for (int i = 32; i < length; i++)
                        if (incoming[i] != vendoPacket[i]) return false;
                    return true;
                }
                if (unchecked((int)(revision-prior.Revision)) < 0) return false;
            }
            else if (vendoStocks.Count >= MaxVendos) return false;
            var stock = VendoStock.Read(incoming,length);
            if (stock == null) return false;
            vendoStocks[station] = stock;
            vendoListeners?.Invoke(stock);
            return true;
        }
    }
}
