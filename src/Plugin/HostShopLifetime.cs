using Footlong;

namespace RetubedCoop
{
    internal static class HostShopLifetime
    {
        private static bool Installed => HubShopRuntime.Installed(true);
        internal static bool Pending => Installed && HubShopRuntime.Pending;
        internal static bool Faulted => Installed && HubShopRuntime.Faulted;
        internal static void Install() => HubShopRuntime.Install(true);
        internal static bool Ready(Store shop) => Installed && HubShopRuntime.Ready(shop);
        internal static bool Idle(StoreCheckOut till) => Installed && HubShopRuntime.Idle(till);
        internal static bool Bind(HubNpc.HostShops view,int scene) => Installed && HubShopRuntime.Bind(view,scene);
        internal static bool Retire() => !Installed || HubShopRuntime.Retire();
        internal static void Dispose() { if (Installed) HubShopRuntime.Dispose(); }
        internal static bool ReadyForSales => HubShopRuntime.ReadyForSales;
        internal static bool AllowsCheckout(Store shop) => HubShopRuntime.AllowsCheckout(shop);
        internal static void AdmitSales() => HubShopRuntime.AdmitSales();
    }
}
