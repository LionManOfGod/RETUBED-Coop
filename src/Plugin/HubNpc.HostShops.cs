using Footlong;

namespace RetubedCoop
{
    internal sealed partial class HubNpc
    {
        internal sealed class HostShops : ShopProjection
        {
            internal HostShops(PoseSession session,HubManager hub) : base(session,hub,host:true) { }
        }
    }
}
