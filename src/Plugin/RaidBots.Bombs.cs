using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Grenades of the bots. They are the game's own, so anybody can pick one up and throw it back in time.
    internal sealed partial class RaidBots
    {
        // Seconds that a fuse has to burn, and how far he throws.
        private const float LongFuse = 3, Nearest = 4.5f, Farthest = 24;
        private static List<ItemDef> bombs;
        internal int Grenades { get; private set; }
        internal int Thrown { get; private set; }
        internal HandGrenade LastGrenade { get; private set; }
        internal readonly List<(GameObject Item, Vector3 From)> Flying = new List<(GameObject, Vector3)>();

        private static object Of(object owner, string name) => AccessTools.Field(owner.GetType(), name).GetValue(owner);

        // Whatever tears or blasts, burns long enough and does not go off at the first touch.
        internal static List<ItemDef> Bombs()
        {
            if (bombs != null) return bombs;
            bombs = new List<ItemDef>();
            var told = new List<string>();
            foreach (var item in ContentLoadManager.GetAssetsOfType<ItemDef>().Where(i => i && i.name.StartsWith("Grenade_", StringComparison.Ordinal)).OrderBy(i => i.name, StringComparer.Ordinal))
            {
                var handle = item.Prefab.GetHandle();
                try
                {
                    var thing = handle.Object;
                    float burns = 0;
                    bool touch = false, harm = false;
                    bool Hurts(GameObject blast) => blast && (blast.GetComponentInChildren<FragExplosion>(true) ||
                        blast.GetComponentsInChildren<ForceExplosion>(true).Any(f => (bool)Of(f, "DoesOverpressureDamage"))) &&
                        !blast.GetComponentInChildren<StunExplosion>(true) && !blast.GetComponentInChildren<CryoExplosion>(true) &&
                        !blast.GetComponentInChildren<VoltExplosion>(true) && !blast.GetComponentInChildren<GravSinkExplosion>(true);
                    if (thing && thing.TryGetComponent<HandGrenade>(out var grenade))
                    {
                        if ((bool)Of(grenade, "hasTimerFuze")) burns = ((Vector2)Of(grenade, "timerFuzeTimeRange")).x;
                        touch = (bool)Of(grenade, "hasImpactFuze");
                        harm = Hurts((GameObject)Of(grenade, "payloadPrefab"));
                        if (!harm && ((ExternalReference<VisualEffectDef>)Of(grenade, "payloadRef")).TryGetAsset(out var effect) && effect)
                        {
                            var blast = effect.EffectReference.GetHandle();
                            try { harm = Hurts(blast.Object); } finally { blast.Release(); }
                        }
                    }
                    else if (thing && thing.TryGetComponent<TechGrenade>(out var tech))
                    {
                        burns = (float)Of(tech, "countdownDuration");
                        harm = Hurts((GameObject)Of(tech, "explosionPrefab"));
                    }
                    if (harm && !touch && burns >= LongFuse) bombs.Add(item);
                    told.Add($"{item.name} {burns:F1} s{(touch ? " on touch" : "")}{(harm ? "" : " harmless")}");
                }
                catch (Exception error) { Debug.LogWarning($"[Bots] Cannot use {item.name}. {error.Message}"); }
                finally { handle.Release(); }
            }
            Debug.Log($"[Bots] Grenades to throw: {string.Join(", ", bombs.Select(b => b.name))}. All: {string.Join(", ", told)}.");
            return bombs;
        }

        private GameObject Lit(Bot bot, ItemDef model, Vector3 at)
        {
            var thing = model ? Items.SpawnItem(model, at, UnityEngine.Random.rotation) : null;
            if (!thing) { Debug.LogWarning("[Bots] There is no grenade."); return null; }
            var source = bot.Body.GetDamageSource();
            if (thing.TryGetComponent<HandGrenade>(out var grenade)) { grenade.SetDamageSource(source); Charge.PullPins(grenade); }
            else if (thing.TryGetComponent<TechGrenade>(out var tech)) { tech.SetDamageSource(source); tech.Activate(); }
            Share?.Invoke(thing.GetComponent<Interactable>());
            return thing;
        }

        // His last joke. The pin is out, the lever flies off and the game's own fuse burns.
        private void Parting(Bot bot)
        {
            var chest = bot.Body.body.links[1].transform.position;
            var at = bot.Body.hands.DominantHand.GetDefaultHoldPos;
            if ((at - chest).sqrMagnitude > 1 || Singleton<AIManager>.I.EnvironmentLineCast(chest, at)) at = chest + Vector3.up * .1f;
            var thing = Lit(bot, ContentLoadManager.GetAssetsOfType<ItemDef>().FirstOrDefault(i => i && i.name == "Grenade_M67"), at);
            if (!thing) return;
            LastGrenade = thing.GetComponent<HandGrenade>();
            Grenades++;
            Debug.Log($"[Bots] {bot.Name} dropped a live grenade.");
        }

        private Vector3 spot;
        private float spotAt = -99;
        // Why he kept his grenades, for the log.
        private readonly Dictionary<string, int> kept = new Dictionary<string, int>();
        internal string Kept => string.Join(", ", kept.Select(k => k.Key + " " + k.Value));
        private void Keep(string why) { kept.TryGetValue(why, out int times); kept[why] = times + 1; }

        // Over cover, to where he or one of his friends saw somebody last.
        private void Throw(Bot bot, float now)
        {
            if (now < bot.NextThrow) return;
            // They may have lost him by now. The place is still worth a grenade or two.
            var brain = bot.Body.brain;
            if (!brain.HasMainThreat) brain = Members.FirstOrDefault(m => m.Alive && m.Body && m.Body.brain.HasMainThreat)?.Body.brain;
            if (brain) { spot = brain.MainThreat.lastSeenPosition; spotAt = now; }
            if (now > spotAt + 12 || bot.Body.brain.CurrentBehavior is DodgeBehavior || bot.Mind.Scared || !bot.Body.body.FullyInControl) { Keep(now <= spotAt + 12 ? "dazed" : "nobody"); bot.NextThrow = now + .5f; return; }
            bot.NextThrow = now + .6f;
            var head = bot.Body.body.links[0].transform.position;
            var target = spot;
            var flat = Vector3.ProjectOnPlane(target - head, Vector3.up);
            if (flat.magnitude < Nearest || flat.magnitude > Farthest) { Keep(flat.magnitude < Nearest ? $"near {flat.magnitude:F0}" : "far"); return; }
            if (Members.Any(m => m != bot && m.Alive && (m.Body.transform.position - target).sqrMagnitude < 2 * 2)) { Keep("friend"); return; }
            var from = head + flat.normalized * .55f + Vector3.up * .1f;
            if (Singleton<AIManager>.I.EnvironmentLineCast(head, from)) { Keep("wall"); return; }
            // It rolls on a little.
            var aim = target - flat.normalized * 1.2f + Quaternion.Euler(0, random.Next(360), 0) * Vector3.forward * (1.2f * (float)random.NextDouble());
            foreach (float speed in new[] { 14f, 11f, 18f, 8f })
            {
                float time = flat.magnitude / speed;
                var start = (aim - from) / time - Physics.gravity * (time * .5f);
                if (!Free(from, start, time)) continue;
                var choice = Bombs();
                if (choice.Count == 0) { bot.NextThrow = float.MaxValue; return; }
                var model = choice[random.Next(choice.Count)];
                var thing = Lit(bot, model, from);
                if (!thing) return;
                var body = thing.GetComponent<Interactable>().Rigidbody;
                body.linearVelocity = start;
                body.angularVelocity = UnityEngine.Random.insideUnitSphere * 8;
                Thrown++;
                Flying.RemoveAll(f => !f.Item);
                Flying.Add((thing, from));
                bot.NextThrow = now + 3.5f + 3 * (float)random.NextDouble();
                BotVoice.Say(bot, "fight");
                Debug.Log($"[Bots] {bot.Name} threw {model.name} {flat.magnitude:F0} m, {time:F1} s in the air.");
                return;
            }
            Keep("no way");
        }

        private static bool Free(Vector3 from, Vector3 start, float time)
        {
            var last = from;
            for (int i = 1; i <= 8; i++)
            {
                // The last bit may end on the floor.
                float t = time * .94f * i / 8;
                var next = from + start * t + Physics.gravity * (t * t * .5f);
                if (Singleton<AIManager>.I.EnvironmentLineCast(last, next)) return false;
                last = next;
            }
            return true;
        }
    }
}
