using System;
using System.Collections.Generic;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        // Local to the host. Bind a panel pull to the actual Hub streams,
        // including their profile identities, before the native grinder moves.
        internal sealed class PanelParty
        {
            private readonly PoseSession session;
            private readonly Dictionary<ulong,Guid> members = new();

            private PanelParty(PoseSession owner) => session = owner;

            internal static PanelParty Capture(PoseSession owner)
            {
                if (!owner.CampaignEnabled || owner.host != null || owner.CampaignSeed.HasValue ||
                    owner.routes.Count == 0 || !owner.profiles.ContainsKey(owner.LocalId)) return null;
                var result = new PanelParty(owner);
                foreach (ulong id in owner.routes.Keys)
                {
                    if (!owner.profiles.TryGetValue(id,out var profile)) return null;
                    result.members.Add(id,profile);
                }
                return result;
            }

            private bool resolved;

            // Only a paid selection supplies the host wallet. A stale second
            // callback cannot release a later reservation.
            internal bool Dispatch(Wallets reserved)
            {
                if (resolved) return false;
                resolved = true;
                if (Current()) return true;
                reserved?.Cancel(session.LocalId);
                return false;
            }

            // Only committed Pump decisions count. A quiet interval during
            // a grinder animation is not evidence of a disconnection.
            internal bool Current()
            {
                if (session.CampaignSeed.HasValue || session.routes.Count != members.Count) return false;
                foreach (var pair in members)
                    if (!session.routes.ContainsKey(pair.Key) ||
                        !session.profiles.TryGetValue(pair.Key,out var owner) || owner != pair.Value)
                        return false;
                return true;
            }
        }
    }
}
