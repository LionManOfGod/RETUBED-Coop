using System;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed class EffectTrial
    {
        private readonly PoseSession session;
        private readonly SharedItems shared;
        private readonly Player player;
        private readonly bool guest;
        private readonly string[] names = { "Ghost","Shield","Float","Cleanse" };
        private readonly float gravity;
        private long started, grabbed, next;
        private int stage;
        private uint id;
        private TrackedPose initial;

        public EffectTrial(PoseSession session,SharedItems shared,bool guest,Player player)
        {
            this.session = session;
            this.shared = shared;
            this.guest = guest;
            this.player = player;
            gravity = Singleton<Gravity>.I.GetPlayerGravity().magnitude;
            if (gravity <= 0) throw new InvalidOperationException("No gravity for capsule trial.");
        }

        public PoseFrame Reach(PoseFrame frame,long now)
        {
            if (now < next || stage == names.Length) return shared.Request(frame,false,false);
            foreach (var s in shared.States())
            {
                if (id == 0 && shared.Catalog[s.Content].name == "PowerupCapsule_" + names[stage])
                {
                    initial = s.Pose;
                    id = s.Id;
                }
                if (id == s.Id && s.Owner == session.LocalId && grabbed == 0) grabbed = now;
            }
            if (id == 0 || shared.Retired(id)) return shared.Request(frame,false,false);
            var head = new TrackedPose(initial.X,initial.Y+.35f,initial.Z,0,0,0,1);
            return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,initial,initial),
                false,true,0,(byte)(grabbed > 0 && now-grabbed > 500 ? 255 : 0));
        }

        public bool Check(long now, RemoteTarget remote)
        {
            if (started == 0) started = now;
            if (now-started > 25000) throw new TimeoutException($"Effects trial stalled stage={stage} id={id} grabbed={grabbed}");
            if (now < next) return false;
            var effects = player.StatusEffects;
            float ratio = Singleton<Gravity>.I.GetPlayerGravity().magnitude / gravity;
            bool ghost = effects.HasEffect(CommonStatusEffects.Ghost);
            bool shield = effects.HasEffect(CommonStatusEffects.DamageResistance);
            bool floating = effects.HasEffect(CommonStatusEffects.LowGravity);
            if (!guest && (ghost || shield || floating || !Mathf.Approximately(ratio,1)))
                throw new InvalidOperationException("Capsule affected host.");
            if (stage == names.Length)
            {
                if (guest && (ghost || shield || floating || !Mathf.Approximately(ratio,1))) return false;
                Debug.Log("[Effects] PASS guest ghost, shield, gravity and cleanse");
                return true;
            }
            if (!guest && id == 0)
            {
                var def = ContentLoadManager.GetAssetsOfType<ItemDef>().First(x => x.name == "PowerupCapsule_" + names[stage]);
                var item = Items.SpawnItem(def,player.Head.position+Vector3.up*.3f,Quaternion.identity).GetComponent<Interactable>();
                item.Rigidbody.useGravity = false;
                shared.Register(item);
                id = shared.LooseId(item);
                if (id == 0) throw new InvalidOperationException("Unregistered trial capsule.");
                return false;
            }
            if (guest)
            {
                if (id == 0 || grabbed == 0 || !shared.Retired(id)) return false;
                if (ghost != (stage < 3) || shield != (stage == 1 || stage == 2) || floating != (stage == 2)) return false;
                if (!Mathf.Approximately(ratio,stage == 2 ? .5f : 1)) return false;
            }
            else
            {
                if (shared.FindBody(id)) return false;
                var range = AISystem.Instance.EntityManager.GetComponentData<AIEntity>(remote.Id).MaxPerceivedRange;
                if (!remote.Active || (stage < 3 ? range != 0 : !float.IsPositiveInfinity(range))) return false;
                if (stage == 1 || stage == 3)
                {
                    float hp = remote.Health;
                    remote.RecordHit(player.AIEntity,10);
                    float lost = hp - remote.Health;
                    if (Mathf.Abs(lost - (stage == 1 ? 1 : 10)) > .01f)
                        throw new InvalidOperationException($"Wrong shield damage {lost}");
                    Debug.Log($"[Effects] Damage={lost} range={range}");
                }
            }
            Debug.Log($"[Effects] Verified {names[stage]} id={id} gravity={ratio}");
            next = now + 700;
            stage++;
            id = 0;
            grabbed = 0;
            return false;
        }
    }
}
