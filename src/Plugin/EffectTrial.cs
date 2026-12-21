using System;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Ballistics;
using Footlong.Ballistics.Content;
using Unity.Collections;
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
        private readonly string[] names = { "Ghost","Shield","Float","QuadDamage","InfiniteAmmo","Cleanse","Slowmo" };
        private readonly float gravity;
        private long started, grabbed, next;
        private int stage;
        private uint id;
        private TrackedPose initial, firingHand;
        private Interactable pistol;
        private uint gunId, observedShots;
        private long triggerAt, settledAt;
        private bool armed, damageChecked, sawSlow, hostSlowStarted;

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
            if (stage >= 4 && stage <= 5 && (gunId != 0 || stage == 5 || player.StatusEffects.HasEffect(CommonStatusEffects.InfiniteAmmo)))
                return GunPose(frame,now);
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

        private PoseFrame GunPose(PoseFrame frame,long now)
        {
            if (stage >= names.Length) return shared.Request(frame,false,false);
            var state = shared.States().FirstOrDefault(s => gunId == 0 ?
                shared.Catalog[s.Content].name == "M1911A1" && HandoffTrial.Equipped(s) : s.Id == gunId);
            if (state.Id == 0) return shared.Request(frame,false,false);
            if (gunId == 0)
            {
                firingHand = state.Pose;
                gunId = state.Id;
            }
            bool cleansed = !player.StatusEffects.HasEffect(CommonStatusEffects.InfiniteAmmo);
            var p = firingHand;
            var head = new TrackedPose(p.X-.3f,p.Y+.35f,p.Z+.25f,0,0,0,1);
            var left = new TrackedPose(p.X-.6f,p.Y,p.Z,0,0,0,1);
            bool pick = false;
            if (stage == 5 && !cleansed && now >= next)
            {
                var capsule = shared.States().FirstOrDefault(s => shared.Catalog[s.Content].name == "PowerupCapsule_Cleanse");
                if (capsule.Id != 0)
                {
                    if (id == 0) { id = capsule.Id; initial = capsule.Pose; }
                    left = initial;
                    pick = true;
                    if (capsule.Owner == session.LocalId && grabbed == 0) grabbed = now;
                }
            }
            bool firing = stage == 4 ? !cleansed && state.Shots < 2 : cleansed && state.Shots < 3;
            if (state.Owner != session.LocalId || !firing || state.Shots != observedShots)
            {
                triggerAt = 0;
                observedShots = state.Shots;
            }
            else if (triggerAt == 0) triggerAt = now+600;
            return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,left,p), pick,true,
                (byte)(pick && grabbed != 0 && now-grabbed > 500 ? 255 : 0),
                (byte)(triggerAt != 0 && now >= triggerAt ? 255 : 0));
        }

        private bool CheckGun(long now)
        {
            if (!guest && !armed)
            {
                var obj = HandoffTrial.TravelPistol(shared.Catalog,player.Head.position+Vector3.up*.3f+Vector3.right*.35f);
                var gun = obj.GetComponent<SelfLoadingFirearm>();
                gun.SetHammerCocked(true);
                gun.SetSafetyEngaged(false);
                pistol = obj.GetComponent<Interactable>();
                pistol.Rigidbody.useGravity = false;
                shared.Register(pistol);
                gunId = shared.LooseId(pistol);
                armed = true;
                return false;
            }
            if (gunId == 0) return false;
            var s = shared.States().FirstOrDefault(x => x.Id == gunId);
            uint count = stage == 4 ? 2u : 3u;
            if (s.Shots < count) return false;
            if (settledAt == 0) settledAt = now + 350;
            if (now < settledAt) return false;
            if (s.Shots != count || s.Rounds != (stage == 4 ? 3 : 2) || s.Chamber != ChamberState.Live)
                throw new InvalidOperationException($"Shot count={s.Shots} magazine={s.Rounds} chamber={s.Chamber}");
            Debug.Log($"[Effects] Verified pistol shots={s.Shots} rounds={s.Rounds} chamber={s.Chamber}");
            settledAt = 0;
            return true;
        }

        private bool quadCleared;

        private void VerifyDamage(RemoteTarget remote,int expected)
        {
            var manager = Ballistics.Instance.EntityManager;
            var projectile = manager.CreateEntity();
            try
            {
                manager.AddComponentData(projectile,new DamageSettings { DamageMultiplier = 1 });
                var source = player.GetDamageSource();
                manager.AddComponentData(projectile,new ProjectileSource { Source = source });
                using var events = new NativeArray<ProjectileEvent>(1,Allocator.Temp);
                var velocity = Vector3.forward * 300;
                var buffer = events;
                buffer[0] = new ProjectileEvent(projectile,velocity,velocity,Vector3.zero,.01f,.01f,.01f,default,default,0,default,0);
                var hit = new HitSummary(events);
                var guard = UnityEngine.Object.FindObjectsByType<SosigLink>(FindObjectsSortMode.None)
                    .First(link => link.Stats && link.LinkStats && link.LinkStats.LinkStats(link.linkIndex).integrityDamageMultiplier > 0);
                var stats = guard.LinkStats.LinkStats(guard.linkIndex);
                float Integrity() => DamageCalculator.CalculateBallisticSosigDamage(hit,guard.Stats,stats).integrityDamage;
                float baseline = Integrity();
                float normal = DamageCalculator.CalculateBallisticDamage(hit);
                float shell = DamageCalculator.CalculateBallisticDamageWithShell(hit);
                source.entity = remote.Id;
                manager.SetComponentData(projectile,new ProjectileSource { Source = source });
                float actual = DamageCalculator.CalculateBallisticDamage(hit);
                float armored = DamageCalculator.CalculateBallisticDamageWithShell(hit);
                float integrity = Integrity();
                if (!(baseline > 0 && Mathf.Approximately(integrity,baseline*expected) && normal > 0 && shell > 0 && Mathf.Approximately(actual,normal*expected) &&
                    Mathf.Approximately(armored,shell*expected)))
                    throw new InvalidOperationException($"Ballistics host={normal}/{shell} guest={actual}/{armored} integrity={baseline}/{integrity} expected={expected}");
                Debug.Log($"[Effects] Verified guest damage x{expected} host={normal} guest={actual} shell={armored} integrity={baseline}/{integrity}");
            }
            finally { manager.DestroyEntity(projectile); }
        }

        private bool CheckSlowdown(float expected)
        {
            float world = TimeManager.GameTimeScale, movement = TimeManager.LocomotionTimeScale;
            if (!sawSlow && Mathf.Approximately(world,expected) && Mathf.Approximately(movement,expected))
            {
                sawSlow = true;
                Debug.Log($"[Effects] Slowmo world={world} movement={movement}");
            }
            return sawSlow && Mathf.Approximately(world,1) && Mathf.Approximately(movement,1);
        }

        public bool Check(long now, RemoteTarget remote)
        {
            if (started == 0) started = now;
            if (now-started > 45000) throw new TimeoutException($"Effects trial stalled stage={stage} id={id} grabbed={grabbed}");
            if (now < next) return false;
            var effects = player.StatusEffects;
            float ratio = Singleton<Gravity>.I.GetPlayerGravity().magnitude / gravity;
            bool ghost = effects.HasEffect(CommonStatusEffects.Ghost);
            bool shield = effects.HasEffect(CommonStatusEffects.DamageResistance);
            bool floating = effects.HasEffect(CommonStatusEffects.LowGravity);
            bool unlimited = effects.HasEffect(CommonStatusEffects.InfiniteAmmo);
            bool quad = effects.HasEffect(CommonStatusEffects.QuadDamage);
            if (!guest && (quad || unlimited || ghost || shield || floating || !Mathf.Approximately(ratio,1)))
                throw new InvalidOperationException("Capsule affected host.");
            if (stage == names.Length)
            {
                if (guest && (quad || unlimited || ghost || shield || floating || !Mathf.Approximately(ratio,1))) return false;
                if (!guest && !hostSlowStarted)
                {
                    hostSlowStarted = true;
                    new SlowmoStatusEffect { InitialDuration = 2f, Magnitude = 2f }.Added(player);
                }
                if (!CheckSlowdown(.5f)) return false;
                Debug.Log("[Effects] PASS native host Slowmo and normal time restored");
                if (!guest && pistol) shared.ConsumeAssembly(pistol);
                Debug.Log("[Effects] PASS guest ghost, shield, gravity, quad damage, infinite ammo and cleanse");
                return true;
            }
            if (!guest && id == 0)
            {
                var def = ContentLoadManager.GetAssetsOfType<ItemDef>().First(x => x.name == "PowerupCapsule_" + names[stage]);
                var item = Items.SpawnItem(def,player.Head.position+Vector3.up*.3f,Quaternion.identity).GetComponent<Interactable>();
                if (stage == 6)
                    HarmonyLib.AccessTools.Field(typeof(PowerupCapsule),"statusEffectDuration")
                        .SetValue(item.GetComponent<PowerupCapsule>(), 3f);
                item.Rigidbody.useGravity = false;
                shared.Register(item);
                id = shared.LooseId(item);
                if (id == 0) throw new InvalidOperationException("Unregistered trial capsule.");
                return false;
            }
            if (guest)
            {
                if (id == 0 || grabbed == 0 || !shared.Retired(id)) return false;
                if (ghost != (stage < 5) || shield != (stage >= 1 && stage < 5) || floating != (stage >= 2 && stage < 5) || quad != (stage == 3 || stage == 4) || unlimited != (stage == 4)) return false;
                if (!Mathf.Approximately(ratio,floating ? .5f : 1)) return false;
            }
            else
            {
                if (shared.FindBody(id)) return false;
                var range = AISystem.Instance.EntityManager.GetComponentData<AIEntity>(remote.Id).MaxPerceivedRange;
                if (!remote.Active || (stage < 5 ? range != 0 : !float.IsPositiveInfinity(range))) return false;
                if (stage == 1 || (stage == 5 && settledAt == 0 && !damageChecked))
                {
                    if (stage == 5) damageChecked = true;
                    float hp = remote.Health;
                    remote.RecordHit(player.AIEntity,10);
                    float lost = hp - remote.Health;
                    if (Mathf.Abs(lost - (stage == 1 ? 1 : 10)) > .01f)
                        throw new InvalidOperationException($"Wrong shield damage {lost}");
                    Debug.Log($"[Effects] Damage={lost} range={range}");
                }
            }
            if (!guest && (stage == 3 || stage == 5 && settledAt == 0 && !quadCleared))
            {
                VerifyDamage(remote,stage == 3 ? 4 : 1);
                quadCleared = stage == 5;
            }
            if ((stage == 4 || stage == 5) && !CheckGun(now)) return false;
            if (stage == 6)
            {
                if (!CheckSlowdown(.25f)) return false;
                sawSlow = false;
                Debug.Log("[Effects] PASS shared Slowmo and normal time restored");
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
