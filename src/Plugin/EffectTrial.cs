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
    internal sealed class HammerImpact : MonoBehaviour, IGetBluntHit
    {
        internal Rigidbody Expected;
        internal Unity.Entities.Entity Shooter;
        internal float Strength;

        public void BluntHit(BluntHitSummary summary)
        {
            if (summary.rigidbody == Expected && summary.source.entity == Shooter)
                Strength = Mathf.Max(Strength,summary.strength);
        }
    }

    internal sealed class EffectTrial
    {
        private readonly PoseSession session;
        private readonly SharedItems shared;
        private readonly Player player;
        private readonly bool guest;
        private readonly string[] names = { "Ghost","Shield","Float","QuadDamage","MuscleMeat","InfiniteAmmo","Cleanse","Slowmo" };
        private readonly float gravity;
        private long started, grabbed, next;
        private int stage;
        private uint id;
        private TrackedPose initial, firingHand;
        private Interactable pistol, hammer;
        private uint hammerId;
        private HammerImpact impact;
        private long impactStarted, hammerGrip, hammerSeen;
        private bool heldHit, thrownHit, caught;
        private TrackedPose hammerPose;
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
            if (stage == 4 && id != 0 && shared.Retired(id) && player.StatusEffects.HasEffect(CommonStatusEffects.MuscleMeat))
            {
                if (hammerId == 0)
                {
                    var h = shared.States().FirstOrDefault(s => s.Id > id && shared.Catalog[s.Content].name == "Hammer");
                    hammerId = h.Id;
                    hammerPose = h.Pose;
                }
                // The hand that used the capsule must open before it can take something else.
                if (hammerId != 0 && hammerSeen == 0) hammerSeen = now;
                if (hammerId == 0 || shared.Retired(hammerId) || now-hammerSeen < 300) return shared.Request(frame,false,false);
                var eye = new TrackedPose(hammerPose.X,hammerPose.Y+.35f,hammerPose.Z,0,0,0,1);
                if (hammerGrip == 0 && shared.States().Any(s => s.Id == hammerId && s.Owner == session.LocalId))
                    hammerGrip = now;
                long elapsed = hammerGrip == 0 ? 0 : now - hammerGrip;
                float x = hammerPose.X + Mathf.Clamp01((elapsed - 1200) / 350f) * .42f;
                var hand = new TrackedPose(x,hammerPose.Y,hammerPose.Z,0,0,0,1);
                return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,eye,hammerPose,hand),
                    false,elapsed < 1550);
            }
            if (stage >= 5 && stage <= 6 && (gunId != 0 || stage == 6 || player.StatusEffects.HasEffect(CommonStatusEffects.InfiniteAmmo)))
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
            if (stage == 6 && !cleansed && now >= next)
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
            bool firing = stage == 5 ? !cleansed && state.Shots < 2 : cleansed && state.Shots < 3;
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
            uint count = stage == 5 ? 2u : 3u;
            if (s.Shots < count) return false;
            if (settledAt == 0) settledAt = now + 350;
            if (now < settledAt) return false;
            if (s.Shots != count || s.Rounds != (stage == 5 ? 3 : 2) || s.Chamber != ChamberState.Live)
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

        private bool CheckHammer(RemoteTarget remote,long now)
        {
            if (guest) return hammerId != 0 && shared.Retired(hammerId);
            if (!hammer)
            {
                hammer = Items.SpawnItem(shared.Catalog.TrialItem("extref://footlong.base/Hammer"),
                    player.Head.position+Vector3.up*.3f,Quaternion.identity).GetComponent<Interactable>();
                hammer.Rigidbody.useGravity = false;
                shared.Register(hammer);
                hammerId = shared.LooseId(hammer);
                if (hammerId == 0) throw new InvalidOperationException("No shared test hammer.");
                return false;
            }
            if (heldHit) return CheckThrow(remote,now);
            if (shared.CurrentHolder(hammer,now) == 0) return false;
            var weapon = hammer.GetComponentInChildren<MeleeWeapon>();
            var args = new object[]{ hammer.GetComponentInChildren<Collider>(),0f,0f };
            HarmonyLib.AccessTools.Method(typeof(MeleeWeapon),"GetBluntDamageMultiplier").Invoke(weapon,args);
            if (!weapon.IsBeingUsedByPlayer() || weapon.GetDamageSource().entity != remote.Id ||
                remote.Muscle <= 1 || !Mathf.Approximately((float)args[2],remote.Muscle))
                throw new InvalidOperationException($"Wrong guest hammer impulse={args[2]} strength={remote.Muscle}");
            if (!impact)
            {
                // Send a disposable dynamic body into the held hammer. Let the
                // game's actual collision handler supply strength and author.
                var shape = hammer.GetComponentsInChildren<Collider>().First(c => c.enabled && !c.isTrigger);
                var obj = new GameObject("Co-op hammer impact test");
                var from = shape.bounds.center + Vector3.up * (shape.bounds.extents.y + .12f);
                obj.transform.position = from;
                obj.AddComponent<SphereCollider>().radius = .05f;
                var rb = obj.AddComponent<Rigidbody>();
                rb.useGravity = false;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                rb.linearVelocity = Vector3.down * 3;
                impact = obj.AddComponent<HammerImpact>();
                impact.Expected = hammer.Rigidbody;
                impact.Shooter = remote.Id;
                impactStarted = now;
                UnityEngine.Object.Destroy(obj,3f);
                return false;
            }
            if (impact.Strength <= 0)
            {
                if (now - impactStarted > 2000) throw new InvalidOperationException("No credited hammer collision.");
                return false;
            }
            Debug.Log($"[Effects] PASS physical hammer hit strength={impact.Strength}");
            UnityEngine.Object.Destroy(impact.gameObject);
            Debug.Log($"[Effects] PASS guest hammer attribution and impulse={args[2]}");
            heldHit = true;
            impact = null;
            return false;
        }

        private bool CheckThrow(RemoteTarget remote,long now)
        {
            var weapon = hammer.GetComponentInChildren<MeleeWeapon>();
            if (caught)
            {
                if (!hammer.Root.IsBeingHeld || weapon.GetDamageSource().entity != player.AIEntity)
                    throw new InvalidOperationException("Host pickup retained guest credit.");
                var hand = hammer.Root.MainHoldingHand;
                var collider = hand.collider;
                try { hand.collider = null; hammer.Root.ForceDrop(); }
                finally { hand.collider = collider; }
                if (weapon.GetDamageSource().entity == remote.Id)
                    throw new InvalidOperationException("Guest credit returned after host drop.");
                Debug.Log("[Effects] PASS host pickup and drop cleared thrower");
                shared.ConsumeAssembly(hammer);
                return true;
            }
            if (hammer.Rigidbody.isKinematic) return false;
            if (!impact && !thrownHit)
            {
                var rb = hammer.Rigidbody;
                var velocity = rb.linearVelocity;
                if (velocity.magnitude < .6f || weapon.GetDamageSource().entity != remote.Id)
                    throw new InvalidOperationException($"Uncredited or stationary throw velocity={velocity}");
                var shape = hammer.GetComponentsInChildren<Collider>().First(c => c.enabled && !c.isTrigger);
                var direction = velocity.normalized;
                var edge = shape.ClosestPoint(shape.bounds.center + direction);
                var obj = new GameObject("Co-op thrown hammer target");
                obj.transform.position = edge + direction * .12f;
                obj.AddComponent<SphereCollider>().radius = .065f;
                var target = obj.AddComponent<Rigidbody>();
                target.useGravity = false;
                target.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                impact = obj.AddComponent<HammerImpact>();
                impact.Expected = rb;
                impact.Shooter = remote.Id;
                impactStarted = now;
                UnityEngine.Object.Destroy(obj,3);
                Debug.Log($"[Effects] Released guest hammer speed={velocity.magnitude}");
                return false;
            }
            if (impact.Strength <= 0)
            {
                if (now - impactStarted > 2000) throw new InvalidOperationException("No credited thrown hammer hit.");
                return false;
            }
            Debug.Log($"[Effects] PASS thrown hammer hit strength={impact.Strength}");
            thrownHit = true;
            UnityEngine.Object.Destroy(impact.gameObject);
            hammer.Root.disableHandlingAudio.Set(3);
            player.RightInteractionHand.ForceGrab(hammer.Root);
            player.RightInteractionHand.doNotDrop.Set(2);
            caught = true;
            return false;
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

        private string Hammer()
        {
            var state = shared.States().FirstOrDefault(s => s.Id == hammerId);
            var head = player.Head.position;
            return $"state={state.Id} owner={state.Owner} at={state.Pose.X:F2},{state.Pose.Y:F2},{state.Pose.Z:F2} head={head} retired={shared.Retired(hammerId)} effects={player.StatusEffects.HasEffect(CommonStatusEffects.MuscleMeat)}";
        }

        public bool Check(long now, RemoteTarget remote)
        {
            if (started == 0) started = now;
            if (now-started > 45000) throw new TimeoutException($"Effects trial stalled stage={stage} id={id} grabbed={grabbed} hammer={hammerId}/{hammerPose.X:F2},{hammerPose.Y:F2},{hammerPose.Z:F2} grip={hammerGrip} hit={heldHit} caught={caught} {Hammer()}");
            if (now < next) return false;
            var effects = player.StatusEffects;
            float ratio = Singleton<Gravity>.I.GetPlayerGravity().magnitude / gravity;
            bool ghost = effects.HasEffect(CommonStatusEffects.Ghost);
            bool shield = effects.HasEffect(CommonStatusEffects.DamageResistance);
            bool floating = effects.HasEffect(CommonStatusEffects.LowGravity);
            bool unlimited = effects.HasEffect(CommonStatusEffects.InfiniteAmmo);
            bool muscle = effects.HasEffect(CommonStatusEffects.MuscleMeat);
            bool quad = effects.HasEffect(CommonStatusEffects.QuadDamage);
            if (!guest && (muscle || quad || unlimited || ghost || shield || floating || !Mathf.Approximately(ratio,1)))
                throw new InvalidOperationException($"Capsule affected host. muscle={muscle} quad={quad} ammo={unlimited} ghost={ghost} shield={shield} low={floating} gravity={ratio}");
            if (stage == names.Length)
            {
                if (guest && (muscle || quad || unlimited || ghost || shield || floating || !Mathf.Approximately(ratio,1))) return false;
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
                if (stage == 7)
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
                if (ghost != (stage < 6) || shield != (stage >= 1 && stage < 6) || floating != (stage >= 2 && stage < 6) || muscle != (stage == 4 || stage == 5) || quad != (stage >= 3 && stage <= 5) || unlimited != (stage == 5)) return false;
                if (!Mathf.Approximately(ratio,floating ? .5f : 1)) return false;
            }
            else
            {
                if (shared.FindBody(id)) return false;
                var range = AISystem.Instance.EntityManager.GetComponentData<AIEntity>(remote.Id).MaxPerceivedRange;
                if (!remote.Active || (stage < 6 ? range != 0 : !float.IsPositiveInfinity(range))) return false;
                if (stage == 1 || (stage == 6 && settledAt == 0 && !damageChecked))
                {
                    if (stage == 6) damageChecked = true;
                    float hp = remote.Health;
                    remote.RecordHit(player.AIEntity,10);
                    float lost = hp - remote.Health;
                    if (Mathf.Abs(lost - (stage == 1 ? 1 : 10)) > .01f)
                        throw new InvalidOperationException($"Wrong shield damage {lost}");
                    Debug.Log($"[Effects] Damage={lost} range={range}");
                }
            }
            if (!guest && (stage == 3 || stage == 6 && settledAt == 0 && !quadCleared))
            {
                VerifyDamage(remote,stage == 3 ? 4 : 1);
                quadCleared = stage == 6;
            }
            if (stage == 4 && !CheckHammer(remote,now)) return false;
            if (stage == 5 || stage == 6)
            {
                if (!CheckGun(now)) return false;
                if (!guest)
                {
                    var gun = pistol.GetComponent<SelfLoadingFirearm>();
                    float magnitude = remote.Muscle;
                    float actual = (float)HarmonyLib.AccessTools.Method(typeof(Recoil),"GetMuscleMeatStrength")
                        .Invoke(gun.Recoil,null);
                    var speed = SharedItems.ReleaseVelocity(Vector3.forward * 12f,magnitude).magnitude;
                    if (SharedTriggers.Holder(gun) != remote || (stage == 5 ? magnitude <= 1 : magnitude != 0) ||
                        !Mathf.Approximately(actual,Mathf.Clamp01(magnitude/6)) ||
                        !Mathf.Approximately(speed,8*Mathf.Sqrt(Mathf.Max(magnitude,1))))
                        throw new InvalidOperationException($"Muscle Meat mismatch strength={magnitude} recoil={actual} throw={speed}");
                    Debug.Log($"[Effects] Verified guest strength={magnitude} recoil={actual} throw={speed}");
                }
            }
            if (stage == 7)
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
