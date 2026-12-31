using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The bots' own recorded lines. Each member of a squad has a voice of their own. Where nothing was
    // recorded, the game's voice stays. The host picks the recording, and everybody plays the same one.
    internal static class BotVoice
    {
        internal sealed class Moment
        {
            // Seconds before the same bot says something for this moment again.
            internal float Rest;
            // A more important line cuts off a less important one.
            internal int Rank;
            // What to use when this moment has no recording.
            internal string Else;
        }

        internal static readonly Dictionary<string, Moment> Moments = new Dictionary<string, Moment>
        {
            ["death"] = new Moment { Rank = 5, Else = "pain" },
            // An arm or a leg is gone. That cuts off everything else.
            ["severed"] = new Moment { Rank = 4, Else = "broken" },
            ["broken"] = new Moment { Rank = 3, Rest = 2, Else = "pain" },
            ["cut"] = new Moment { Rank = 3, Rest = 2, Else = "pain" },
            ["stunned"] = new Moment { Rank = 3, Rest = 4, Else = "pain" },
            ["pain"] = new Moment { Rank = 3, Rest = 1.2f },
            ["friend-down"] = new Moment { Rank = 2, Rest = 5 },
            ["got-one"] = new Moment { Rank = 2, Rest = 8 },
            ["spotted"] = new Moment { Rank = 2, Rest = 12, Else = "strike" },
            ["run"] = new Moment { Rank = 2, Rest = 5 },
            ["lost-gun"] = new Moment { Rank = 2, Rest = 6 },
            ["strike"] = new Moment { Rank = 2, Rest = 10 },
            ["seen"] = new Moment { Rank = 2, Rest = 6 },
            ["suppressed"] = new Moment { Rank = 1, Rest = 9, Else = "fight" },
            ["reload"] = new Moment { Rank = 1, Rest = 8 },
            ["help"] = new Moment { Rank = 1, Rest = 12, Else = "fight" },
            ["noise"] = new Moment { Rank = 1, Rest = 10 },
            ["fight"] = new Moment { Rank = 1, Rest = 7 },
            ["door"] = new Moment { Rank = 1, Rest = 10 },
            ["breach"] = new Moment { Rank = 1, Rest = 5 },
            ["clear"] = new Moment { Rank = 0, Rest = 10 },
            ["wander"] = new Moment { Rank = 0, Rest = 15 },
            ["stalk"] = new Moment { Rank = 0, Rest = 20 },
            ["charge"] = new Moment { Rank = 2, Rest = 5, Else = "fight" },
            // One second on the ground, and then all the way until he hits something.
            ["torpedo-charge"] = new Moment { Rank = 3, Rest = 5 },
            ["torpedo"] = new Moment { Rank = 3, Rest = 0, Else = "charge" },
            ["tired"] = new Moment { Rank = 2, Rest = 6 },
            ["aim"] = new Moment { Rank = 1, Rest = 10 },
            ["close"] = new Moment { Rank = 2, Rest = 8, Else = "run" }
        };

        private static string For(SosigVoice.Line line)
        {
            switch (line)
            {
                case SosigVoice.Line.Pain: return "pain";
                case SosigVoice.Line.Death: case SosigVoice.Line.DeathFromPlayer: return "death";
                case SosigVoice.Line.Concussed: case SosigVoice.Line.Blinded: case SosigVoice.Line.Deafened: return "stunned";
                case SosigVoice.Line.JointBreak: case SosigVoice.Line.BackBroken: case SosigVoice.Line.NeckBroken: return "broken";
                case SosigVoice.Line.Severed: return "severed";
                case SosigVoice.Line.Stabbed: case SosigVoice.Line.Sliced: return "cut";
                case SosigVoice.Line.Ignited: return "pain";
                case SosigVoice.Line.EnemySpotted: case SosigVoice.Line.Alert: case SosigVoice.Line.SurpriseAlert: return "spotted";
                case SosigVoice.Line.SkirmishSolo: case SosigVoice.Line.SkirmishMulti: case SosigVoice.Line.CombatAffirm: return "fight";
                case SosigVoice.Line.Reload: return "reload";
                case SosigVoice.Line.Suppressed: return "suppressed";
                case SosigVoice.Line.GunDrop: case SosigVoice.Line.SearchForGun: return "lost-gun";
                case SosigVoice.Line.Flee: return "run";
                case SosigVoice.Line.Wander: case SosigVoice.Line.Observing: case SosigVoice.Line.Guarding: return "wander";
                default: return null;
            }
        }

        private sealed class Mouth
        {
            internal AudioSource Source;
            // The same line in the game's own sound. Source is only for when that fails.
            internal IPlayingSound Line;
            internal bool Speaks => GameSound.Plays(Line) || Source.isPlaying;
            internal AudioLowPassFilter Wall;
            internal int Rank;
            internal bool Flies;
            internal float AskAt, Muffled;
        }

        private static readonly Dictionary<Transform, Mouth> mouths = new Dictionary<Transform, Mouth>();
        // Tells the other games which recording a bot plays.
        internal static Action<Sosig, string> Spoken;
        internal static int Said;
        internal static readonly HashSet<string> Heard = new HashSet<string>();
        private static Harmony patch;
        // Three times as loud as they were recorded. The Stalker stays quiet. The Berserker is twice as loud as the others,
        // and his flight is half as loud again.
        private const float Louder = 3;
        private static float Volume(string name) => name.StartsWith("stalker/", StringComparison.Ordinal) ? 1 :
            name.StartsWith("berserker/", StringComparison.Ordinal) ? Louder * (name.Contains("/torpedo") ? 3 : 2) : Louder;
        internal static float VolumeOf(string name) => Volume(name);

        // Unpacks everything this one can say, so that a line that has to come at once does.
        internal static void Prepare(RaidBots.Bot bot)
        {
            foreach (string line in Moments.Keys) foreach (var take in VoiceBank.Takes(Character(bot.KindNumber, bot.Number), line)) take.Ready();
        }
        // Lines that are still being unpacked.
        private sealed class Wait { internal VoiceBank.Take Take; internal int Rank; internal float Since; internal RaidBots.Bot Bot; internal string Line; }
        private static readonly Dictionary<Transform, Wait> waits = new Dictionary<Transform, Wait>();

        internal static void Start()
        {
            if (patch != null) return;
            patch = new Harmony("lionmanofgod.coop.botvoice");
            GameSound.Prepare();
            patch.Patch(AccessTools.Method(typeof(SosigBrain), nameof(SosigBrain.Speak), new[] { typeof(SosigVoice.Line) }), prefix: new HarmonyMethod(typeof(BotVoice), nameof(Instead)));
        }

        internal static void Stop()
        {
            patch?.UnpatchSelf();
            patch = null;
            waits.Clear();
            foreach (var mouth in mouths.Values)
            {
                if (GameSound.Plays(mouth.Line)) mouth.Line.Stop();
                if (mouth.Source) Object.Destroy(mouth.Source.gameObject);
            }
            mouths.Clear();
        }

        internal static string Character(int kind, int number)
        {
            var style = RaidBots.StyleOf(kind);
            if (style.Names != null) return style.Names[Mathf.Clamp(number, 1, style.Names.Length) - 1].ToLowerInvariant();
            return style.Name.ToLowerInvariant() + (style.Most > 1 ? "-" + number : "");
        }

        private static bool Instead(SosigBrain __instance, SosigVoice.Line __0, ref bool __result)
        {
            var bot = RaidBots.Of(__instance.GetComponentInParent<Sosig>());
            string line = bot == null ? null : For(__0);
            if (line == null) return true;
            var said = Say(bot, line);
            // The Stalker does not suddenly shout with another voice while he sneaks.
            if (said == null && !(Character(bot.KindNumber, bot.Number) == "stalker" && VoiceBank.Takes("stalker", "pain").Count > 0)) return true;
            __result = said ?? false;
            return false;
        }

        // Null when this bot has no recording for it, false when it is not the time for it.
        internal static bool? Say(RaidBots.Bot bot, string line)
        {
            string character = Character(bot.KindNumber, bot.Number);
            var moment = Moments[line];
            while (VoiceBank.Takes(character, line).Count == 0) if ((line = Moments[line].Else) == null) return null;
            // The Berserker finishes what he shouts in a fight, however often he is hit meanwhile.
            int rank = bot.Fury != null && moment != Moments["stunned"] && moment.Rank == 3 && (line is "pain" or "cut" or "broken") ? 1 : moment.Rank;
            float now = Time.unscaledTime;
            if (!bot.Body || !bot.Body.body.HeadLink || bot.Body.body.HeadLink.IsExploded || !bot.Body.isActiveAndEnabled || bot.Silent) return false;
            if (bot.SaysAgain.TryGetValue(line, out float after) && now < after && moment.Rank < 4) return false;
            var head = bot.Body.body.HeadLink.transform;
            if (mouths.TryGetValue(head, out var mouth) && mouth.Source && mouth.Speaks && mouth.Rank >= rank) return false;
            if (waits.TryGetValue(head, out var wait) && wait.Rank >= rank) return false;
            // A squad does not chat all at once.
            if (moment.Rank <= 1 && now < bot.Mates.QuietUntil) return false;
            var take = VoiceBank.Next(character, line);
            var sound = take.Ready();
            if (take.Bad) return false;
            Rest(bot, line, sound?.Length ?? 3);
            if (moment.Rank == 5) bot.Silent = true;
            Play(head, take, rank, bot, line);
            Spoken?.Invoke(bot.Body, take.Name);
            return true;
        }

        private static void Rest(RaidBots.Bot bot, string line, float length)
        {
            float now = Time.unscaledTime;
            bot.SaysAgain[line] = now + Moments[line].Rest + length;
            if (Moments[line].Rank <= 1) bot.Mates.QuietUntil = now + length + .8f;
        }

        // Not recordings: the bot stops in the middle of his scream, and maybe hits somebody.
        private const string Quiet = "!quiet", Impact = "!impact", Thwack = "!thwack", Boom = "!slam";

        // Host: his fist or his body met somebody. Everybody hears it.
        internal static void Struck(RaidBots.Bot bot, Vector3 at)
        {
            HeavySteps.Thwack(at);
            if (bot.Body) Spoken?.Invoke(bot.Body, Thwack);
        }

        // His body slam. Versions before 0.54.3 do not know the word and only play the blow.
        internal static void Slams(RaidBots.Bot bot, Vector3 floor)
        {
            SlamBoom.Play(floor);
            if (bot.Body) Spoken?.Invoke(bot.Body, Boom);
        }

        // Host: his scream is over at once, for everybody.
        internal static void Hush(RaidBots.Bot bot, Vector3? hit = null)
        {
            if (!bot.Body) return;
            var head = bot.Body.body.HeadLink ? bot.Body.body.HeadLink.transform : null;
            Cut(head);
            if (hit is { } at) Meat(at);
            Spoken?.Invoke(bot.Body, hit == null ? Quiet : Impact);
        }

        private static void Cut(Transform head)
        {
            if (!head) return;
            waits.Remove(head);
            if (mouths.TryGetValue(head, out var mouth)) End(mouth);
        }

        private static void End(Mouth mouth)
        {
            mouth.Flies = false;
            if (GameSound.Plays(mouth.Line)) mouth.Line.Stop();
            // The game still counts it as playing for a moment, and that kept the next line away.
            mouth.Line = null;
            mouth.Rank = -1;
            if (mouth.Source) mouth.Source.Stop();
        }

        // A whole body at 22 m/s: the game's heaviest blow, a bone and a body that bursts, all at once.
        internal static int Impacts;
        internal static bool Screams => mouths.Values.Any(m => m.Flies && m.Speaks);
        private static void Meat(Vector3 at)
        {
            var body = Resources.FindObjectsOfTypeAll<SosigBody>().FirstOrDefault();
            if (!body || !Singleton<global::Audio>.I) return;
            Impacts++;
            foreach (string name in new[] { "bluntHitSoundLarge", "severSound", "explodeSound" })
                Singleton<global::Audio>.I.PlaySound((FMODUnity.EventReference)AccessTools.Field(typeof(SosigBody), name).GetValue(body), new SoundParams { WorldPos = at, ExtraParameters = new[] { ("Intensity", 10f) } });
        }

        // Guest: the host's bot plays this one.
        internal static void Hear(Transform head, string name)
        {
            if (name == Thwack) { if (head) HeavySteps.Thwack(head.position); return; }
            if (name == Boom)
            {
                if (head) SlamBoom.Play(Physics.Raycast(head.position + Vector3.up * .3f, Vector3.down, out var floor, 3, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? floor.point : head.position);
                return;
            }
            if (name == Quiet || name == Impact)
            {
                Cut(head);
                if (name == Impact && head) Meat(head.position);
                return;
            }
            var take = VoiceBank.Find(name);
            if (head && take != null) Play(head, take, 0);
        }

        private static void Play(Transform head, VoiceBank.Take take, int rank, RaidBots.Bot bot = null, string line = null)
        {
            var sound = take.Ready();
            if (sound == null)
            {
                if (!take.Bad) waits[head] = new Wait { Take = take, Rank = rank, Since = Time.unscaledTime, Bot = bot, Line = line };
                return;
            }
            waits.Remove(head);
            if (!mouths.TryGetValue(head, out var mouth) || !mouth.Source)
            {
                // Not on the head itself, so that the last words end even when the body goes.
                var place = new GameObject("Bot voice");
                mouths[head] = mouth = new Mouth { Source = place.AddComponent<AudioSource>(), Wall = place.AddComponent<AudioLowPassFilter>() };
                mouth.Source.playOnAwake = false;
                mouth.Source.spatialBlend = 1;
                mouth.Source.dopplerLevel = 0;
                mouth.Source.minDistance = 4;
                mouth.Source.maxDistance = 60;
            }
            mouth.Rank = rank;
            mouth.Flies = take.Name.Contains("/torpedo");
            mouth.AskAt = 0;
            mouth.Source.transform.position = head.position;
            mouth.Muffled = ProximityVoice.Muffling(head.position);
            Muffle(mouth, 1);
            mouth.Source.Stop();
            if (GameSound.Plays(mouth.Line)) mouth.Line.Stop();
            mouth.Line = GameSound.Play(sound.Pcm, sound.Rate, 1, mouth.Source.transform, Volume(take.Name), take.Name.Split('/')[0]);
            if (mouth.Line == null && take.Clip is { } clip && clip)
            {
                mouth.Source.clip = clip;
                mouth.Source.Play();
            }
            Said++;
            if (Heard.Add(take.Name)) Debug.Log("[Voices] Plays " + take.Name);
        }

        private static void Muffle(Mouth mouth, float step)
        {
            mouth.Source.volume = Mathf.Lerp(mouth.Source.volume, Mathf.Lerp(1, .55f, mouth.Muffled) * GameSound.Volume(true), step);
            mouth.Wall.cutoffFrequency = Mathf.Lerp(mouth.Wall.cutoffFrequency, Mathf.Lerp(20000, 1100, mouth.Muffled), step);
        }

        internal static void Update()
        {
            if (waits.Count > 0)
                foreach (var pair in waits.ToArray())
                {
                    var wait = pair.Value;
                    if (!pair.Key || wait.Take.Bad || Time.unscaledTime > wait.Since + 1.5f) { waits.Remove(pair.Key); continue; }
                    if (!(wait.Take.Ready() is { } sound)) continue;
                    if (wait.Bot != null) Rest(wait.Bot, wait.Line, sound.Length);
                    Play(pair.Key, wait.Take, wait.Rank);
                }
            if (mouths.Count == 0) return;
            foreach (var pair in mouths.ToArray())
            {
                var mouth = pair.Value;
                if (!mouth.Source) { mouths.Remove(pair.Key); continue; }
                // Nobody screams on without a head.
                if (!pair.Key && mouth.Flies) End(mouth);
                if (pair.Key) mouth.Source.transform.position = pair.Key.position;
                else if (!mouth.Speaks) { Object.Destroy(mouth.Source.gameObject); mouths.Remove(pair.Key); continue; }
                if (!mouth.Source.isPlaying) continue;
                if (Time.unscaledTime >= mouth.AskAt)
                {
                    mouth.AskAt = Time.unscaledTime + .15f;
                    mouth.Muffled = ProximityVoice.Muffling(mouth.Source.transform.position);
                }
                Muffle(mouth, 1 - Mathf.Exp(-8 * Time.unscaledDeltaTime));
            }
        }
    }
}
