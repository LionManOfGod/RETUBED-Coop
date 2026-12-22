namespace RetubedCoop
{
    // Observer lifetime spans several Hub sessions. Keep the old direction
    // until every native callback and template has retired. Do not retain the
    // disposed networking object during a delayed cleanup.
    internal sealed class HubShopRole
    {
        private object owner;
        private bool? role;
        internal bool Closing { get; private set; }
        internal bool Neutral => !role.HasValue;
        internal bool IsHost => role == true;
        internal bool Matches(bool host) => role == host;
        // One projection may outlive its connection during retirement. Keep
        // a separate token so a stale view cannot bind to a later same-role join.
        internal object Stamp { get; private set; }
        internal bool Owns(object session,bool host) =>
            session != null && ReferenceEquals(owner,session) && role == host && !Closing;

        internal bool Claim(object session,bool host)
        {
            if (session == null || !Neutral) return false;
            Stamp = new object();
            owner = session;
            role = host;
            return true;
        }

        internal bool Close(object session)
        {
            if (session == null || !ReferenceEquals(owner,session)) return false;
            Stamp = null;
            owner = null;
            Closing = true;
            return true;
        }

        internal bool Finish(bool retired,bool drained,bool faulted)
        {
            if (!Closing || !retired || !drained || faulted) return false;
            role = null;
            Closing = false;
            return true;
        }
    }
}
