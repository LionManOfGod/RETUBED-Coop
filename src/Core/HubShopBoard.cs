namespace RetubedCoop
{
    // One guest projection per Hub. Feed only complete order revisions.
    // Missing pages leave the previous view intact. The host can publish
    // unknown while preparing, then one immutable decision (including zero).
    internal sealed class HubShopBoard
    {
        internal uint? Mask { get; private set; }
        private bool failed;

        internal bool Accept(OrderCard[] rows,uint? shops)
        {
            if (failed || rows == null || (Mask.HasValue && shops != Mask))
            {
                failed = true;
                Mask = null;
                return false;
            }
            Mask = shops;
            return true;
        }
    }
}
