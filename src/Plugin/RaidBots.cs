using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using HarmonyLib;
using Unity.Entities;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Host: a squad of bots from a start that no player uses. Timmies are easily frightened,
    // have terrible aim and breach every door slowly. RaidBots.Kinds has the others.
    internal sealed partial class RaidBots : IDisposable
    {
        // Every squad is everybody else's enemy.
        private readonly AIManager.Team Team;
        internal readonly Kind Squad;
        private readonly Style style;
        private string They => style.Names == null ? "The " + style.Name.Replace("my", "mie") + "s" : "The " + style.Name + (due > 1 ? " and his crew" : "");

        // A hand, its gun and what became of it.
        internal sealed class Grip
        {
            internal SosigHoldable Held;
            internal BotGear.Figure Figure;
            internal GameObject Dropped;
            internal float LooseSince = -1, DroppedAt;
        }

        internal sealed class Bot
        {
            internal int Number, KindNumber, ShotsAtStrike;
            internal Sosig Body;
            internal TimmyBehavior Mind;
            internal readonly Grip Main = new Grip();
            // The gun in his other hand, for who has two.
            internal Grip Second;
            internal SosigHoldable Held => Main.Held;
            internal BotGear.Figure Figure => Main.Figure;
            internal GameObject Dropped => Main.Dropped;
            internal BotGear.Arm Arm;
            internal float NextWander, StepAt, Able;
            // His own way for a while, without the others.
            internal Vector3? Errand;
            internal float ErrandUntil, WantsUntil;
            internal Find Wants;
            internal readonly List<(ItemDef Def, int Seed)> Loot = new List<(ItemDef, int)>();
            internal uint GunId, SpareId;
            internal Fury Fury;
            internal Job Job;
            internal float FlankUntil;
            internal BotGear.Figure Blade;
            internal uint BladeId;
            internal float SlashAt = -9;
            internal Prey? Slashed;
            internal bool Cut;
            internal SosigWearable Pack;
            internal Bag Bag;
            internal int Packed;
            // Comes into his pack once somebody can take it. The second one is the rounds of a magazine.
            internal readonly Queue<(ItemDef Item, int Rounds)> Carries = new Queue<(ItemDef, int)>();
            internal Scope Scope;
            internal SosigLinkStatsProfile LinkStats;
            internal bool Gone;
            internal readonly float[] Marks = new float[13];
            internal RaidBots Mates;
            internal readonly Dictionary<string, float> SaysAgain = new Dictionary<string, float>();
            // Has said his last words.
            internal bool Silent, Fights, Parted;
            internal float NextThrow;
            internal Temper Temper => styles[KindNumber].Each[Mathf.Clamp(Number, 1, styles[KindNumber].Each.Length) - 1];
            internal SosigStatsProfile Stats;
            internal bool Alive => Body && !Body.Dead;
            // Since when he stands although he wants to be elsewhere, and a way around when he cannot get there.
            internal Vector3 StillAt, Around;
            internal float StillSince, ApartSince = -1, AroundUntil;
            internal int Unfroze;
            internal string Name => NameOf(KindNumber, Number);
            internal bool Sneaks => RaidBots.Silent(KindNumber, Number);
            // Number in the squad, then who was hurt lately, one bit for each squad.
            internal uint Look
            {
                get
                {
                    uint look = (uint)(Number | KindNumber << 4);
                    for (int i = 0; i < Marks.Length; i++) if (Time.timeSinceLevelLoad < Marks[i]) look |= 1u << (8 + i);
                    if (Scope != null && Scope.Laser) look |= 1u << 21;
                    return look;
                }
            }
        }

        private static readonly Type Combat = AccessTools.TypeByName("Footlong.AI.SosigBehaviorCombat");
        private enum Step { Roam, Stack, Wait, Spray, Open, Enter }
        private static readonly AccessTools.FieldRef<NavMeshLinkExtension, Door> linkDoor = AccessTools.FieldRefAccess<NavMeshLinkExtension, Door>("door");
        private static readonly AccessTools.FieldRef<SosigGun, int> capacity = AccessTools.FieldRefAccess<SosigGun, int>("_capacity");
        private static readonly Dictionary<Sosig, Bot> known = new Dictionary<Sosig, Bot>();
        internal static Bot Of(Sosig body) => body && known.TryGetValue(body, out var bot) ? bot : null;
        internal static Action<Interactable> Share;
        // In a room: whether anybody has it in their hands. The host's own game only knows its own.
        internal static Func<Interactable, bool> InHand;
        private static bool Taken(GameObject thing)
        {
            foreach (var part in thing.GetComponentsInChildren<Interactable>(true)) if (part.IsBeingHeldOrJointedBodyIsHeld || InHand?.Invoke(part) == true) return true;
            return false;
        }

        internal readonly List<Bot> Members = new List<Bot>();
        private readonly System.Random random;
        private readonly CombatItems items = new CombatItems();
        private readonly List<Vector3> rooms;
        private readonly List<(Door Door, Vector3 A, Vector3 B)> doors = new List<(Door, Vector3, Vector3)>();
        private readonly Dictionary<Door, float> cleared = new Dictionary<Door, float>();
        private readonly NavMeshPath path = new NavMeshPath();
        private SosigProfile profile;
        private SosigStatsProfile stats;
        private AIManager.SosigSquad squad;
        private Step step;
        private float next, stepAt, openAt, fightUntil, refusedUntil;
        private Vector3 goal, doorAt, through;
        private Door door;
        private bool sprayed;
        internal int Breached, Rooms, Drops, Regrabs;
        // Somebody has to be near a squad for it to be switched on. Those that are not take turns, two at a time, so that
        // none of them waits where it began. The Stalker has to come to people, so he always goes on.
        internal static bool Turn(IReadOnlyList<RaidBots> all, RaidBots squad)
        {
            if (squad.Squad == Kind.Stalker || squad.Called) return true;
            int count = 0, own = -1;
            foreach (var one in all)
            {
                if (one.Squad == Kind.Stalker || !one.Members.Any(m => m.Alive)) continue;
                if (one == squad) own = count;
                count++;
            }
            return own >= 0 && (count < 3 || (int)((own + (long)(Time.timeSinceLevelLoad / 25)) % count) < 2);
        }

        // Metres on foot, and how far from where they began they have been.
        internal float Walked, Strayed;
        private Vector3 walkedAt;
        private float upAt = -99;
        private void Count(List<Bot> up, float now)
        {
            var here = up[0].Body.transform.position;
            float leg = (here - walkedAt).magnitude;
            if (leg < 3) Walked += leg;
            walkedAt = here;
            Strayed = Mathf.Max(Strayed, (here - Start).magnitude);
            // They were switched off meanwhile. That does not count as standing still.
            if (now > upAt + 3) { stoodSince = aloneSince = now; stoodAt = here; }
            upAt = now;
        }

        internal string State => $"{step} walked={Walked:F0} strayed={Strayed:F0} breached={Breached} rooms={Rooms} drops={Drops} regrabs={Regrabs} " + string.Join(" ", Members.Select(m =>
            m.Alive ? $"{m.Number}:{(m.Body.isActiveAndEnabled ? m.Body.brain.CurrentBehavior?.GetType().Name.Replace("SosigBehavior", "") : "asleep")}" +
            $"@{m.Body.transform.position:F0} scares={m.Mind.Scares} back={m.Mind.Covered} {(m.Scope == null ? "" : m.Scope.Why + " ")}reloads={m.Mind.Reloads} rounds={(m.Held && m.Held.Gun ? m.Held.Gun.RoundsLeft : -1)}" : $"{m.Number}:dead"));

        // The same for every squad of a level.
        private static NavMeshLinkExtension[] links = Array.Empty<NavMeshLinkExtension>();
        private static int linksOf;
        // Making one of them takes a few hundredths of a second, so each gets a picture of his own.
        private int due;
        internal bool Complete => due <= Members.Count;
        internal readonly Vector3 Start;
        private readonly (int Number, Vector3 At)[] returning;
        internal RaidBots(Kind kind, int place, Vector3 start, IEnumerable<Vector3> rooms, int seed, int most = 9,
            (int Number, Vector3 At)[] returning = null)
        {
            WatchPits();
            Squad = kind;
            style = styles[(int)kind];
            // The user: bosses and guards are friends. Only the players and the infected are their enemies.
            Team = AIManager.Team.Hostile;
            random = new System.Random(unchecked(seed ^ 0x54494d4d + place * 7919));
            this.rooms = rooms.ToList();
            int level = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (linksOf != level || links.Any(l => !l))
            {
                linksOf = level;
                links = Object.FindObjectsByType<NavMeshLinkExtension>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            }
            foreach (var link in links)
            {
                if (link.type != NavMeshLinkExtension.NavMeshLinkType.Door || !linkDoor(link) || !link.Link) continue;
                doors.Add((linkDoor(link), link.transform.TransformPoint(link.Link.startPoint), link.transform.TransformPoint(link.Link.endPoint)));
            }
            // What lies here now is loot. Later on it may be a player's.
            if (kind == Kind.Magpie) finds = Valuables();
            if (kind == Kind.Warden)
            {
                ChoosePost(start);
                // They stand there from the beginning, unless somebody is near.
                var near = Preys?.Invoke().Select(p => p.Eye).ToList();
                if (post is { } own && near != null && near.Count > 0 && near.All(e => (e - own).sqrMagnitude > 45 * 45) &&
                    known.Values.All(b => b.Mates == this || !b.Body || (b.Body.transform.position - own).sqrMagnitude > 25 * 25)) start = own;
            }
            Start = start;
            LagLog.Step("squad: doors");
            Hire();
            LagLog.Step("squad: hire");
            this.returning = returning?.Where(p => p.Number > 0 && p.Number <= style.Each.Length).ToArray();
            due = this.returning?.Length ?? Mathf.Min(most, random.Next(style.Least, style.Most + 1));
            if (due == 0) throw new InvalidOperationException("No known squad members.");
            squad = new AIManager.SosigSquad { autoAssignNewLeader = true };
            int guns = BotGear.Arms.Count;
            LagLog.Step("squad: list of guns");
            if (guns == 0) throw new InvalidOperationException("No fully automatic gun for bots.");
            goal = start;
            Grow();
        }

        private void Grow()
        {
            int i = Members.Count + 1, count = due;
            try
            {
                var at = Start + Quaternion.Euler(0, i * 360f / count, 0) * Vector3.forward * .9f;
                // On the same floor. A shelf above it can be nearer, and nobody gets down from there.
                at = NavMesh.SamplePosition(at, out var floor, 3, NavMesh.AllAreas) && NavMesh.CalculatePath(Start, floor.position, NavMesh.AllAreas, path) &&
                    path.status == NavMeshPathStatus.PathComplete ? floor.position : Start;
                if (returning != null)
                {
                    var saved = returning[Members.Count];
                    at = saved.At;
                    i = saved.Number;
                }
                bool twin = style.Each[i - 1].Twin;
                bool fists = style.Each[i - 1].Fists;
                var arms = fists ? new[] { BotGear.Fist } : (twin ? BotGear.Big : BotGear.Arms.Concat(BotGear.Plain)).Where(a => style.Each[i - 1].Guns.Contains(a.Gun.name)).ToArray();
                if (arms.Length == 0) arms = BotGear.Arms.Take(8).ToArray();
                Members.Add(Spawn(i, at, BotGear.Loaded(arms[random.Next(arms.Length)], style.Ammo)));
            }
            // No second try. The others do without him.
            catch { due = Members.Count; throw; }
            if (Complete) Debug.Log($"[Bots] {They}, {count}, start at {Start}, {this.rooms.Count} rooms and {doors.Count} doors. Guns {string.Join(", ", Members.Select(m => m.Arm.Gun.name))}.");
        }

        // A normal enemy with other nerves and other clothes.
        private void Hire()
        {
            var model = ContentLoadManager.GetAssetsOfType<SosigProfile>().Where(p => p && p.SosigBody.TryGetAsset(out var body) && body.name == "Normal" && p.Stats.TryGetAsset(out _) &&
                p.Behaviors != null && p.Behaviors.Any(b => b.TryGetAsset(out var mind) && Combat.IsInstanceOfType(mind))).OrderBy(p => p.killPoints).ThenBy(p => p.name, StringComparer.Ordinal).FirstOrDefault()
                ?? ContentLoadManager.GetAssetsOfType<SosigProfile>().First(p => p.name.StartsWith("SProfile", StringComparison.Ordinal) && p.SosigBody.TryGetAsset(out var body) && body.name == "Normal");
            profile = Object.Instantiate(model);
            profile.name = "Co-op Timmy";
            foreach (string name in new[] { "outfit", "equipment", "scannable" })
            {
                var field = AccessTools.Field(typeof(SosigProfile), name);
                field.SetValue(profile, Activator.CreateInstance(field.FieldType));
            }
            AccessTools.Field(typeof(SosigProfile), "behaviors").SetValue(profile, model.Behaviors?.Where(b => b.TryGetAsset(out var mind) && Combat.IsInstanceOfType(mind)).ToArray() ??
                Array.Empty<ExternalReference<SosigBehavior>>());
            stats = Object.Instantiate(model.Stats.GetAsset());
            stats.name = "Co-op bot";
            Debug.Log($"[Bots] {They} are like {model.name}, {model.Stats.GetAsset().name}.");
        }

        internal static void Dress(SosigBody body, string name)
        {
            var at = body.transform.position;
            var item = ItemDb.GetAllItems().Concat(ContentLoadManager.GetAssetsOfType<ItemDef>()).FirstOrDefault(i => i.name == name);
            if (item && BotGear.VestPart(name) && BotGear.WornModel(item) is { } model && model)
            {
                var vest = Object.Instantiate(model, at, Quaternion.identity).GetComponent<SosigWearable>();
                // The game has one place for a shirt and a vest. On a squad's shirt it goes on top.
                if (body.CanWear(vest)) { body.WearWearable(vest); return; }
                body.wearing.Add(vest);
                AccessTools.Method(typeof(SosigWearable), "StartWearing").Invoke(vest, new object[] { body });
                foreach (var link in body.links) link.UpdateLinkMaterial();
            }
            else if (item && Items.SpawnItem(item, at, Quaternion.identity).TryGetComponent<SosigWearable>(out var thing)) body.WearWearable(thing);
            else Debug.LogWarning("[Bots] Cannot wear " + name);
        }

        private Bot Spawn(int number, Vector3 at, BotGear.Arm arm)
        {
            var body = Singleton<AIManager>.I.SpawnSosig(profile, at, Quaternion.Euler(0, random.Next(360), 0), Team, true, random.Next());
            LagLog.Step("squad: body");
            var bot = new Bot { Number = number, KindNumber = (int)Squad, Mates = this, Body = body, Arm = arm };
            known[body] = bot;
            body.name = "Co-op " + bot.Name;
            bot.Stats = Object.Instantiate(stats);
            var temper = bot.Temper;
            temper.Give(bot.Stats);
            Endure(bot, temper.Fists);
            body.stats = bot.Stats;
            body.AddToSquad(squad, Members.Count == 0);
            LagLog.Step("squad: nerves");
            if (GuideShirt.Worn && style.Shirt != null && !temper.Wears.Contains(BotGear.Trousers))
            {
                var clothes = Object.Instantiate(GuideShirt.Worn);
                body.body.WearWearable(clothes.GetComponent<SosigWearable>());
                foreach (var skin in clothes.GetComponentsInChildren<SosigSkinner>(true))
                    if (!BotGear.IsShirt(skin)) continue;
                    else if (temper.Fists) skin.GetComponent<MeshRenderer>().forceRenderingOff = true;
                    else skin.GetComponent<MeshRenderer>().sharedMaterial = BotGear.Shirt((int)Squad, number);
            }
            LagLog.Step("squad: shirt");
            foreach (string piece in bot.Temper.Wears) { Dress(body.body, piece); LagLog.Step("squad: " + piece); }
            Equip(bot);
            LagLog.Step("squad: kit");
            // The game plays nothing for a sound without a name.
            if (Silent((int)Squad, number)) AccessTools.Field(typeof(SosigBody), "footstepSound").SetValue(body.body, default(FMODUnity.EventReference));

            // Only fighting stays. Everything else comes from the squad.
            SosigBehavior fight = null;
            for (int i = body.brain.BehaviorCount() - 1; i >= 0; i--)
                if (Combat.IsInstanceOfType(body.brain.GetBehavior(i))) fight = body.brain.GetBehavior(i); else body.brain.RemoveBehavior(i);
            if (!fight) fight = body.brain.AddBehavior((SosigBehavior)ScriptableObject.CreateInstance(Combat));
            void Set(string name, float value) => AccessTools.Field(Combat, name).SetValue(fight, value);
            // Runs about, ducks and empties the magazine.
            Set("randomMovementAmount", temper.Roam);
            Set("evasionAmount", 2);
            Set("panicDistance", 3 + Mathf.Min(14, temper.Fear * 2));
            Set("randomCrouchAmount", .7f);
            Set("reloadCrouchAmount", 1);
            Set("speakAmount", style.Quiet ? 0 : 2);
            Set("walkSpeedADS", 0);
            bot.Mind = (TimmyBehavior)body.brain.AddBehavior(ScriptableObject.CreateInstance<TimmyBehavior>());
            bot.Mind.Goal = at;
            if (Squad == Kind.Timmy) bot.Mind.Friend = danger => Friend(bot, danger);
            body.body.onTakeDamage += hit => Hurt(bot, hit.summary.source.entity);
            body.body.OnDie += () => Fell(bot);
            LagLog.Step("squad: mind");
            if (temper.Fists)
            {
                bot.Fury = new Fury();
                BotVoice.Prepare(bot);
                HeavySteps.Give(body.body);
                Toughen(bot);
                Fists(bot);
                return bot;
            }
            if (temper.Vest) Armor(bot);
            if (temper.Scoped) bot.Scope = new Scope();
            Arm(bot, bot.Main, arm.Capacity, true);
            LagLog.Step("squad: gun " + arm.Gun.name);
            if (!temper.Twin) return bot;
            Arm(bot, bot.Second = new Grip(), arm.Capacity, false);
            TwinGuns.Give(bot);
            return bot;
        }

        private void Arm(Bot bot, Grip hold, int rounds, bool first)
        {
            var hand = hold == bot.Main ? bot.Body.hands.DominantHand : bot.Body.hands.NonDominantHand;
            var model = ContentLoadManager.GetAssetsOfType<ItemDef>().First(i => i && i.name == "SosigGun_APC9k");
            var thing = Items.SpawnItem(model, hand.GetDefaultHoldPos, bot.Body.transform.rotation);
            var held = hold.Held = thing.GetComponent<SosigHoldable>();
            var gun = held.Gun;
            var arm = bot.Arm;
            bool one = arm.Pulls.y > 0;
            gun.fireMode = one ? SosigGun.FireMode.SemiAuto : SosigGun.FireMode.Auto;
            if (one) { gun.semiAutoFireTimeRange = arm.Pulls; gun.semiAutoMinFireTime = arm.Pulls.x; }
            // While he runs he fires by this one too. Nobody pumps a shotgun faster than that.
            gun.fullAutoFireTime = one ? arm.Pulls.x : arm.Interval;
            // A Timmy holds the trigger down and often empties the magazine.
            gun.fullAutoBurstLengthRange = new Vector2Int(Mathf.Min(bot.Temper.Burst.x, arm.Capacity), Mathf.Min(bot.Temper.Burst.y, arm.Capacity));
            if (!arm.Shot.IsNull) gun.ShotSound = arm.Shot;
            gun.fullAutoBurstSpacingRange = bot.Temper.Pause;
            gun.projectileType = SosigGun.ProjectileType.Bullet;
            gun.ProjectileDef = ExternalReference<Footlong.Ballistics.Content.ProjectileDefinition>.Create(arm.Round.ProjectileDef.RefId.RefId);
            gun.ProjectileCount = System.Math.Max(1, arm.Round.NumProjectiles);
            gun.MuzzleVelocity = arm.Speed;
            // The gun is as true as the real one. How well he aims is up to his stats.
            gun.ProjectileSpreadDegrees = arm.Moa / 60;
            capacity(gun) = System.Math.Max(1, rounds);
            gun.Reload();
            capacity(gun) = arm.Capacity;

            LagLog.Step("squad: enemy gun");
            // Its own shape goes. The player's gun takes its place, with the grip where the grip was.
            var grip = thing.GetComponentInChildren<GrabPoint>(true);
            Vector3 palm = grip ? thing.transform.InverseTransformPoint(grip.transform.position) : Vector3.zero;
            foreach (var part in thing.GetComponentsInChildren<Renderer>(true)) part.enabled = false;
            hold.Figure?.Dispose();
            var figure = hold.Figure = BotGear.Build(arm.Gun, thing.transform, bot.Temper.Twin, hold != bot.Main);
            LagLog.Step("squad: gun figure");
            var root = figure.Root;
            root.localRotation = Quaternion.Inverse(thing.transform.rotation) * gun.Muzzle.rotation * Quaternion.Inverse(figure.MuzzleTurn);
            root.localPosition = palm - root.localRotation * figure.Grip;
            gun.Muzzle.position = root.TransformPoint(figure.Muzzle);
            // Nobody pulls the stand-in out of his hands.
            if (held.PlayerInteractable) held.PlayerInteractable.enabled = false;
            items.TryGetId(arm.Gun, out bot.GunId);
            hand.Grab(held);
            if (!first) return;
            var ammo = ContentLoadManager.GetAssetsOfType<ItemDef>().Where(i => i && i.TryGetProperty<ItemSosigHoldableDef>(out var def) && def.IsAmmo && def.ammoType == held.Def.ammoType)
                .OrderBy(i => i.name, StringComparer.Ordinal).FirstOrDefault();
            var spare = ammo ? Items.SpawnItem(ammo, bot.Body.transform.position, Quaternion.identity) : null;
            bool kept = spare && spare.TryGetComponent<Storable>(out var stored) && bot.Body.body.TryStoreInInventory(stored, false);
            if (spare && !kept) Object.Destroy(spare);
            Debug.Log($"[Bots] {bot.Name} has {arm.Gun.name}, meshes={bot.Figure.Meshes} hands={bot.Figure.Hands} grip={(bool)grip} ammo={(ammo ? ammo.name : "none")} kept={kept}. {bot.Temper}");
        }

        private static Vector3? Place(Entity thing)
        {
            var manager = AISystem.EM;
            return thing != Entity.Null && manager.Exists(thing) && manager.HasComponent<Unity.Transforms.LocalTransform>(thing)
                ? (Vector3?)(Vector3)manager.GetComponentData<Unity.Transforms.LocalTransform>(thing).Position : null;
        }

        private void Hurt(Bot bot, Entity by)
        {
            if (!bot.Alive || bot.Temper.Fear <= 0) return;
            var from = Place(by) ?? bot.Body.transform.position + bot.Body.transform.forward * 3;
            bot.Mind.Scare(from, bot.Temper.Fear);
            // Hurt and with full pockets: time to go.
            if (Squad == Kind.Magpie && !leaving && Members.Any(m => m.Loot.Count > 0)) Pack(Time.timeSinceLevelLoad);
            Fright(from, 2.5f, bot);
        }

        // What a frightened one shoots at: whoever stands where the danger is, or the place itself.
        private static Vector3 Feared(Bot bot)
        {
            var at = bot.Body.brain.HasMainThreat ? bot.Body.brain.MainThreat.lastSeenPosition : bot.Mind.Danger;
            foreach (var prey in Preys?.Invoke() ?? Enumerable.Empty<Prey>())
                if ((prey.Eye - at).sqrMagnitude < 3 * 3 && bot.Body.body.HeadLink && Sees(prey.Eye, bot.Body.body.HeadLink.transform.position)) return prey.Eye + Vector3.down * .35f;
            return at + Vector3.up * .9f;
        }

        private void Fell(Bot bot)
        {
            Debug.Log($"[Bots] {bot.Name} is dead.");
            if (bot.Fury?.State == Rage.Torpedo && !bot.Silent) BotVoice.Hush(bot);
            var mate = Members.Where(m => m != bot && m.Alive && m.Body.isActiveAndEnabled).OrderBy(m => (m.Body.transform.position - bot.Body.transform.position).sqrMagnitude).FirstOrDefault();
            if (mate != null) Later(.7f, mate, "friend-down");
            if (Squad == Kind.Stalker) Alone(bot);
            if (!style.Skittish) return;
            var from = Place(bot.Body.brain.memory.lastHit.damage.source.entity) ?? bot.Body.transform.position;
            Fright(from, 5, bot);
        }

        private void Fright(Vector3 from, float seconds, Bot except)
        {
            foreach (var other in Members)
                if (other != except && other.Temper.Fear > 0 && other.Alive && other.Body.isActiveAndEnabled && (other.Body.transform.position - except.Body.transform.position).sqrMagnitude < 15 * 15) other.Mind.Scare(from, seconds * other.Temper.Fear / 5);
            step = Step.Roam;
        }

        // The stand-in turns into the real gun, with the rounds that were left.
        private void Drop(Bot bot, Grip hold)
        {
            var held = hold.Held;
            hold.Held = null;
            hold.LooseSince = -1;
            if (!held) { hold.Figure?.Dispose(); hold.Figure = null; return; }
            int rounds = held.Gun ? held.Gun.RoundsLeft : 0;
            var at = new Pose(hold.Figure.Root.position, hold.Figure.Root.rotation);
            if (held.IsBeingHeld) held.ForceDrop();
            hold.Figure.Dispose();
            hold.Figure = null;
            Object.Destroy(held.gameObject);
            hold.Dropped = Items.SpawnItem(bot.Arm.Gun, at.position, at.rotation);
            // A tube is part of the gun.
            var mag = bot.Arm.Mag ? Items.SpawnItem(bot.Arm.Mag, at.position, at.rotation).GetComponentInChildren<Magazine>(true) : Tube(hold.Dropped); // The Pentamag has it on a part.
            // One of them is in the chamber, as after any shot. Open bolts keep it in the magazine.
            var real = hold.Dropped.GetComponentInChildren<FirearmBase>();
            if (bot.Arm.Pulls.y == 0) real.SetFiringMode(Footlong.FirearmModules.FireControlGroup.SelectorPositionType.FullAuto);
            int left = rounds;
            if (left > 0 && real is SelfLoadingFirearm self && self.GetBreechFromBarrelIndex(0)?.HasFixedFiringPin == false && !self.GetBarrel(0).chamber.Loaded())
            {
                self.GetBarrel(0).chamber.LoadRound(new RoundData(bot.Arm.Round.Item), true);
                self.SetHammerCocked(true);
                left--;
            }
            if (left > 0 && mag) mag.LoadWithRound(bot.Arm.Round.Item, left);
            // What a gun has in its chamber never comes on top of what he had left.
            int inside = real.GetBarrel(0).chamber.LoadedRound() is { } first && !first.fired ? 1 : 0, tube = mag ? mag.RoundCount() : 0;
            if (mag && !bot.Arm.Mag) while (mag.RoundCount() > Mathf.Max(0, rounds - inside)) mag.RemoveRound(0);
            var well = bot.Arm.Mag ? real.GetMagazineWell(0) : null;
            bool seated = !bot.Arm.Mag || well && well.TryInsertMagazine(mag, 1, true);
            hold.DroppedAt = Time.timeSinceLevelLoad;
            Drops++;
            if (bot.Alive) BotVoice.Say(bot, "lost-gun");
            Share?.Invoke(hold.Dropped.GetComponent<Interactable>());
            if (!seated && mag) Share?.Invoke(mag.GetComponentInParent<Interactable>());
            Debug.Log($"[Bots] {bot.Name} dropped {bot.Arm.Gun.name}, rounds={rounds} loaded={(mag ? mag.RoundCount() : -1)} of {tube}, chamber={inside} seated={seated}.");
        }

        internal static Magazine Tube(GameObject gun) => gun.GetComponentInChildren<FirearmBase>().GetInternalMagazines().FirstOrDefault(m => m?.Magazine)?.Magazine;

        private void Hands(Bot bot, float now)
        {
            if (!bot.Alive && bot.Loot.Count > 0) Spill(bot);
            Kit(bot);
            if (!bot.Alive && bot.Temper.Grenade && !bot.Parted && bot.Body) { bot.Parted = true; Parting(bot); }
            if (bot.Alive && bot.Temper.Bomber && bot.Body.isActiveAndEnabled) Throw(bot, now);
            if (bot.Temper.Fists) { if (!bot.Alive) DropFists(bot); return; }
            Hands(bot, bot.Main, now);
            if (bot.Second != null) Hands(bot, bot.Second, now);
        }

        private void Hands(Bot bot, Grip hold, float now)
        {
            if (hold.Held)
            {
                bool safe = bot.Alive && (hold.Held.IsBeingHeld || hold.Held.storable && hold.Held.storable.IsInStorage || bot.Body.hands.Reloading);
                if (safe) { hold.LooseSince = -1; return; }
                if (hold.LooseSince < 0) hold.LooseSince = now;
                if (!bot.Alive || now > hold.LooseSince + .4f) Drop(bot, hold);
                return;
            }
            // Whoever picks it up keeps it, also in the first four seconds.
            if (hold.Dropped && Taken(hold.Dropped)) hold.Dropped = null;
            if (!bot.Alive || !hold.Dropped || now < hold.DroppedAt + 4 || bot.Mind.Scared) return;
            // One after the other.
            if (hold != bot.Main && !bot.Held && bot.Dropped) return;
            // He wants it back, unless somebody else has it by now. Nobody takes it out of a player's hands, whatever part they hold.
            var item = SharedItems.Primary(hold.Dropped.GetComponent<Interactable>());
            if (!hold.Dropped.activeInHierarchy || item.IsBeingHeld || Taken(hold.Dropped) || hold.Dropped.TryGetComponent<Storable>(out var kept) && kept.IsInStorage) { hold.Dropped = null; return; }
            var at = hold.Dropped.transform.position;
            // On a shelf or under something: after a while he stretches for it.
            if ((at - bot.Body.transform.position).magnitude > (now > hold.DroppedAt + 15 ? 3 : 1.6f))
            {
                if (NavMesh.SamplePosition(at, out var floor, 2, NavMesh.AllAreas)) { bot.Mind.Goal = floor.position; bot.Mind.Walk = false; }
                return;
            }
            if (!(hold == bot.Main ? bot.Body.hands.DominantHand : bot.Body.hands.NonDominantHand).Available) return;
            var mag = bot.Arm.Mag ? hold.Dropped.GetComponentInChildren<FirearmBase>().GetMagazineWell(0)?.CurrentMagazine : Tube(hold.Dropped);
            int rounds = mag ? mag.RoundCount() : 0;
            if (hold.Dropped.GetComponentInChildren<FirearmBase>().GetBarrel(0).chamber.LoadedRound() is { } chambered && !chambered.fired) rounds++;
            if (mag && bot.Arm.Mag) Object.Destroy(mag.GetComponentInParent<Interactable>().gameObject);
            Object.Destroy(hold.Dropped);
            hold.Dropped = null;
            Regrabs++;
            Arm(bot, hold, rounds, false);
            Debug.Log($"[Bots] {bot.Name} has the gun back with {rounds} rounds.");
        }

        internal void Mark(Entity by, int victimSquad)
        {
            foreach (var bot in Members)
                if (bot.Body && bot.Body.AIEntity == by && victimSquad > 0 && victimSquad < bot.Marks.Length) bot.Marks[victimSquad] = Time.timeSinceLevelLoad + 120;
        }

        internal void Tick()
        {
            if (!Complete) { Grow(); return; }
            float now = Time.timeSinceLevelLoad;
            if (Called && Members.Count > 0 && Members.All(m => !m.Alive) && Complete) StopResponding();
            Everybody(now);
            Blades(now);
            if (now < next && !Caught(now)) return;
            next = now + .2f;
            foreach (var bot in Members) if (!bot.Gone) { if (bot.Body) Hands(bot, now); else { bot.Figure?.Dispose(); bot.Second?.Figure?.Dispose(); bot.Blade?.Dispose(); bot.Blade = null; bot.Gone = true; } }
            var up = Members.Where(m => m.Alive && m.Body.isActiveAndEnabled).ToList();
            if (up.Count == 0)
            {
                // Only selected responders wake at long range.
                if (Squad == Kind.Breaker && Members.Where(m => m.Alive).ToList() is { Count: > 0 } asleep) Listen(asleep, now);
                return;
            }
            Count(up, now);
            Talk(up, now);
            if (Squad == Kind.Stalker)
            {
                foreach (var bot in up)
                    if (bot.Fury != null) Rampage(bot, up, now); else if (bot.Scope != null) Snipe(bot, now); else Stalk(bot, now);
                foreach (var bot in up) Sidestep(bot, now);
                foreach (var bot in up) if (bot.Alive) Unfreeze(bot, now);
                return;
            }
            Aims(up, now);
            up.RemoveAll(m => m.Gone);
            if (up.Count == 0) return;
            Report(up, now);
            foreach (var bot in up)
                if (bot.Body.brain.IsDemoralized && bot.Body.brain.HasMainThreat) bot.Mind.Scare(bot.Body.brain.MainThreat.lastSeenPosition, 4);
            if (Squad == Kind.Timmy) foreach (var bot in up) bot.Mind.Cover = bot.Mind.Scared && bot.Held ? Feared(bot) : (Vector3?)null;
            if (!Standoff(up, now) && up.Any(m => m.Body.brain.HasMainThreat || m.Mind.Scared))
            {
                fightUntil = now + 3;
                foreach (var bot in up) { bot.Mind.Spray = bot.Mind.Look = null; bot.Mind.Crouch = false; }
                step = Step.Roam;
            }
            if (now >= passUntil && Together(up, now)) return;
            foreach (var bot in up)
            {
                if (bot.Job == Job.Flank && Squad != Kind.Timmy) bot.Mind.Cover = null;
                bot.Job = Job.None;
            }
            // The first one who still has a gun leads.
            var leader = up.FirstOrDefault(m => m.Held) ?? up[0];
            if (step == Step.Roam) { if (!Unstick(up, leader, now)) Roam(up, leader, now); } else Breach(up, now);
        }

        // They see somebody through the window of a door, or where no shot goes. The game would let them stare at each
        // other for good. After a while without a shot they go there, or on their way, until a shot is possible.
        private float shotAt, passUntil;
        private int roundsThen;
        internal int Standoffs;
        private bool Standoff(List<Bot> up, float now)
        {
            int rounds = up.Sum(m => (m.Held && m.Held.Gun ? m.Held.Gun.RoundsLeft : 0) + (m.Second?.Held is { } other && other && other.Gun ? other.Gun.RoundsLeft : 0));
            var eager = up.FirstOrDefault(m => m.Body.brain.HasMainThreat);
            bool hurt = up.Any(m => m.Body.brain.memory.TimeSinceHit < 2);
            if (rounds != roundsThen || eager == null && now >= passUntil || hurt || shotAt == 0) shotAt = now;
            roundsThen = rounds;
            if (now < passUntil)
            {
                bool free = up.Any(m => m.Body.brain.HasMainThreat && m.Body.brain.MainThreat.canSee && Sees(m.Body.body.HeadLink.transform.position, m.Body.brain.MainThreat.GetPosition()));
                if (!hurt && !(free && now > passUntil - 17)) return true;
                passUntil = 0;
            }
            else if (eager != null && now > shotAt + 8)
            {
                Standoffs++;
                passUntil = now + 20;
                shotAt = now + 20;
                fightUntil = 0;
                var at = eager.Body.brain.MainThreat.lastSeenPosition;
                bool way = Floor(at, 2.5f) is { } spot && Reachable(eager.Body.transform.position, spot);
                if (way) goal = Floor(at, 2.5f).Value;
                Debug.Log($"[Bots] {They} see somebody {(at - eager.Body.transform.position).magnitude:F0} m away and cannot shoot. They go {(way ? "there" : "on")}. seen={eager.Body.brain.MainThreat.canSee} free={Sees(eager.Body.body.HeadLink.transform.position, eager.Body.brain.MainThreat.GetPosition())} from {eager.Name} at {eager.Body.transform.position:F1} to {eager.Body.brain.MainThreat.GetPosition():F1}: " +
                    string.Join(", ", Physics.OverlapSphere(eager.Body.brain.MainThreat.GetPosition(), .3f, ~0, QueryTriggerInteraction.Collide).Select(c => c.transform.root.name + "/" + c.name).Distinct().Take(5)));
            }
            bool pass = now < passUntil;
            foreach (var bot in up) bot.Mind.Pass = pass;
            return pass;
        }

        internal float QuietUntil;
        private float chatAt;
        private readonly List<(float At, Bot Bot, string Line)> later = new List<(float, Bot, string)>();
        private void Later(float seconds, Bot bot, string line) => later.Add((Time.timeSinceLevelLoad + seconds, bot, line));

        // What the game itself has no moment for.
        private void Talk(List<Bot> up, float now)
        {
            for (int i = later.Count - 1; i >= 0; i--)
            {
                var (at, bot, line) = later[i];
                if (now < at) continue;
                later.RemoveAt(i);
                if (bot.Alive) BotVoice.Say(bot, line);
            }
            foreach (var bot in up)
            {
                bool fights = bot.Body.brain.HasMainThreat;
                if (fights && !bot.Fights && now > fightUntil && Squad == Kind.Stalker) BotVoice.Say(bot, "spotted");
                bot.Fights = fights;
            }
            if (now < chatAt) return;
            bool first = chatAt == 0;
            chatAt = now + 18 + 22 * (float)random.NextDouble();
            if (first || Squad == Kind.Stalker || step != Step.Roam || now < fightUntil) return;
            BotVoice.Say(up[random.Next(up.Count)], "wander");
        }

        // One of this squad brought down a player of that squad.
        internal void Boast(int victims)
        {
            if (victims <= 0 || victims >= 8) return;
            // A mark lasts two minutes. This one is fresh.
            var bot = Members.FirstOrDefault(m => m.Alive && m.Marks[victims] > Time.timeSinceLevelLoad + 116);
            if (bot != null) Later(.8f, bot, "got-one");
        }

        internal Door TrialDoor(Vector3 from) => doors.Select(d => d.Door).Where(d => d && d.IsNotOpen && d.IsFullyClosed && !d.IsLocked && d.CanLock)
            .OrderBy(d => (d.transform.position - from).sqrMagnitude).FirstOrDefault();

        private bool Away(Bot bot) => !bot.Held && bot.Dropped || bot.Errand != null;

        // The first one stands although he has somewhere to go. After ten seconds the squad takes another way,
        // and if it is still there after twenty-five it is put on the other side of the door.
        private Vector3 stoodAt;
        private float stoodSince, unstickAt, aloneSince;
        internal int Stuck;
        private readonly Dictionary<Door, float> barred = new Dictionary<Door, float>();
        private bool Unstick(List<Bot> up, Bot leader, float now)
        {
            var here = leader.Body.transform.position;
            bool waits = Away(leader) || (here - goal).sqrMagnitude < 2.5f * 2.5f || (leader.Mind.Goal - goal).sqrMagnitude > 1 || now < fightUntil;
            if (waits || (here - stoodAt).sqrMagnitude > .7f * .7f)
            {
                stoodSince = now;
                stoodAt = here;
                return false;
            }
            if (now < stoodSince + 10) return false;
            var legs = leader.Body.brain.Locomotor;
            var (gate, one, two) = doors.Where(d => d.Door).OrderBy(d => ((d.A + d.B) / 2 - here).sqrMagnitude).FirstOrDefault();
            float far = gate ? ((one + two) / 2 - here).magnitude : 99;
            if (now < unstickAt) return false;
            unstickAt = now + 5;
            Debug.Log($"[Bots] {They} are stuck at {here:F1}, goal {goal:F1}, agent goal {legs.nav.destination:F1} path={legs.nav.hasPath}/{legs.nav.pathStatus} on={legs.nav.enabled} speed={legs.nav.speed:F1} wants={legs.nav.desiredVelocity.magnitude:F1} control={leader.Body.body.FullyInControl} mind={leader.Body.brain.CurrentBehavior?.GetType().Name} link={legs.nav.isOnOffMeshLink}/{legs.IsOnNavMeshLink} areas={legs.nav.areaMask:X} " +
                    $"door {far:F1} m away open={(gate ? gate.IsOpen : false)} closed={(gate ? gate.IsFullyClosed : false)} locked={(gate ? gate.IsLocked : false)} button={(gate ? gate.CanAgentUseControlButton : false)}.");
            Stuck++;
            if (gate && far < 4 && now > stoodSince + 25)
            {
                var beyond = (one - here).sqrMagnitude < (two - here).sqrMagnitude ? two : one;
                foreach (var bot in up.Where(b => !Away(b)))
                    if (NavMesh.SamplePosition(beyond, out var floor, 1.5f, NavMesh.AllAreas)) bot.Body.brain.Locomotor.nav.Warp(floor.position);
                stoodSince = now;
                return false;
            }
            if (gate && far < 4) barred[gate] = now + 60;
            // Anywhere they can walk to without that door.
            foreach (var room in rooms.OrderBy(r => (r - here).sqrMagnitude))
                if ((room - here).sqrMagnitude > 25 && Floor(room, 4) is { } spot && Reachable(here, spot))
                {
                    goal = spot;
                    refusedUntil = now + 20;
                    break;
                }
            return false;
        }

        private void Roam(List<Bot> up, Bot leader, float now)
        {
            var here = leader.Body.transform.position;
            var want = now < refusedUntil ? null : Want(up, leader, now);
            if (want is { } there)
            {
                goal = there;
                if ((here - goal).sqrMagnitude < 2.5f * 2.5f)
                {
                    summonsUntil = -1;
                    if (Squad == Kind.Warden && quarry == null && !Curious) { Guard(up, goal, now); return; }
                }
                else if (!NavMesh.CalculatePath(here, goal, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) { refusedUntil = now + 6; want = null; }
            }
            if (want == null && (here - goal).sqrMagnitude < 4 || !NavMesh.CalculatePath(here, goal, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
            {
                if ((here - goal).sqrMagnitude < 4) Rooms++;
                // Usually one of the nearest rooms, so the squad wanders on and does not cross the map.
                for (int i = 0; i < 6; i++)
                {
                    var near = rooms.Where(r => (r - here).sqrMagnitude > 25).OrderBy(r => (r - here).sqrMagnitude).Skip(random.Next(8)).FirstOrDefault();
                    if (near == default || !NavMesh.SamplePosition(near, out var floor, 4, NavMesh.AllAreas) ||
                        !NavMesh.CalculatePath(here, floor.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete || i < 5 && !Reachable(here, floor.position)) continue;
                    goal = floor.position;
                    break;
                }
                if (path.status != NavMeshPathStatus.PathComplete) return;
            }
            // Whoever runs off with the loot or after a player does not line up at doors.
            bool rush = leaving && wayOut != null || (Summoned && want != null || quarry != null || Squad == Kind.Breaker && want != null) && (here - goal).sqrMagnitude > 15 * 15;
            if (now > fightUntil && !rush && Ahead(here, now)) { Begin(now); BotVoice.Say(leader, "door"); Breach(up, now); return; }
            if (rush)
            {
                // Everybody for himself. Nobody waits.
                foreach (var bot in up.Where(b => !Away(b)))
                {
                    bot.Mind.Goal = goal;
                    bot.Mind.Walk = bot.Mind.Crouch = false;
                    bot.Mind.Look = bot.Mind.Spray = null;
                }
                return;
            }
            foreach (var bot in up)
            {
                if (bot.Errand is { } own && bot.Held) { bot.Mind.Goal = own; bot.Mind.Walk = Squad == Kind.Timmy; bot.Mind.Crouch = false; bot.Mind.Look = bot.Mind.Spray = null; }
                if (Away(bot)) continue;
                bot.Mind.Look = bot.Mind.Spray = null;
                if (bot == leader)
                {
                    // He does not run away from the others.
                    bool alone = up.Any(m => !Away(m) && (m.Body.transform.position - here).sqrMagnitude > 7 * 7);
                    // But he does not wait forever for one who is held up somewhere.
                    if (!alone) aloneSince = now;
                    else if (now > aloneSince + 12) alone = false;
                    bot.Mind.Goal = alone ? here : goal;
                    // In a hurry after a player, or with the loot.
                    bot.Mind.Walk = Squad != Kind.Breaker && !leaving && !(quarry != null && (here - goal).sqrMagnitude > 15 * 15);
                    bot.Mind.Crouch = alone && Squad != Kind.Breaker;
                }
                else if (now >= bot.NextWander && (bot.Body.transform.position - here).sqrMagnitude > 7 * 7)
                {
                    // Fell behind. Straight to the first one, and fast.
                    bot.NextWander = now + .5f;
                    bot.Mind.Goal = here;
                    bot.Mind.Walk = bot.Mind.Crouch = false;
                }
                else if (now >= bot.NextWander)
                {
                    // Scurries around the first one. The calm ones just follow him.
                    if (!style.Skittish)
                    {
                        bot.NextWander = now + .5f;
                        var behind = here - leader.Body.transform.forward * (2.4f * up.IndexOf(bot)) + leader.Body.transform.right * (up.IndexOf(bot) % 2 == 0 ? 1 : -1);
                        if (NavMesh.SamplePosition(behind, out var step, 1, NavMesh.AllAreas) && !NavMesh.Raycast(here, step.position, out _, NavMesh.AllAreas)) bot.Mind.Goal = step.position;
                        // No room behind him. Whoever stands still then is waited for until the end.
                        else bot.Mind.Goal = here;
                        bot.Mind.Walk = Squad != Kind.Breaker && !(quarry != null && (here - goal).sqrMagnitude > 15 * 15);
                        bot.Mind.Crouch = false;
                        continue;
                    }
                    bot.NextWander = now + .6f + (float)random.NextDouble() * 1.6f;
                    var beside = here + leader.Body.transform.forward * .5f + Quaternion.Euler(0, random.Next(360), 0) * Vector3.forward * (1.2f + 2.3f * (float)random.NextDouble());
                    if (NavMesh.SamplePosition(beside, out var floor, 1, NavMesh.AllAreas) && !NavMesh.Raycast(here, floor.position, out _, NavMesh.AllAreas)) bot.Mind.Goal = floor.position;
                    bot.Mind.Walk = random.Next(3) == 0;
                    bot.Mind.Crouch = random.Next(4) == 0;
                }
            }
        }

        // The next closed door on the way, up to six metres ahead.
        private bool Ahead(Vector3 here, float now)
        {
            var corners = path.corners;
            float left = 6;
            for (int i = 0; i + 1 < corners.Length && left > 0; i++)
            {
                Vector3 a = corners[i], b = corners[i + 1];
                float length = (b - a).magnitude;
                foreach (var (gate, one, two) in doors)
                {
                    if (!gate || gate.IsOpen || gate.IsLocked || !gate.CanAgentUseControlButton || cleared.TryGetValue(gate, out float until) && now < until) continue;
                    var middle = (one + two) / 2;
                    float along = length < .01f ? 0 : Mathf.Clamp(Vector3.Dot(middle - a, (b - a) / length), 0, length);
                    if (along > left || (a + (length < .01f ? Vector3.zero : (b - a) / length * along) - middle).sqrMagnitude > 1) continue;
                    door = gate;
                    doorAt = middle;
                    bool near = (one - here).sqrMagnitude < (two - here).sqrMagnitude;
                    through = Vector3.ProjectOnPlane(near ? two - one : one - two, Vector3.up).normalized;
                    if (through == Vector3.zero) continue;
                    return true;
                }
                left -= length;
            }
            return false;
        }

        private void Begin(float now)
        {
            step = Step.Stack;
            stepAt = now;
            sprayed = false;
            Debug.Log($"[Bots] {They} line up at a door at {doorAt:F0}.");
        }

        private void Go(Bot bot, Vector3 to, bool walk, bool crouch, Vector3 look)
        {
            if (Away(bot)) return;
            if (NavMesh.SamplePosition(to, out var floor, 1.5f, NavMesh.AllAreas)) bot.Mind.Goal = floor.position;
            bot.Mind.Walk = walk;
            bot.Mind.Crouch = crouch;
            bot.Mind.Look = look;
        }

        private void Breach(List<Bot> up, float now)
        {
            if (!door) { step = Step.Roam; return; }
            var side = Vector3.Cross(Vector3.up, through);
            Vector3 Post(int i) => doorAt - through * (i < 2 ? .8f : 1.9f) + side * ((i % 2 == 0 ? 1 : -1) * (i < 2 ? 1.25f : 1.5f));
            var beyond = doorAt + through * 3 + Vector3.up;
            float spent = now - stepAt;
            void To(Step to) { step = to; stepAt = now; }
            switch (step)
            {
                case Step.Stack:
                    for (int i = 0; i < up.Count; i++) Go(up[i], Post(i), false, false, beyond);
                    if (spent > 1 && up.All(m => Away(m) || (m.Body.transform.position - m.Mind.Goal).sqrMagnitude < 1) || spent > 7)
                    {
                        openAt = now + style.Door * (1 + (float)random.NextDouble());
                        To(Step.Wait);
                    }
                    break;
                case Step.Wait:
                    for (int i = 0; i < up.Count; i++) Go(up[i], Post(i), true, i >= 2, beyond);
                    // Something moved in there.
                    if (style.Skittish && !sprayed && up.Any(m => m.Body.brain.memory.lastSound.time > stepAt && Vector3.Dot(m.Body.brain.memory.lastSound.position - doorAt, through) > .5f &&
                        (m.Body.brain.memory.lastSound.position - doorAt).sqrMagnitude < 20 * 20)) { sprayed = true; Debug.Log($"[Bots] {They} heard something."); BotVoice.Say(up[random.Next(up.Count)], "noise"); To(Step.Spray); }
                    else if (now >= openAt) { if (!door.IsOpen) Hush.Open(door, style.Silent); openAt = now + style.Door * .5f * (1 + (float)random.NextDouble()); To(Step.Open); }
                    break;
                case Step.Spray:
                    // Nothing goes through a closed door. One of them opens it, and then all of them let go.
                    if (spent > .5f && !door.IsOpen) Hush.Open(door, style.Silent);
                    for (int i = 0; i < up.Count; i++)
                    {
                        Go(up[i], doorAt - through * (3 + i * .5f) + side * ((i % 2 == 0 ? 1 : -1) * (.6f + i * .3f)), false, false, doorAt + Vector3.up);
                        up[i].Mind.Spray = spent > .8f && door.IsOpen ? beyond : (Vector3?)null;
                    }
                    if (spent < 2.6f) break;
                    foreach (var bot in up) bot.Mind.Spray = null;
                    To(Step.Stack);
                    break;
                case Step.Open:
                    for (int i = 0; i < up.Count; i++) Go(up[i], Post(i), true, i >= 2, beyond);
                    if (now >= openAt) { BotVoice.Say(up[0], "breach"); To(Step.Enter); }
                    break;
                case Step.Enter:
                    // One after the other, each into his own corner.
                    for (int i = 0; i < up.Count; i++)
                    {
                        if (spent < i * style.Gap) continue;
                        var corner = doorAt + through * (1.8f + i * .6f) + side * ((i % 2 == 0 ? 1 : -1) * 1.2f);
                        Go(up[i], corner, Squad != Kind.Breaker, false, corner + side * ((i % 2 == 0 ? 1 : -1) * 4) + through * 2);
                    }
                    if (spent < up.Count * style.Gap + 2) break;
                    cleared[door] = now + 45;
                    Breached++;
                    BotVoice.Say(up[up.Count - 1], "clear");
                    foreach (var bot in up) bot.Mind.Look = null;
                    Debug.Log($"[Bots] {They} are through the door.");
                    step = Step.Roam;
                    break;
            }
        }

        public void Dispose()
        {
            StopResponding();
            foreach (var bot in Members)
            {
                bot.Figure?.Dispose();
                known.Remove(bot.Body);
                // It may be shooting, and what it shoots with is gone after this.
                if (bot.Body) bot.Body.gameObject.SetActive(false);
            }
            if (profile) Object.Destroy(profile);
            foreach (var bot in Members) { if (bot.Stats) Object.Destroy(bot.Stats); if (bot.LinkStats) Object.Destroy(bot.LinkStats); }
            if (stats) Object.Destroy(stats);
        }
    }
}
