using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed class HealingTrial
    {
        private readonly PoseSession session;
        private readonly SharedItems shared;
        private readonly Player player;
        private readonly bool guest;
        private readonly ItemDef def;
        private readonly uint content;
        private uint id;
        private TrackedPose initial;
        private long started, grabbed, recovered, confirmed;
        private bool injured, isolated, hostUsed;
        private readonly bool eat = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_HEAL") == "mouth";

        public HealingTrial(PoseSession session, SharedItems shared, bool guest, Player player)
        {
            this.session = session;
            this.shared = shared;
            this.guest = guest;
            this.player = player;
            def = ContentLoadManager.GetAssetsOfType<ItemDef>().First(i => i.name == "PowerupCapsule_Health");
            if (!shared.Catalog.TryGetId(def,out content)) throw new InvalidOperationException("Missing health capsule.");
        }

        public PoseFrame Reach(PoseFrame frame,long now)
        {
            if (!injured || recovered != 0) return shared.Request(frame,false,false);
            foreach (var s in shared.States())
            {
                if (s.Content != content || (id != 0 && s.Id != id)) continue;
                if (id == 0) { id = s.Id; initial = s.Pose; }
                if (s.Owner == session.LocalId && grabbed == 0)
                {
                    grabbed = now;
                    Debug.Log("[Healing] Guest holding " + id);
                }
            }
            if (id == 0) return frame;
            var head = new TrackedPose(initial.X,initial.Y+.35f,initial.Z,0,0,0,1);
            bool use = grabbed != 0 && now-grabbed > 700;
            var hand = initial;
            if (eat && use)
            {
                var mouth = player.Head.InverseTransformPoint(player.Mouth.position);
                hand = new TrackedPose(head.X+mouth.x,head.Y+mouth.y,head.Z+mouth.z,0,0,0,1);
            }
            return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,initial,hand),
                false,true,0,(byte)(!eat && use ? 255 : 0));
        }

        public bool Check(long now, Squad.Member local, RemoteTarget remote)
        {
            if (started == 0)
            {
                started = now;
                if (!guest)
                {
                    local.Damage(local.Health - local.Maximum*.5f);
                    remote.Member.Damage(remote.Health - remote.Member.Maximum*.5f);
                }
            }
            if (now-started > 18000) throw new TimeoutException($"Health trial id={id} injured={injured} isolated={isolated} used={hostUsed}");
            float half = player.MaxHealth*.5f;
            float hostHp = guest ? session.HealthStates.Where(p => p.Key != session.LocalId)
                .Select(p => p.Value.Health).FirstOrDefault() : player.CurrentHealth;
            float guestHp = guest ? player.CurrentHealth : remote.Health;
            if (!injured)
            {
                if (guestHp != half || hostHp != half) return false;
                injured = true;
                if (!guest)
                {
                    var item = Items.SpawnItem(def,player.Head.position + Vector3.up*.3f,Quaternion.identity).GetComponent<Interactable>();
                    item.Rigidbody.useGravity = false;
                    shared.Register(item);
                    id = shared.LooseId(item);
                    if (id == 0) throw new InvalidOperationException("Unregistered capsule.");
                }
            }
            if (guestHp <= half || id == 0) return false;
            if (recovered == 0)
            {
                if (hostHp != half || (guest && (grabbed == 0 || now-grabbed < 700)))
                    throw new InvalidOperationException("Unexpected heal recipient or timing.");
                recovered = now;
                Debug.Log($"[Healing] Guest healed to {guestHp} host={hostHp}");
            }
            if ((guest && !shared.Retired(id)) || shared.States().Any(s => s.Id == id)) return false;
            isolated = true;
            if (!guest && !hostUsed && now-recovered > 1500)
            {
                if (local.Health != half) throw new InvalidOperationException("Guest capsule healed host.");
                var capsule = Items.SpawnItem(def,player.Head.position + Vector3.up*.3f,Quaternion.identity)
                    .GetComponent<PowerupCapsule>();
                capsule.debug_crushOnNextUpdate = true;
                hostUsed = true;
            }
            if (hostHp <= half || (!guest && !hostUsed)) return false;
            if (confirmed == 0) confirmed = now;
            if (now-confirmed < 650) return false;
            Debug.Log($"[Healing] PASS guest capsule consumed once and native host healing persisted host={hostHp} guest={guestHp}");
            return true;
        }
    }
}
