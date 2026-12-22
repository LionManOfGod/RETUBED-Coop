using Footlong;

namespace RetubedCoop
{
    internal static class GuestShopLifetime
    {
        private static bool Installed => HubShopRuntime.Installed(false);
        internal static bool Pending => Installed && HubShopRuntime.Pending;
        internal static bool Faulted => Installed && HubShopRuntime.Faulted;
        internal static void Install() => HubShopRuntime.Install(false);
        internal static bool Ready(Store shop) => Installed && HubShopRuntime.Ready(shop);
        internal static bool Idle(StoreCheckOut till) => Installed && HubShopRuntime.Idle(till);
        internal static bool Bind(HubNpc.GuestShops view,int scene) => Installed && HubShopRuntime.Bind(view,scene);
        internal static bool Retire() => !Installed || HubShopRuntime.Retire();
        internal static void Dispose() { if (Installed) HubShopRuntime.Dispose(); }
    }
}
