using Footlong;

namespace RetubedCoop
{
    internal sealed partial class HubNpc
    {
        internal sealed class HostShops : ShopProjection
        {
            internal HostShops(HubManager hub) : base(hub,host:true) { }
        }
    }
}
