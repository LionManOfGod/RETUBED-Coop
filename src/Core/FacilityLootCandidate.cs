namespace RetubedCoop
{
    // The smoke trial must never treat a later carry or vending registration
    // as evidence of a generated drop. Host validation remains authoritative.
    internal static class FacilityLootCandidate
    {
        internal static bool Eligible(uint id, int count, ulong owner) =>
            id != 0 && id <= count && owner == 0;
    }
}
