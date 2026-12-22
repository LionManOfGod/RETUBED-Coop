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

        internal bool Claim(object session,bool host)
        {
            if (session == null || !Neutral) return false;
            owner = session;
            role = host;
            return true;
        }

        internal bool Close(object session)
        {
            if (session == null || !ReferenceEquals(owner,session)) return false;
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
