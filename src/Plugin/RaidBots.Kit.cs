using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    // What the squads carry apart from their guns: a full backpack and, for some, a large blade at the hip.
    internal sealed partial class RaidBots
    {
        internal const float SlashDamage = 35, SlashThrows = 2.5f, SlashReach = 2.1f;
        private const float Swung = .42f, Slashing = .8f, SlashEvery = 1.7f;
        internal int Slashes, Cuts, Filled;

        private static readonly Dictionary<string, ItemDef> named = new Dictionary<string, ItemDef>();
        internal static ItemDef Named(string name)
        {
            if (!named.TryGetValue(name, out var item) || !item)
                named[name] = item = ItemDb.GetAllItems().Concat(ContentLoadManager.GetAssetsOfType<ItemDef>()).FirstOrDefault(i => i && i.name == name);
            return item;
        }

        // What Beat was done with.
        internal static string WeaponOf(Sosig body) => Of(body)?.Blade != null ? "Blade" : "Brass Knuckles";
        internal static byte SoundOf(Sosig body) => (byte)(Of(body)?.Blade != null ? 5 : 3);
        internal static bool HasBlade(int kind, int number) => TemperOf(kind, number)?.Blade != null;

        // The usual level of each squad decides what is in its packs.
        private int Usual => Squad == Kind.Timmy ? 1 : Squad == Kind.Magpie ? 2 : Squad == Kind.Warden ? 3 : Squad == Kind.Breaker ? 4 : 5;

        private void Equip(Bot bot)
        {
            foreach (var worn in bot.Body.body.wearing)
                if (worn && worn.TryGetComponent<Bag>(out var bag)) { bot.Pack = worn; bot.Bag = bag; }
            string One(params string[] of) => of[random.Next(of.Length)];
            void Put(string name, int rounds = 0) { if (Named(name) is { } item && item) bot.Carries.Enqueue((item, rounds)); else Debug.LogWarning("[Bots] The game has no " + name + " anymore."); }
            // Whoever leads has the best card.
            int level = Usual, best = level < 3 ? 1 : level == 3 ? 2 : 3;
            Put("SecCard_L" + (bot.Number == 1 ? best : random.Next(level > 3 ? 1 : 0, best + 1)));
            if (!bot.Temper.Fists)
            {
                int spare = level < 3 ? 2 : 3;
                if (bot.Arm.Mag) for (int i = 0; i < spare; i++) bot.Carries.Enqueue((bot.Arm.Mag, bot.Arm.Capacity));
                else for (int i = 0; i < 6; i++) bot.Carries.Enqueue((bot.Arm.Round.Item, 0));
            }
            else { Put("PowerupCapsule_MuscleMeat"); Put("Grenade_M67"); }
            switch (level)
            {
                case 1: Put("Squoin_10"); Put(One("LootItem_Thermos", "LootItem_CoffeeMug", "LootItem_Toothbrush", "LootItem_Webcam")); break;
                case 2: Put("Squoin_20"); Put(One("LootItem_Tablet", "LootItem_ExternalHDD", "LootItem_WhitenoiseMachine")); break;
                case 3: Put("Squoin_50"); Put(One("Grenade_M67", "Grenade_M84Stun")); break;
                case 4: Put("Squoin_50"); Put("PowerupCapsule_Health"); Put(One("Grenade_M67", "Grenade_RGO")); break;
                default: Put("Squoin_100"); Put("PowerupCapsule_Health"); Put(One("PowerupCapsule_Shield", "PowerupCapsule_Slowmo", "PowerupCapsule_QuadDamage", "PowerupCapsule_Ghost")); break;
            }
            if (bot.Temper.Blade == null || !(Named(bot.Temper.Blade) is { } blade) || !blade) return;
            bot.Blade = BotGear.Build(blade, bot.Body.body.links[2].transform, true, true);
            items.TryGetId(blade, out bot.BladeId);
            Carry(bot, Time.timeSinceLevelLoad);
            Debug.Log($"[Bots] {bot.Name} has {blade.name} at his hip, meshes={bot.Blade.Meshes} hands={bot.Blade.Hands}.");
        }

        // Things in a pack cost time every frame. They come when he is dead, one after the other, or when somebody takes the pack.
        private void Fill(Bot bot, bool all)
        {
            while (bot.Carries.Count > 0 && bot.Bag)
            {
                var (item, rounds) = bot.Carries.Dequeue();
                var thing = Items.SpawnItem(item, bot.Bag.transform.position, Quaternion.identity);
                if (thing && rounds > 0 && thing.GetComponentInChildren<Magazine>(true) is { } mag && mag) mag.LoadWithRound(bot.Arm.Round.Item, rounds);
                bool fits = thing && thing.TryGetComponent<Storable>(out var kept) && bot.Bag.TryDump(kept, false);
                if (fits) { Filled++; bot.Packed++; } else { if (thing) Object.Destroy(thing); Debug.Log($"[Bots] {item.name} does not fit into the pack of {bot.Name}."); }
                if (bot.Carries.Count == 0) Debug.Log($"[Bots] The pack of {bot.Name} has {bot.Packed} things.");
                if (!all) return;
            }
        }

        // Somebody takes this pack right now.
        internal static void Taken(SosigWearable worn)
        {
            foreach (var bot in known.Values)
                if (bot.Pack == worn && worn) { bot.Mates.Fill(bot, true); return; }
        }

        private void Kit(Bot bot)
        {
            if (bot.Carries.Count > 0 && bot.Pack && (!bot.Alive || !bot.Pack.Wearing)) Fill(bot, !bot.Pack.Wearing);
            if (bot.Alive || bot.Blade == null) return;
            var root = bot.Blade.Root;
            var at = root ? new Pose(root.position, root.rotation) : new Pose(bot.Body.transform.position + Vector3.up, Quaternion.identity);
            bot.Blade.Dispose();
            bot.Blade = null;
            if (!(Named(bot.Temper.Blade) is { } item) || !item) return;
            var thing = Items.SpawnItem(item, at.position, at.rotation);
            Drops++;
            if (thing && thing.TryGetComponent<Interactable>(out var real)) Share?.Invoke(real);
        }

        // Every frame. Whoever comes too close gets the blade.
        private void Blades(float now)
        {
            foreach (var bot in Members)
            {
                if (bot.Blade == null || !bot.Alive || !bot.Body.isActiveAndEnabled) continue;
                var body = bot.Body.body;
                if (!body.links[2]) continue;
                var chest = body.links[2].transform.position;
                float since = now - bot.SlashAt;
                bool able = body.FullyInControl && !body.Concussed && !bot.Mind.Scared;
                bool Near(Prey p, float reach)
                {
                    var way = p.Eye - chest;
                    return Mathf.Abs(way.y) < 1.3f && Vector3.ProjectOnPlane(way, Vector3.up).magnitude < reach &&
                        Vector3.Angle(Vector3.ProjectOnPlane(way, Vector3.up), Vector3.ProjectOnPlane(bot.Body.transform.forward, Vector3.up)) < 80 && Sees(p.Eye, chest);
                }
                if (able && since > SlashEvery && Preys != null)
                    foreach (var prey in Preys())
                    {
                        if (!Near(prey, SlashReach - .3f)) continue;
                        bot.SlashAt = now;
                        bot.Slashed = prey;
                        bot.Cut = false;
                        Slashes++;
                        break;
                    }
                else if (able && !bot.Cut && since >= Swung && since < Slashing && bot.Slashed is { } victim && Preys != null)
                {
                    bot.Cut = true;
                    // Whoever steps back in time is not hit.
                    foreach (var prey in Preys())
                    {
                        if (prey.Id != victim.Id || !Near(prey, SlashReach)) continue;
                        bot.Slashed = prey;
                        Cuts++;
                        var way = Vector3.ProjectOnPlane(prey.Eye - chest, Vector3.up).normalized;
                        Debug.Log($"[Bots] {bot.Name} cuts somebody with his blade.");
                        Beat?.Invoke(prey.Id, bot.Body, prey.Eye + Vector3.down * .4f - way * .15f, way * SlashThrows, SlashDamage);
                    }
                }
                Carry(bot, now);
            }
        }

        // At the left hip with the tip behind him, or over his shoulder and down across somebody.
        private static void Carry(Bot bot, float now)
        {
            var blade = bot.Blade;
            if (blade == null || !blade.Root) return;
            var chest = bot.Body.body.links[2].transform;
            float since = now - bot.SlashAt;
            var at = new Vector3(-.23f, -.32f, .1f);
            var tip = new Vector3(-.05f, -.45f, -1).normalized;
            if (since < Slashing)
            {
                var way = bot.Slashed is { } prey ? chest.InverseTransformDirection(prey.Eye + Vector3.down * .35f - chest.position).normalized : Vector3.forward;
                var places = new[] { (0, at, tip), (.26f, new Vector3(-.28f, .32f, .2f), new Vector3(-.35f, 1, -.25f)), (.34f, new Vector3(-.24f, .3f, .28f), new Vector3(-.2f, 1, .1f)),
                    (Swung, new Vector3(0, .05f, .42f), way), (.54f, new Vector3(.22f, -.15f, .35f), new Vector3(.75f, -.4f, .5f)), (Slashing, at, tip) };
                int i = 1;
                while (i < places.Length - 1 && since > places[i].Item1) i++;
                float share = Mathf.InverseLerp(places[i - 1].Item1, places[i].Item1, since);
                at = Vector3.Lerp(places[i - 1].Item2, places[i].Item2, share);
                tip = Vector3.Slerp(places[i - 1].Item3.normalized, places[i].Item3.normalized, share);
            }
            var turn = Quaternion.LookRotation(tip, Mathf.Abs(tip.y) > .9f ? Vector3.forward : Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(blade.Tip, Vector3.up));
            blade.Root.localRotation = turn;
            blade.Root.localPosition = at - turn * blade.Grip;
            BotGear.Draw(bot.Figure, blade, chest);
        }
    }
}
