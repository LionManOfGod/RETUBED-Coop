using Footlong;

namespace RetubedCoop
{
    internal sealed partial class HubNpc
    {
        internal sealed class GuestShops : ShopProjection
        {
            internal GuestShops(HubManager hub) : base(hub,host:false) { }
        }
    }
}
