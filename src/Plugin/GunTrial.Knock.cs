using System;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.Damage;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // The same hammer flies at two enemies, once in the host's game and once in the
    // guest's. Both must fly as far. Then the players hit each other, and an enemy both.
    internal sealed partial class GunTrial
    {
        private readonly bool knocks = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUNS") == "knock";
        private Vector3 middleAt;
        private float topSpeed, ownSpeed, ownWay, guestWay;
        private int swings;
        private long hurtAt;
        private float health;
        private FirearmBase shooter;
        private Vector3 stood;

        // What the physics itself says the hammer gave the enemy.
        private sealed class Probe : MonoBehaviour
        {
            internal static float Push, Met, Mass;
            private void OnCollisionEnter(Collision hit)
            {
                if (Push > 0 || !hit.collider.GetComponentInParent<SosigLink>()) return;
                Push = Mathf.Abs(Vector3.Dot(hit.impulse, hit.GetContact(0).normal));
                Met = Mathf.Abs(Vector3.Dot(hit.relativeVelocity, hit.GetContact(0).normal));
                Mass = 1 / Impact.Give(GetComponent<Rigidbody>(), hit.GetContact(0).point, hit.GetContact(0).normal);
            }
        }

        private Sosig Spare(Vector3 at)
        {
            var manager = Singleton<AIManager>.I;
            var source = manager.sosigs.First(a => a && a.isActiveAndEnabled && a.profile && a.body && a.team != AIManager.Team.Friendly);
            var made = manager.SpawnSosig(source.profile, at, Quaternion.identity, AIManager.Team.Hostile, true, 77);
            made.brain.enabled = false;
            return made;
        }

        // The middle of the whole body, and how fast it goes.
        private static Vector3 Balance(Sosig actor, out Vector3 speed)
        {
            Vector3 at = default;
            speed = default;
            float mass = 0;
            foreach (var link in actor.body.links)
            {
                var body = link ? link.rigidbody : null;
                if (!body) continue;
                at += body.worldCenterOfMass * body.mass;
                speed += body.linearVelocity * body.mass;
                mass += body.mass;
            }
            speed /= mass;
            return at / mass;
        }

        private float Aside(Transform part) => Vector3.ProjectOnPlane(part.position - Lane, Vector3.up).magnitude + (Mathf.Abs(part.position.y - Lane.y) > 2 ? 100 : 0);
        private Vector3 Lane => basePoint + new Vector3(0, -1.1f, 1.6f);

        private void Fly(Vector3 target, long now)
        {
            if (!club)
            {
                club = Items.SpawnItem(Named(Club), target + Vector3.up, Quaternion.identity).GetComponent<Interactable>();
                club.Rigidbody.useGravity = false;
                if (!guest) club.gameObject.AddComponent<Probe>();
            }
            club.transform.position = club.Rigidbody.position = target - Vector3.forward * .7f;
            club.transform.rotation = club.Rigidbody.rotation = Quaternion.identity;
            club.Rigidbody.angularVelocity = Vector3.zero;
            club.Rigidbody.linearVelocity = Vector3.forward * 9;
            AccessTools.PropertySetter(typeof(Throwable), nameof(Throwable.IsBeingThrown)).Invoke(club.throwable, new object[] { true });
            launchAt = now;
        }

        private void Discard()
        {
            if (!club) return;
            club.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(club.gameObject);
            club = null;
        }

        private bool CheckKnocks(long now)
        {
            AvatarSource.PrepareDesktopHands(player);
            if (thingsAt == 0)
            {
                thingsAt = partAt = now;
                basePoint = player.Head.position;
                Handovers.Scripted = true;
                PresencePlugin.TrialOptions(session, false);
                foreach (var hand in new[] { player.LeftInteractionHand, player.RightInteractionHand }) { hand.collider = null; Untrack(hand); }
                foreach (var pit in UnityEngine.Object.FindObjectsByType<DeathTrigger>(FindObjectsSortMode.None))
                    foreach (var volume in pit.GetComponentsInChildren<Collider>()) volume.enabled = false;
            }
            var other = session.Tracks.Values.First().Latest.Head;
            string State() => $"part={part} at={player.Head.position} speed={player.CharacterController.Velocity} other=({other.X:F2},{other.Y:F2},{other.Z:F2}) shoves={EnemyPart.Shoves} blunts={EnemyPart.Blunts} dealt={PresencePlugin.Dealt} taken={PresencePlugin.Taken} gained={PresencePlugin.TrialGained:F2} own={ownSpeed:F2}/{ownWay:F2} top={topSpeed:F2} way={guestWay:F2} reach=[{PresencePlugin.TrialReach}] held={player.RightInteractionHand.HoldingInteractable} dummy={(dummy ? dummy.body.links[1].transform.position + " " + dummy.body.BodyState : "none")} chests=" +
                string.Join(" ", UnityEngine.Object.FindObjectsByType<EnemyPart>(FindObjectsSortMode.None).Where(p => p.Link == 1).Select(p => p.Target % 1000 + p.transform.position.ToString()).Take(8));
            if (now >= noteAt) { noteAt = now + (guest && part == 2 ? 150 : 4000); Debug.Log("[Knock] " + State()); }
            if (now - thingsAt > 60000) throw new TimeoutException("Knock trial stalled guest=" + guest + " " + State());
            if (guest ? !GuestKnocks(now, new Vector3(other.X, other.Y, other.Z)) : !HostKnocks(now)) return false;
            Discard();
            Debug.Log("[Hand] PASS blows push enemies and players");
            return Older();
        }

        private void Stand(long now, float aside)
        {
            if (dummy) { dummy.gameObject.SetActive(false); UnityEngine.Object.Destroy(dummy.gameObject); }
            dummy = Spare(Lane + Vector3.right * aside);
            foreach (var link in dummy.body.links) if (link && link.rigidbody) link.rigidbody.useGravity = false;
            topSpeed = 0;
            partAt = now;
        }

        private bool Measure(long now, out float way)
        {
            var at = Balance(dummy, out var speed);
            way = 0;
            var chest = dummy.body.links[1].rigidbody;
            topSpeed = Mathf.Max(topSpeed, Vector3.Dot(chest.linearVelocity, Vector3.forward));
            if (now - launchAt < 500) return false;
            way = (at - middleAt).z;
            return true;
        }

        private bool HostKnocks(long now)
        {
            switch (part)
            {
                case 0:
                    if (!dummy) { Stand(now, 1.3f); return false; }
                    if (now - partAt < 1500) return false;
                    if (launchAt == 0)
                    {
                        middleAt = Balance(dummy, out _);
                        Fly(dummy.body.links[1].transform.position, now);
                        Debug.Log($"[Knock] limbs={string.Join(" ", dummy.body.links.Where(l => l && l.rigidbody).Select(l => l.rigidbody.mass.ToString("F2")))} hammer={club.Rigidbody.mass:F2} state={dummy.body.BodyState}");
                        return false;
                    }
                    if (!Measure(now, out ownWay)) return false;
                    ownSpeed = topSpeed;
                    Discard();
                    if (Probe.Push <= 0) throw new InvalidOperationException("The host's hammer missed.");
                    Went(now, $"the host's hammer pushed with {Probe.Push:F2} at {Probe.Met:F2} m/s, mass {Probe.Mass:F2}");
                    Stand(now, 0);
                    launchAt = 0;
                    Handovers.TrialHurt?.Invoke(session.Tracks.Keys.First());
                    return false;
                case 1:
                    if (launchAt == 0)
                    {
                        var at = Balance(dummy, out var speed);
                        if (Enemies.Struck == 0) { middleAt = at; return false; }
                        launchAt = now;
                    }
                    if (!Measure(now, out guestWay)) return false;
                    // The two land on different spots, which changes the mass behind them.
                    float mine = Probe.Push / Probe.Met, theirs = StrikeHost.LastPush / StrikeHost.LastMet;
                    if (theirs < mine * .5f || theirs > mine * 2) throw new InvalidOperationException($"The guest's hammer pushes {theirs:F2} for each m/s, the host's {mine:F2}.");
                    Went(now, $"the guest's hammer pushes {theirs:F2} for each m/s, the host's {mine:F2}");
                    dummy.gameObject.SetActive(false);
                    stood = player.Head.position;
                    return false;
                case 2:
                    if (PresencePlugin.Taken == 0) return false;
                    if (now - launchAt > 60000 || PresencePlugin.TrialGained == 0) return false;
                    if (swings++ < 20) return false;
                    Went(now, $"the guest's punch knocked the host back at {PresencePlugin.TrialGained:F2} m/s, moved {(player.Head.position - stood).magnitude:F2} m");
                    return false;
                case 3:
                {
                    if (now - partAt < 1000) return false;
                    var weapon = UnityEngine.Object.FindObjectsByType<SosigHoldable>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).FirstOrDefault(w => w.Rigidbody);
                    if (!weapon) throw new InvalidOperationException("No enemy holds anything.");
                    var target = Enemies.TrialTargets.First();
                    var own = (PlayerHitbox)AccessTools.Field(typeof(Player), "_hitboxTorso").GetValue(player);
                    int taken = PresencePlugin.Taken;
                    foreach (var box in new[] { own, target.TorsoBox })
                    {
                        box.MeleeHit(new DamageSummary { amount = 1, collider = box.Collider, position = box.transform.position, direction = Vector3.forward * 6, normal = Vector3.back, source = dummy.GetDamageSource() });
                        weapon.PlayPlayerHitSFX();
                    }
                    if (PresencePlugin.Taken != taken + 1) throw new InvalidOperationException("The enemy's blow did not knock the host back.");
                    Went(now, "an enemy knocked both players back");
                    return false;
                }
                default:
                    if (HeldGunView.Flashes == 0) return false;
                    if (hurtAt == 0)
                    {
                        hurtAt = now;
                        health = Enemies.TrialTargets.First().Health;
                        PresencePlugin.TrialOptions(session, true);
                        return false;
                    }
                    if (Enemies.TrialTargets.First().Health >= health) return false;
                    Debug.Log($"[Hand] PASS melee damage: guest {health} to {Enemies.TrialTargets.First().Health}, host {player.CurrentHealth}, comfort vignette {PresencePlugin.TrialVignette:F2}");
                    Debug.Log("[Hand] PASS the guest's muzzle effect shows on the host");
                    UnityEngine.Object.Destroy(dummy.gameObject);
                    return true;
            }
        }

        private bool GuestKnocks(long now, Vector3 other)
        {
            var hand = player.RightInteractionHand;
            switch (part)
            {
                case 0:
                    // The host marks the start with a scratch on this player.
                    if (PlayerView.OwnPainted == 0 && PlayerView.Painted == 0 && now - partAt < 9000) return false;
                    Went(now, "the host is ready");
                    return false;
                case 1:
                {
                    var limb = UnityEngine.Object.FindObjectsByType<EnemyPart>(FindObjectsSortMode.None).Where(p => p.Link == 1)
                        .OrderBy(p => Aside(p.transform)).FirstOrDefault();
                    if (!limb || Aside(limb.transform) > .6f || now - partAt < 2000) return false;
                    if (EnemyPart.Shoves == 0) { if (now - launchAt > 700) Fly(limb.transform.position, now); return false; }
                    Discard();
                    Went(now, "the guest's hammer met the enemy");
                    return false;
                }
                case 2:
                {
                    if (now - partAt < 3000) return false;
                    if (!club)
                    {
                        Palm(hand, other + Vector3.back * .8f, Quaternion.identity);
                        club = Items.SpawnItem(Named(Club), hand.ControllerRefTransform().position, Quaternion.identity).GetComponent<Interactable>();
                        hand.ForceGrab(club);
                        launchAt = now + 700;
                        return false;
                    }
                    hand.doNotDrop.Set(1);
                    float way = Mathf.Clamp01((now - launchAt) / 200f);
                    if (now - launchAt > 900) launchAt = now + 600;
                    Palm(hand, other + new Vector3(0, -.3f, -.8f + way * .9f), Quaternion.identity);
                    if (PresencePlugin.Dealt == 0) return false;
                    Open(hand);
                    Discard();
                    Went(now, "the guest hit the host");
                    return false;
                }
                case 3:
                    if (PresencePlugin.Taken == 0) return false;
                    Went(now, "an enemy knocked the guest back");
                    return false;
                case 4:
                {
                    if (now - partAt < 1500) return false;
                    if (!shooter)
                    {
                        foreach (var def in ContentLoadManager.GetAssetsOfType<ItemDef>().Where(d => d && d.HasProperty<ItemFirearmDef>()))
                        {
                            var handle = def.Prefab.GetHandle();
                            if (handle.Object && handle.Object.TryGetComponent<BreachLoadingFirearm>(out var b) && b.breachLoadingType == BreachLoadingFirearm.BreachLoadingTypes.Airgun)
                                Debug.Log($"[Hand] Airgun {def.name} supported={ManualGun.Supports(b)} moving={ManualGun.Moving(b, out _, out _, out float amount)} amount={amount}");
                            handle.Release();
                        }
                        Debug.Log("[Hand] Airguns counted.");
                        Palm(hand, player.Head.position + new Vector3(.2f, -.2f, .4f), Quaternion.identity);
                        shooter = Items.SpawnItem(Named(Pistol), hand.ControllerRefTransform().position, Quaternion.identity).GetComponent<FirearmBase>();
                        hand.ForceGrab(shooter.GetComponent<Interactable>());
                        launchAt = now + 1500;
                        return false;
                    }
                    hand.doNotDrop.Set(1);
                    if (now < launchAt) return false;
                    var barrel = shooter.GetBarrel(0);
                    if (!barrel.chamber.Loaded()) barrel.chamber.LoadRound(new RoundData(items.TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911")), true);
                    shooter.Fire(barrel.chamber, barrel);
                    Went(now, "the guest fired a pistol");
                    return false;
                }
                default:
                    if (now - partAt < 4000) return false;
                    Debug.Log($"[Hand] Guest health {player.CurrentHealth}, comfort vignette {PresencePlugin.TrialVignette:F2}");
                    Open(hand);
                    if (shooter) UnityEngine.Object.Destroy(shooter.gameObject);
                    return true;
            }
        }
    }
}
