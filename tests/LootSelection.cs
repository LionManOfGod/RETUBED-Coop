using RetubedCoop;

static partial class Program
{
    static void LootSelection()
    {
        // With 30 generated bodies, the restored Hub pistol arrived as view 31.
        Check(!FacilityLootCandidate.Eligible(31,30,0),"exclude carried pistol despite arriving first");
        Check(FacilityLootCandidate.Eligible(30,30,0),"last generated item is eligible");
        Check(FacilityLootCandidate.Eligible(1,1,0),"single generated item is eligible");
        Check(FacilityLootCandidate.Eligible(15,30,0),"unowned interior loot is eligible");
        Check(!FacilityLootCandidate.Eligible(0,30,0),"empty item ID is never loot");
        Check(!FacilityLootCandidate.Eligible(1,0,0),"no generated items");
        Check(!FacilityLootCandidate.Eligible(1,-1,0),"negative count cannot wrap to a large range");
        Check(!FacilityLootCandidate.Eligible(uint.MaxValue,30,0),"large item ID cannot wrap into range");
        Check(!FacilityLootCandidate.Eligible(1,30,1),"owned loot cannot be requested");
        Check(!FacilityLootCandidate.Eligible(30,30,1UL << 32),"preserve high owner bits at the boundary");
    }
}
