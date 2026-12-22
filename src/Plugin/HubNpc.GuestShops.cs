using Footlong;

namespace RetubedCoop
{
    internal sealed partial class HubNpc
    {
        internal sealed class GuestShops : ShopProjection
        {
            internal GuestShops(PoseSession session,HubManager hub) : base(session,hub,host:false) { }
        }
    }
}
